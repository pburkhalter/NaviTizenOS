using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.SwisscomTv
{
    /// <summary>
    /// Live TV of Swisscom's TV app on this Samsung TV, Wingo TV or blue TV (owner 2026-11-28: „baue im Tizen den EPG ein
    /// wie in Android, und öffne das auf diese Weise“; „baue einfach EPG“), Android's plugin of the same id, which plays in
    /// the box's own app:
    ///
    /// - **Brand:** config <c>brand</c> = <c>wingo</c> | <c>blue</c> (<see cref="Brands"/>: the app's id and the guide's
    ///   host); unset, the one whose app is installed, Wingo first.
    /// - **Channels:** config <c>plugins.swisscomtv.channels</c> = <c>[{id, number, name}]</c>; without it Android's preset
    ///   (<see cref="Preset"/>, the owner's Wingo lineup). Ids are Swisscom's catalogue ids, which both guides use.
    /// - **Programme guide and logos:** <see cref="Epg"/> on the brand's host (config <c>epgBase</c> overrides it), asked
    ///   only while Ansehen's Live-TV shows or is built ahead (or a client asks <c>/api/v1/tv/guide</c>), cached; config
    ///   <c>epg</c> false hides it.
    /// - **Playing a channel:** the app takes Smart Hub's deep link (AppControl operation <see cref="EdenResume"/>, extra
    ///   <c>PAYLOAD</c> = <c>{"values":"/tv/detail/&lt;broadcast id&gt;"}</c>, <see cref="Payload"/>) and opens that
    ///   broadcast's page, from where the person presses play (Wingo TV 1.2.0 on the Q60R, 2026-11-28). It reads it only
    ///   when it starts: a running app (in front or behind, also started ahead by the TV) ignores it and is simply brought
    ///   up as it was (the owner: never ended, no hint). One place hands a channel to the app (<see cref="Hand"/>), so a
    ///   better carrier can replace it.
    /// - **Status:** ready while the brand's app is installed (asked on a worker, again a minute later).
    /// </summary>
    public sealed class SwisscomTvPlugin : LiveTvBase
    {
        public const string PluginId = "swisscomtv";
        /// <summary>Smart Hub's deep-link operation (Samsung's „Implementing Public Preview“).</summary>
        public const string EdenResume = "http://samsung.com/appcontrol/operation/eden_resume";
        /// <summary>The page of a broadcast in the app (overridable in config <c>paths.detail</c>).</summary>
        public const string DetailPath = "/tv/detail/{id}";
        const long MinuteMs = 60_000L;

        /// <summary>A Swisscom TV app on Samsung TVs: config id, the app's id, the guide's host, the name people know.</summary>
        public sealed class Brand
        {
            public string Id { get; }
            public string AppId { get; }
            public string Host { get; }
            public string Name { get; }
            public Brand(string id, string appId, string host, string name) { Id = id; AppId = appId; Host = host; Name = name; }
        }

        /// <summary>Wingo's (read on the owner's Q60R) and blue TV's (Samsung's id from Home Assistant's logs), Wingo first.</summary>
        public static readonly IReadOnlyList<Brand> Brands = new[]
        {
            new Brand("wingo", "SKCwdZ5Hwg.wingotv", "https://services.sg101.wingo.winp01.sctv.ch", "Wingo TV"),
            new Brand("blue", "SKCwdZ5Hxp.swisscombluetv", "https://services.sg101.prd.sctv.ch", "blue TV"),
        };

        public override string Id => PluginId;
        public override string Name => T("swisscomtv.name");
        public override string Description => T("swisscomtv.description_tv");
        public override string AppPackage => S("app", Current.AppId);
        public override bool OpensLater => EpgOn;

        /// <summary>Which apps are installed (app id → yes), as last asked, and when (epoch ms); null = not asked yet.</summary>
        volatile Tuple<IReadOnlyDictionary<string, bool>, long> installed;
        volatile bool checking;
        volatile Epg epg;

        /// <summary>Where the guide's requests go (checks: a local server).</summary>
        internal Func<string, IDictionary<string, string>, int, Task<Net.Http.Response>> Get { get; set; }

        public override void Init(IPluginHost host)
        {
            base.Init(host);
            // Asked on a worker at once: the UI's first Status() (Ansehen's sections) finds the answer.
            Bg.Io.StartNew(CheckInstalled);
        }

        bool EpgOn => !(Host.Setting(Id, "epg") is bool b) || b;

        /// <summary>The brand in use: config <c>brand</c>, else the one whose app is installed (Wingo first), else Wingo.</summary>
        public Brand Current
        {
            get
            {
                var set = Brands.FirstOrDefault(b => b.Id == S("brand"));
                if (set != null) return set;
                var known = installed?.Item1;
                return Brands.FirstOrDefault(b => known != null && known.TryGetValue(b.AppId, out var ok) && ok) ?? Brands[0];
            }
        }

        /// <summary>The guide of the brand's host (config <c>epgBase</c> overrides it); a new host gets a new one.</summary>
        Epg Backend()
        {
            var root = S("epgBase", Current.Host).TrimEnd('/');
            var e = epg;
            if (e != null && e.Root == root) return e;
            return epg = new Epg(root, Host.Log, get: (url, h, t) => (Get ?? ((u, hh, tt) => Net.DirectHttp.Get(u, hh, tt)))(url, h, t));
        }

        // ---- status -----------------------------------------------------------------------------------------------------

        /// <summary>
        /// The app is installed: the app manager's last answer (an IPC call), asked again on a worker once it is a minute
        /// old, so Status() on the UI thread never waits for it; before the first answer it reads "not installed".
        /// </summary>
        bool Installed()
        {
            var known = installed;
            if (known == null || NowMs - known.Item2 >= MinuteMs) Recheck();
            return known != null && known.Item1.TryGetValue(AppPackage, out var ok) && ok;
        }

        void Recheck()
        {
            if (checking) return;
            checking = true;
            Bg.Io.StartNew(() => { try { CheckInstalled(); } finally { checking = false; } });
        }

        /// <summary>Asks for every brand's app (and a configured one); true when the one in use is installed.</summary>
        bool CheckInstalled()
        {
            var ids = Brands.Select(b => b.AppId).Concat(new[] { S("app") }).Where(x => x.Length > 0).Distinct();
            var found = ids.ToDictionary(x => x, x => Host.AppState(x) != AppRun.Missing);
            installed = Tuple.Create((IReadOnlyDictionary<string, bool>)found, NowMs);
            return found.TryGetValue(AppPackage, out var ok) && ok;
        }

        public override PluginStatus Status() => Installed()
            ? new PluginStatus(true, T("swisscomtv.status.ready", ChannelList().Count))
            : new PluginStatus(false, T("swisscomtv.status.no_app_tv", Current.Name), T("plugin.short.app_missing"));

        public override async Task<string> Check()
        {
            var b = Current;
            if (!CheckInstalled()) return "The " + b.Name + " app (" + AppPackage + ") is not installed.";
            var list = ChannelList();
            var head = b.Name + " installed (" + AppPackage + "), " + list.Count + " channels";
            if (!EpgOn) return head + "; guide off.";
            var probe = list.Take(3).ToList();
            if (probe.Count == 0) return head + ".";
            var now = NowMs;
            var guide = Backend();
            var g = await guide.Window(probe.Select(c => c.Id).ToList(), now, now + MinuteMs).ConfigureAwait(false);
            foreach (var c in probe)
            {
                var p = g.TryGetValue(c.Id, out var ps) ? ps.FirstOrDefault(x => x.Start <= now && now < x.End) : null;
                if (p != null) return head + "; guide (" + guide.Root + "): " + c.Name + " shows a broadcast (id " + (p.Id ?? "none") + ").";
            }
            // Nothing running on the first channels: the guide's backend did not answer (it logs why); the row says so.
            throw new IOException(T("watch.guide.no_info"));
        }

        // ---- channels ---------------------------------------------------------------------------------------------------

        public override Task<IReadOnlyList<TvChannel>> Channels() => Task.FromResult(ChannelList());

        IReadOnlyList<TvChannel> ChannelList() => Read(Host.Setting(Id, "channels") as List<object>);

        static IReadOnlyList<TvChannel> Read(List<object> arr)
        {
            if (arr == null) return Preset;
            return Sorted(arr.Objects().Select(o => o.StrOrNull("id") is string cid ? new TvChannel(cid, o.Int("number"), o.StrOrNull("name") ?? cid) : null)
                .Where(c => c != null));
        }

        static IReadOnlyList<TvChannel> Sorted(IEnumerable<TvChannel> list) => list.OrderBy(c => c.Number > 0 ? c.Number : int.MaxValue).ToList();

        /// <summary>
        /// Changes the channel list in one step (read, change, write under the plugins' edit lock: two phone inputs at
        /// once must not lose one). [change] returns the new list, or null to leave it as it is; true when it changed.
        /// </summary>
        bool EditChannels(Func<IReadOnlyList<TvChannel>, IReadOnlyList<TvChannel>> change)
        {
            bool changed = false;
            Host.EditSettings(Id, st =>
            {
                var list = change(Read(st.TryGetValue("channels", out var v) ? v as List<object> : null));
                if (list == null) return;
                st["channels"] = Sorted(list).Select(c => (object)new Dictionary<string, object> { ["id"] = c.Id, ["number"] = c.Number, ["name"] = c.Name }).ToList();
                changed = true;
            });
            return changed;
        }

        /// <summary>The brand's public logo (template <c>logo</c>; "none" = names only).</summary>
        public override string Logo(TvChannel channel)
        {
            var tpl = S("logo");
            if (tpl.Length == 0) tpl = S("epgBase", Current.Host).TrimEnd('/') + Epg.LogoPath;
            if (tpl == "none") return null;
            return tpl.Replace("{id}", Uri.EscapeDataString(channel.Id)).Replace("{type}", S("iconType", "image_7")).Replace("{size}", S("iconSize", "W176"));
        }

        // ---- playing ----------------------------------------------------------------------------------------------------

        /// <summary>The extra PAYLOAD of Smart Hub's deep link for the app's page [path]: <c>{"values":"&lt;path&gt;"}</c>.</summary>
        public static string Payload(string path) => Json.Write(new Dictionary<string, object> { ["values"] = path });

        public override Task Play(TvChannel channel) => Play(channel, null);

        /// <summary>
        /// [program]'s page in the app (null: what runs now on [channel], from the guide as fetched or asked now) when the
        /// app is not running; a running app comes up as it was (it ignores a deep link).
        /// </summary>
        public override async Task Play(TvChannel channel, TvProgram program)
        {
            var app = AppPackage;
            var state = Host.AppState(app);
            if (state == AppRun.Missing) throw new IOException(T("swisscomtv.error.no_app_tv", Current.Name));
            var broadcast = state == AppRun.Stopped ? program?.Id ?? await RunningNow(channel).ConfigureAwait(false) : null;
            Host.Log("swisscomtv: " + channel.Id + " → " + app + " (" + state + (broadcast != null ? ", " + broadcast : "") + ")");
            Hand(app, broadcast);
            Remember(channel.Id, NowMs);
        }

        // ---- the channel watched last ---------------------------------------------------------------------------------

        /// <summary>
        /// The channel watched last: the one Navi handed to the app (settings <c>lastChannel</c>, <c>lastChannelAt</c>).
        /// Android also reads a newer one the Swisscom UI tuned itself (the remote's own zapping) from the box's log; the
        /// TV's app keeps its log to itself, so on Tizen only what Navi started counts (docs/parity.md).
        /// </summary>
        public override Task<string> LastChannel()
        {
            var id = Host.Setting(Id, "lastChannel") as string;
            return Task.FromResult(string.IsNullOrEmpty(id) ? null : id);
        }

        void Remember(string cid, long at)
        {
            if (Host.Setting(Id, "lastChannel") as string == cid && (Host.Setting(Id, "lastChannelAt") is double d && (long)d >= at)) return;
            Host.EditSettings(Id, st => { st["lastChannel"] = cid; st["lastChannelAt"] = (double)at; });
        }

        /// <summary>Back to the app as it is (it shows what it showed last).</summary>
        public override Task ResumeLive()
        {
            var app = AppPackage;
            if (Host.AppState(app) == AppRun.Missing) throw new IOException(T("swisscomtv.error.no_app_tv", Current.Name));
            Hand(app, null);
            return Task.CompletedTask;
        }

        /// <summary>
        /// The one place that hands live TV to the app: broadcast [id]'s page through Smart Hub's deep link, or (null) the
        /// app as it is. A better carrier (Samsung's MSF channel message, as the phone app switches the TV app's channel)
        /// replaces this.
        /// </summary>
        void Hand(string app, string id)
        {
            if (id == null) { Host.LaunchApp(app, null, null); return; }
            Host.LaunchApp(app, EdenResume, new Dictionary<string, string> { ["PAYLOAD"] = Payload(PathFor(id)) });
        }

        /// <summary>The app's page of broadcast [id] (template <c>paths.detail</c>).</summary>
        string PathFor(string id)
        {
            var tpl = (Host.Setting(Id, "paths") as Dictionary<string, object>)?.StrOrNull("detail") ?? DetailPath;
            return tpl.Replace("{id}", id);
        }

        /// <summary>The id of the broadcast running now on [c]: as fetched, else asked now; null without a guide or on failure.</summary>
        async Task<string> RunningNow(TvChannel c)
        {
            if (!EpgOn) return null;
            var now = NowMs;
            var g = Backend();
            var known = g.Known(c.Id, now);
            if (known?.Id != null) return known.Id;
            try
            {
                var w = await g.Window(new[] { c.Id }, now, now + MinuteMs).ConfigureAwait(false);
                return w.TryGetValue(c.Id, out var ps) ? ps.FirstOrDefault(p => p.Start <= now && now < p.End)?.Id : null;
            }
            catch (Exception e) { Host.Log("swisscomtv: now on " + c.Id + ": " + e.Message); return null; }
        }

        // ---- programme guide --------------------------------------------------------------------------------------------

        public override Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids) =>
            EpgOn ? Backend().NowNext(ids) : base.NowNext(ids);

        public override Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Guide(IReadOnlyList<string> ids, long from, long to) =>
            EpgOn ? Backend().Window(ids, from, to) : base.Guide(ids, from, to);

        // ---- phone setup ------------------------------------------------------------------------------------------------

        public override IReadOnlyList<PhoneStep> PhoneSteps()
        {
            var list = ChannelList();
            bool own = Host.Setting(Id, "channels") != null;
            var brand = Current;
            var other = Brands.First(b => b != brand);
            var steps = new List<PhoneStep>
            {
                new PhoneStep.Done(T("swisscomtv.phone.count", list.Count, own ? T("swisscomtv.phone.own") : T("swisscomtv.phone.preset"))),
                new PhoneStep.Text(T("swisscomtv.phone.brand_tv", brand.Name)),
                new PhoneStep.Action("brand", T("swisscomtv.phone.brand_switch_tv", other.Name)),
                new PhoneStep.Text(string.Join(" · ", list.Select(c => c.Number + " " + c.Name))),
                new PhoneStep.Input("add", T("swisscomtv.phone.add"), hint: T("swisscomtv.phone.add_hint")),
                new PhoneStep.Input("remove", T("swisscomtv.phone.remove"), hint: T("swisscomtv.phone.remove_hint")),
            };
            if (own) steps.Add(new PhoneStep.Action("reset", T("swisscomtv.phone.reset")));
            steps.Add(new PhoneStep.Action("epg", EpgOn ? T("swisscomtv.phone.epg_off") : T("swisscomtv.phone.epg_on")));
            steps.Add(new PhoneStep.Text(T("swisscomtv.phone.epg_note")));
            return steps;
        }

        static readonly Regex WithId = new Regex(@"^(\d{1,4})\s+(?:id:)?(\d{1,6})\s+(.+)$");
        static readonly Regex NumberName = new Regex(@"^(\d{1,4})\s+(.+)$");

        public override async Task<string> PhoneInput(string key, string value)
        {
            var v = (value ?? "").Trim();
            switch (key)
            {
                case "add":
                {
                    // "<number> <id> <name>", "<number> id:<id> <name>", or "<number> <name>" (the id from the brand's lineup).
                    TvChannel c;
                    var m = WithId.Match(v);
                    if (m.Success) c = new TvChannel(m.Groups[2].Value, int.Parse(m.Groups[1].Value), m.Groups[3].Value.Trim());
                    else
                    {
                        var m2 = NumberName.Match(v);
                        if (!m2.Success) return T("swisscomtv.error.add_format");
                        var name = m2.Groups[2].Value.Trim();
                        var hit = (await Backend().Lineup().ConfigureAwait(false)).FirstOrDefault(x => Norm(x.Name) == Norm(name));
                        if (hit == null) return T("swisscomtv.error.not_in_lineup", name);
                        c = new TvChannel(hit.Id, int.Parse(m2.Groups[1].Value), hit.Name);
                    }
                    EditChannels(all => all.Where(x => x.Number != c.Number && x.Id != c.Id).Concat(new[] { c }).ToList());
                    return null;
                }
                case "remove":
                {
                    bool found = EditChannels(all =>
                    {
                        var hit = all.FirstOrDefault(x => x.Number.ToString() == v) ?? all.FirstOrDefault(x => Norm(x.Name) == Norm(v));
                        return hit == null ? null : all.Where(x => x != hit).ToList();
                    });
                    return found ? null : T("swisscomtv.error.no_channel", v);
                }
                case "reset":
                    Host.EditSettings(Id, st => st.Remove("channels"));
                    return null;
                case "epg":
                    Host.EditSettings(Id, st =>
                    {
                        bool on = !(st.TryGetValue("epg", out var e) && e is bool b && !b);
                        st["epg"] = !on;
                    });
                    return null;
                case "brand":
                {
                    // A brand's id ("wingo", "blue"), or (the phone page's button) the other one.
                    var now = Current;
                    var to = Brands.FirstOrDefault(b => b.Id == v.ToLowerInvariant()) ?? Brands.First(b => b != now);
                    Host.SetSetting(Id, "brand", to.Id);
                    Recheck();
                    return null;
                }
            }
            return null;
        }

        /// <summary>"SRF zwei" → "srf2": lower case, no spaces or punctuation (but +), German number words as digits.</summary>
        public static string Norm(string s)
        {
            var k = (s ?? "").ToLowerInvariant();
            foreach (var (w, d) in new[] { ("eins", "1"), ("zwei", "2"), ("drei", "3"), ("vier", "4"), ("sieben", "7") }) k = k.Replace(w, d);
            return new string(k.Where(ch => char.IsLetterOrDigit(ch) || ch == '+').ToArray());
        }

        /// <summary>Android's preset, the owner's Wingo lineup (number, Swisscom id, name), read on the box 2026-11-21.</summary>
        public static readonly IReadOnlyList<TvChannel> Preset = new[]
        {
            (1, "399", "SRF 1"), (2, "401", "SRF zwei"), (3, "400", "SRF info"), (4, "25", "Das Erste"), (5, "656", "ZDF"),
            (6, "303", "ORF 1"), (7, "360", "RTL"), (8, "322", "ProSieben"), (9, "375", "SAT.1"), (12, "1221", "blue Zoom D"),
            (13, "4", "3+"), (14, "325", "Puls 8"), (15, "634", "3+ Adrenalin"), (16, "7", "3+ Movies"), (17, "1223", "SWISS1"),
            (18, "8", "3+ Series"), (19, "665", "3+ Emotion"), (20, "374", "3+ Focus"), (21, "1469", "3+ Crime"), (23, "405", "Star TV"),
        }.Select(x => new TvChannel(x.Item2, x.Item1, x.Item3)).ToList();
    }
}
