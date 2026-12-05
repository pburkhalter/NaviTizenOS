using System;
using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Settings
{
    /// <summary>
    /// The settings as data (Android's settings/Settings.kt, Android's docs/design.md → Einstellungen): categories, each a list of
    /// items of one kind per kind of setting. UI-free: Einstellungen renders them as the design's split lists and choice
    /// pages (Ui/Pages/Settings). A setting is added once, here (<see cref="SettingsModel"/>).
    ///
    /// Getters are read where a value is shown (a renderer asks again after a change); texts are made when a category is
    /// built (<see cref="SettingsCategory.Items"/>), like every UI text.
    /// </summary>
    public abstract class SettingItem
    {
        SettingItem() { }

        /// <summary>A section heading ("Sprache", "Dienste"); never repeats the row under it.</summary>
        public sealed class Heading : SettingItem
        {
            public string Text { get; }
            public Heading(string text) { Text = text ?? ""; }
        }

        /// <summary>
        /// A short explanation of the section it follows (one or two lines). Tizen: [visible] hides it while it does not
        /// apply (Android's restart row, which a TV app cannot offer, becomes such a note).
        /// </summary>
        public sealed class Note : SettingItem
        {
            public string Text { get; }
            public Func<bool> Visible { get; }
            public Note(string text, Func<bool> visible = null) { Text = text ?? ""; Visible = visible ?? Always; }
        }

        /// <summary>On/off: OK switches. [Sub] is a second line; [Describe] one per state instead (what "off" stops), null = [Sub].</summary>
        public sealed class Toggle : SettingItem
        {
            public string Label { get; }
            public string Sub { get; }
            public Func<bool> Get { get; }
            public Func<bool, string> Describe { get; }
            public Action<bool> Set { get; }

            public Toggle(string label, string sub, Func<bool> get, Action<bool> set, Func<bool, string> describe = null)
            {
                Label = label ?? ""; Sub = sub ?? ""; Get = get; Set = set; Describe = describe;
            }

            /// <summary>The second line for the current state.</summary>
            public string Subtitle() => Describe?.Invoke(Get()) ?? Sub;
        }

        /// <summary>One of a few values ([Options]: value → label); [Describe] explains a value (a second line), null = nothing.</summary>
        public sealed class Choice : SettingItem
        {
            public string Label { get; }
            public IReadOnlyList<(string Value, string Label)> Options { get; }
            public Func<string> Get { get; }
            public Action<string> Set { get; }
            public Func<string, string> Describe { get; }

            public Choice(string label, IReadOnlyList<(string Value, string Label)> options, Func<string> get, Action<string> set,
                Func<string, string> describe = null)
            {
                Label = label ?? ""; Options = options; Get = get; Set = set; Describe = describe;
            }

            /// <summary>The label of the current value (the first option's for a value that is not offered).</summary>
            public string Current()
            {
                var v = Get();
                foreach (var o in Options) if (o.Value == v) return o.Label;
                return Options.Count > 0 ? Options[0].Label : "";
            }
        }

        /// <summary>A level 0..100 in [Step]s (Left/Right); [Set] runs after every step.</summary>
        public sealed class Slider : SettingItem
        {
            public string Label { get; }
            public Func<int> Get { get; }
            public int Step { get; }
            public Action<int> Set { get; }

            public Slider(string label, Func<int> get, Action<int> set, int step = 5)
            {
                Label = label ?? ""; Get = get; Set = set; Step = step;
            }
        }

        /// <summary>
        /// Opens or does something ([Run]; null = nothing to do), with an optional status [Value] ("bereit", "Einrichten").
        /// [Visible] hides it while it does not apply.
        /// </summary>
        public sealed class Action : SettingItem
        {
            public string Label { get; }
            public string Sub { get; }
            public string Value { get; }
            public bool Chevron { get; }
            public Func<bool> Visible { get; }
            public System.Action Run { get; }

            public Action(string label, System.Action run, string sub = "", string value = "", bool chevron = true, Func<bool> visible = null)
            {
                Label = label ?? ""; Run = run; Sub = sub ?? ""; Value = value ?? ""; Chevron = chevron; Visible = visible ?? Always;
            }
        }

        /// <summary>An entry that can be removed (a tile, a scene, a paired client): OK, then OK again.</summary>
        public sealed class Removable : SettingItem
        {
            public string Label { get; }
            public string Sub { get; }
            public System.Action Remove { get; }
            public Removable(string label, string sub, System.Action remove) { Label = label ?? ""; Sub = sub ?? ""; Remove = remove; }
        }

        /// <summary>Read-only: [Label] and [Value]; [Stacked] for a long value (a fingerprint).</summary>
        public sealed class Info : SettingItem
        {
            public string Label { get; }
            public string Value { get; }
            public bool Stacked { get; }
            public Info(string label, string value, bool stacked = false) { Label = label ?? ""; Value = value ?? ""; Stacked = stacked; }
        }

        /// <summary>
        /// A list of parts to switch on and off and put in order (owner 2026-11-29, A7: Für dich's rows): [Title] and [Text]
        /// explain it, [Names] each id's label and a muted hint after it, [Get] the ids in order with their state, [Set]
        /// keeps a new order (null: the standard).
        /// </summary>
        public sealed class Order : SettingItem
        {
            public string Label { get; }
            public string Title { get; }
            public string Text { get; }
            public string What { get; }
            public Func<string, (string name, string hint)> Names { get; }
            public Func<List<KeyValuePair<string, bool>>> Get { get; }
            public Action<IReadOnlyList<KeyValuePair<string, bool>>> Set { get; }
            /// <summary>The panel's count line for (parts, parts on); null: Für dich's („6 Reihen · 4 sichtbar · Filme“).</summary>
            public Func<int, int, string> Meta { get; }
            public Order(string label, string title, string text, string what, Func<string, (string, string)> names,
                Func<List<KeyValuePair<string, bool>>> get, Action<IReadOnlyList<KeyValuePair<string, bool>>> set, Func<int, int, string> meta = null)
            { Label = label; Title = title; Text = text; What = what; Names = names; Get = get; Set = set; Meta = meta; }
        }

        /// <summary>
        /// Which apps a page ("watch", "music") shows: all apps, each on or off; [Toggle] returns the new state. Tizen: the
        /// list of the TV's apps is the UI's (ApplicationManager is not in Navi.Core), so a renderer lists them itself and
        /// asks this item by application id.
        /// </summary>
        public sealed class Apps : SettingItem
        {
            public string Page { get; }
            public Func<string, bool> IsOn { get; }
            /// <summary>Android's name; it hides the nested <see cref="SettingItem.Toggle"/> row type inside this class only.</summary>
            public new Func<string, bool> Toggle { get; }
            public Apps(string page, Func<string, bool> isOn, Func<string, bool> toggle) { Page = page; IsOn = isOn; Toggle = toggle; }
        }

        static bool Always() => true;
    }

    /// <summary>
    /// A category of the settings ("Allgemein", "Klänge" …); [Items] builds its rows (texts made now, values read later);
    /// [Headings] its section headings in order without building it (the overview lists the first ones). [Icon] is an
    /// icon name (Android's ic_&lt;name&gt;).
    /// </summary>
    public sealed class SettingsCategory
    {
        public string Id { get; }
        public string Label { get; }
        public string Icon { get; }
        public Func<IReadOnlyList<string>> Headings { get; }
        public Func<IReadOnlyList<SettingItem>> Items { get; }

        public SettingsCategory(string id, string label, string icon, Func<IReadOnlyList<string>> headings, Func<IReadOnlyList<SettingItem>> items)
        {
            Id = id; Label = label; Icon = icon; Headings = headings; Items = items;
        }

        /// <summary>The headings as <see cref="Items"/> writes them (what <see cref="Headings"/> must equal; a test seam: SettingsChecks compare them).</summary>
        public static IReadOnlyList<string> HeadingsOf(IEnumerable<SettingItem> items) =>
            items.OfType<SettingItem.Heading>().Select(h => h.Text).ToList();
    }

    /// <summary>
    /// What the settings need from the launcher, so the model stays free of views (Android's SettingsHost).
    /// Tizen: the sounds, the music, the files and the platform live in the UI app, so the rows that act on them at once
    /// ask the host; a restart goes through the background service (<see cref="Restart"/>: an app cannot relaunch itself).
    /// </summary>
    public interface ISettingsHost
    {
        /// <summary>Opens a page or subpage (wizard, phone, setup:&lt;plugin&gt;).</summary>
        void Open(string key);

        /// <summary>Plays an effect with the sound settings as they are now (a row just changed them).</summary>
        void PlaySound(string name);

        /// <summary>The fairy's call, now (Ruf der Fee switched on).</summary>
        void FairyCall();

        /// <summary>The background music's volume changed (a playing loop follows at once).</summary>
        void MusicVolumeChanged();

        /// <summary>
        /// The apps page [page] ("watch", "music") shows now, in order, by application id (Tizen: while the config names
        /// none, the page's favourites found by name among the TV's apps).
        /// </summary>
        IReadOnlyList<string> AppsOf(string page);

        /// <summary>Open-source parts the app itself ships (the Roboto font): one line each; the plugins add theirs.</summary>
        IReadOnlyList<string> Licenses { get; }

        /// <summary>This TV („Samsung QE55…“, the model when the system names one): Einstellungen → System's Tizen section.</summary>
        string Tv { get; }

        /// <summary>
        /// The system Navi runs on (System's info; Android's SettingsHost.platform()): read ahead on a worker, never I/O
        /// here; a later reading calls <see cref="Changed"/>.
        /// </summary>
        Platform Platform();

        /// <summary>
        /// The control API as last read off the UI thread (address, certificate, whether the service listens); null until
        /// the first reading. <see cref="Changed"/> follows a new reading.
        /// </summary>
        ApiState Api { get; }

        /// <summary>The developer server's address ("127.0.0.1:8765, 192.168.1.10"), Tizen's own.</summary>
        string DeveloperServer { get; }

        /// <summary>Values shown by the rows changed outside them (a service check, a new reading of the API): the shown category is built again.</summary>
        void Changed();

        /// <summary>
        /// Saves the config and starts Navi again (Android's SettingsHost.restart: a design switch). Tizen: a UI app cannot
        /// relaunch itself, so Navi's background service launches it once this process has ended.
        /// </summary>
        void Restart();
    }

    /// <summary>
    /// The system under Navi as Einstellungen → System shows it (owner 2026-12-05; Android's settings.Platform): [Os] its
    /// name and version („Tizen 5.0“; Android: „Android 12 (API 31)“), [OsBuilt] the system's build date and [Patch] its
    /// security patch (epoch ms; null: none or not known — Tizen has no patch level), [Kernel] the kernel's release („Linux
    /// 4.1.10“; null: not known) and [KernelBuilt] its build date (null: not known). Facts only; the model words them.
    /// </summary>
    public sealed class Platform
    {
        public string Os { get; }
        public long? OsBuilt { get; }
        public long? Patch { get; }
        public string Kernel { get; }
        public long? KernelBuilt { get; }

        public Platform(string os, long? osBuilt, long? patch, string kernel, long? kernelBuilt)
        {
            Os = os ?? ""; OsBuilt = osBuilt; Patch = patch; Kernel = kernel; KernelBuilt = kernelBuilt;
        }

        public override bool Equals(object o) => o is Platform p && p.Os == Os && p.OsBuilt == OsBuilt && p.Patch == Patch &&
            p.Kernel == Kernel && p.KernelBuilt == KernelBuilt;

        public override int GetHashCode() => (Os + "|" + OsBuilt + "|" + Patch + "|" + Kernel + "|" + KernelBuilt).GetHashCode();

        /// <summary>A date as written, at noon here (no time zone moves it to another day): epoch ms.</summary>
        public static long Ms(DateTime day) =>
            new DateTimeOffset(new DateTime(day.Year, day.Month, day.Day, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
    }

    /// <summary>The control API as Einstellungen → System shows it (Tizen: served by the background service).</summary>
    public sealed class ApiState
    {
        /// <summary>Where clients reach it ("https://192.168.1.30:8770").</summary>
        public string BaseUrl { get; }
        /// <summary>The certificate's SHA-256 ("AB:CD:…"), "" while the service has made none.</summary>
        public string Fingerprint { get; }
        /// <summary>The service runs and listens.</summary>
        public bool Running { get; }

        public ApiState(string baseUrl, string fingerprint, bool running)
        {
            BaseUrl = baseUrl ?? ""; Fingerprint = fingerprint ?? ""; Running = running;
        }

        public override bool Equals(object o) => o is ApiState a && a.BaseUrl == BaseUrl && a.Fingerprint == Fingerprint && a.Running == Running;
        public override int GetHashCode() => (BaseUrl + "|" + Fingerprint + "|" + Running).GetHashCode();
    }
}
