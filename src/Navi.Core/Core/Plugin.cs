using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core
{
    /// <summary>
    /// Plugin API of Navi, the port of the Android app's :core (NaviAndroidTV, core/Plugin.kt). The pages, the API and
    /// the local server only know these interfaces; every service (media library, smart home, the TV, consoles, music)
    /// is a plugin that implements one or more capabilities (Capabilities.cs). <see cref="PluginRegistry"/>
    /// is the only place that lists concrete plugins.
    ///
    /// Threading: methods returning a Task do network I/O (Android: "blocking", on worker threads); the others are
    /// cheap (no network). The TV runs .NET Core 2.1: no default interface methods, so Android's defaults live in the
    /// base classes (<see cref="PluginBase"/> and one per capability, e.g. <see cref="MediaLibraryBase"/>); a plugin with
    /// several capabilities derives from one and writes the others' members itself (the bases' static helpers hold the
    /// defaults that do more than "not offered").
    ///
    /// "None" in the models (Android's rule): an optional text or URL is null when there is none (never ""); texts a page
    /// always shows (a title, a subtitle, a label, a setup hint) are non-null and "" when empty. Counts, sizes and times
    /// are 0 when unknown unless the member says otherwise (-1 where 0 is a real value, e.g.
    /// <see cref="IMusicService.Count"/>; null in <see cref="PlayedTitle"/>).
    /// </summary>
    public interface IPlugin
    {
        /// <summary>Stable id, also the config section <c>plugins.&lt;id&gt;</c> and the secret prefix <c>&lt;id&gt;.</c>.</summary>
        string Id { get; }
        string Name { get; }
        string Description { get; }

        /// <summary>Secret names this plugin reads (written via the API or the phone page, never readable). Full name: "&lt;id&gt;.&lt;name&gt;".</summary>
        IReadOnlyList<string> SecretNames { get; }

        /// <summary>
        /// Text settings a person fills in once (server address, token). Navi renders them on its phone setup page; plain
        /// values go to <c>plugins.&lt;id&gt;.&lt;key&gt;</c>, secret ones to the secret "&lt;id&gt;.&lt;key&gt;" (list it in
        /// <see cref="SecretNames"/>).
        /// </summary>
        IReadOnlyList<Field> Fields { get; }

        /// <summary>
        /// Keys of <c>plugins.&lt;id&gt;</c> an API client may not change: where the plugin sends its tokens and which
        /// certificates it trusts. They change only on the TV, on the phone setup page or from the developer Mac. Default:
        /// the <see cref="Field.Address"/> fields; add certificate pins and ports.
        /// </summary>
        ISet<string> ProtectedKeys { get; }

        /// <summary>
        /// Open-source code the plugin ships besides Navi's own: one line each (what, under which licences, where the full
        /// texts are). Einstellungen → System lists them. Cheap.
        /// </summary>
        IReadOnlyList<string> Licenses { get; }

        /// <summary>Called once at start. Keep it cheap: no network.</summary>
        void Init(IPluginHost host);

        /// <summary>Configured/paired and ready to use. Cheap, no network.</summary>
        PluginStatus Status();

        /// <summary>Guided setup (login, pairing). Null if the plugin needs none.</summary>
        SetupFlow Setup();

        /// <summary>
        /// Whether <see cref="Setup"/> offers a guided setup; Navi asks this to choose a page (the flow is built only when
        /// it opens). Cheap. The default asks <see cref="Setup"/>; a plugin may answer directly.
        /// </summary>
        bool HasSetup { get; }

        /// <summary>Extra tools for the control API / MCP.</summary>
        IReadOnlyList<Tool> Tools();

        /// <summary>
        /// The plugin's section on the phone setup page (/setup, and for agents via MCP <c>navi_setup_*</c>):
        /// explanations, buttons that open pages, values to copy, fields. Default: one field per entry of
        /// <see cref="Fields"/>. May depend on the state (a login button once a client id is set). Cheap, no network.
        /// </summary>
        IReadOnlyList<PhoneStep> PhoneSteps();

        /// <summary>
        /// A value from the phone page or an agent. Values of <see cref="Fields"/> are stored by Navi before this is
        /// called (<see cref="Field.Address"/> values only when they are an address; a new address removes the plugin's
        /// secrets; <see cref="PluginRegistry.ApplyInput"/>). Returns null when fine, else a message for the person.
        /// May log in (network).
        /// </summary>
        Task<string> PhoneInput(string key, string value);

        /// <summary>
        /// Tizen-only: a read-only check of the connection (reachable, answers, signed in) for the developer endpoint and
        /// the settings page. Never changes anything on the service or the device. Returns a short English line when it
        /// works; a failure (unreachable, refused login, an error status) throws (<see cref="Net.Http.Unauthorized"/>,
        /// <see cref="Net.Http.StatusError"/>, an IOException in the UI language), so „Dienste prüfen“ words it.
        /// </summary>
        Task<string> Check();
    }

    /// <summary>One element of a plugin's phone setup section (rendered by Navi; no HTML in plugins).</summary>
    public abstract class PhoneStep
    {
        PhoneStep() { }

        /// <summary>The element's type on the wire (the phone page's JSON and MCP <c>navi_setup_list</c>).</summary>
        public abstract string Kind { get; }

        public sealed class Text : PhoneStep
        {
            public string Value { get; }
            public Text(string text) { Value = text ?? ""; }
            public override string Kind => "text";
        }

        /// <summary>A button that opens [Url] (in a new tab).</summary>
        public sealed class Link : PhoneStep
        {
            public string Label { get; }
            public string Url { get; }
            public Link(string label, string url) { Label = label ?? ""; Url = url ?? ""; }
            public override string Kind => "link";
        }

        /// <summary>A value with a copy button (e.g. a redirect URI).</summary>
        public sealed class Copy : PhoneStep
        {
            public string Label { get; }
            public string Value { get; }
            public Copy(string label, string value) { Label = label ?? ""; Value = value ?? ""; }
            public override string Kind => "copy";
        }

        /// <summary>A field; saved through <see cref="IPlugin.PhoneInput"/>. [Button]: its button's label ("" = „Speichern“).</summary>
        public sealed class Input : PhoneStep
        {
            public string Key { get; }
            public string Label { get; }
            public bool Secret { get; }
            public string Hint { get; }
            public string Button { get; }
            public Input(string key, string label, bool secret = false, string hint = "", string button = "")
            { Key = key ?? ""; Label = label ?? ""; Secret = secret; Hint = hint ?? ""; Button = button ?? ""; }
            public override string Kind => "input";
        }

        /// <summary>Set up (shown in green).</summary>
        public sealed class Done : PhoneStep
        {
            public string Value { get; }
            public Done(string text) { Value = text ?? ""; }
            public override string Kind => "done";
        }

        /// <summary>A button that runs something on the TV (sent to <see cref="IPlugin.PhoneInput"/> with [Key]).</summary>
        public sealed class Action : PhoneStep
        {
            public string Key { get; }
            public string Label { get; }
            public Action(string key, string label) { Key = key ?? ""; Label = label ?? ""; }
            public override string Kind => "action";
        }

        /// <summary>The key a field or button sends to <see cref="IPlugin.PhoneInput"/>; null for the other elements.</summary>
        public static string KeyOf(PhoneStep s) => s is Input i ? i.Key : s is Action a ? a.Key : null;

        /// <summary>The element as the phone page and MCP <c>navi_setup_list</c> send it.</summary>
        public Dictionary<string, object> ToJson()
        {
            var o = new Dictionary<string, object> { ["type"] = Kind };
            switch (this)
            {
                case Link l: o["label"] = l.Label; o["url"] = l.Url; break;
                case Copy c: o["label"] = c.Label; o["value"] = c.Value; break;
                case Input i: o["key"] = i.Key; o["label"] = i.Label; o["secret"] = i.Secret; o["hint"] = i.Hint; break;
                case Action a: o["key"] = a.Key; o["label"] = a.Label; break;
                case Text t: o["text"] = t.Value; break;
                case Done d: o["text"] = d.Value; break;
            }
            return o;
        }
    }

    /// <summary>
    /// [Text] the whole status for Einstellungen → Dienste („Nicht eingerichtet · am Handy einrichten“); [Short] the state
    /// alone for a list row such as Profil's („Nicht eingerichtet“, at most ≈ 24 characters; core's <c>plugin.short.*</c>
    /// words where they fit), null = none (a ready plugin, or [Text] is short already). Android's PluginStatus (8a414c0).
    /// </summary>
    public sealed class PluginStatus
    {
        public bool Ready { get; }
        public string Text { get; }
        public string Short { get; }
        public PluginStatus(bool ready, string text, string shortText = null) { Ready = ready; Text = text ?? ""; Short = shortText; }
    }

    /// <summary>
    /// [Address]: where the plugin sends its tokens (a server URL, the TV's host). Navi stores only a valid address
    /// (normalized: no trailing slash), removes the plugin's secrets when it changes (log in again), and keeps API
    /// clients from changing it (<see cref="IPlugin.ProtectedKeys"/>).
    /// </summary>
    public sealed class Field
    {
        public string Key { get; }
        public string Label { get; }
        public bool Secret { get; }
        public string Hint { get; }
        public bool Address { get; }

        public Field(string key, string label, bool secret = false, string hint = "", bool address = false)
        { Key = key; Label = label ?? ""; Secret = secret; Hint = hint ?? ""; Address = address; }
    }

    /// <summary>
    /// What a plugin gets from Navi (Android's PluginHost): the union of the narrow parts below (Android's split of
    /// PluginHost.kt into PluginSettings, SecretStore, DeviceAccess, PhoneLink and LibraryBroker). A plugin keeps the
    /// whole host; a helper class of it takes only the part it uses (its settings, its secrets), so a check fakes that
    /// part alone. Config and secrets are shared by the UI app and the background service: every write goes through
    /// <see cref="Config"/>/<see cref="Secrets"/>. The box's shell (Android's shellReady, shell, showBox) has no
    /// counterpart on a TV.
    /// </summary>
    public interface IPluginHost : IPluginSettings, ISecretStore, IDeviceAccess, IPhoneLink, ILibraryBroker
    {
        /// <summary>Tizen-only: a diagnostics line (never with secrets; Navi scrubs them too).</summary>
        void Log(string text);
    }

    /// <summary>The plugin's config section <c>plugins.&lt;id&gt;</c> (Android's PluginSettings).</summary>
    public interface IPluginSettings
    {
        /// <summary>A value of the plugin's config section (<c>plugins.&lt;id&gt;</c>), null when unset. Any thread.</summary>
        object Setting(string pluginId, string key);

        /// <summary>Sets (null removes) a value of the plugin's config section and saves the config (any thread, returns at once).</summary>
        void SetSetting(string pluginId, string key, object value);

        /// <summary>
        /// Changes the plugin's settings in one step, then saves: [block] gets a copy of the section, and what it changed
        /// is written back while no other plugin edit of this process runs. [block] must be quick (no I/O, no waiting).
        /// </summary>
        void EditSettings(string pluginId, Action<Dictionary<string, object>> block);

        /// <summary>Tizen-only: the TV's whole config (external sources, home tiles …), read-only for plugins.</summary>
        Config Config { get; }
    }

    /// <summary>The plugin's secrets, named <c>&lt;id&gt;.&lt;name&gt;</c> (<see cref="IPlugin.SecretNames"/>; Android's SecretStore).</summary>
    public interface ISecretStore
    {
        /// <summary>A secret ("&lt;id&gt;.&lt;name&gt;"); "" when unset. Never logged, never returned by an endpoint.</summary>
        string Secret(string name);

        /// <summary>Sets a secret; null or "" deletes it.</summary>
        void SetSecret(string name, string value);

        /// <summary>
        /// Tizen-only: a secret read from the file right now. The UI app and the background service share it, and the
        /// other one may have renewed a token a moment ago (use it before giving up on a rejected one).
        /// </summary>
        string FreshSecret(string name);
    }

    /// <summary>
    /// The TV itself: other apps, and Navi back in front (Android's DeviceAccess; its box shell and showBox have no
    /// counterpart on a TV, <see cref="AppState"/> and <see cref="LaunchApp"/> are Tizen's own).
    /// </summary>
    public interface IDeviceAccess
    {
        /// <summary>
        /// Starts the app [appId] (e.g. a music player that must run to be reachable) and brings Navi back to the front
        /// after [returnAfterMs] (0: stay in the app); the app keeps running in the background.
        /// </summary>
        void LaunchInBackground(string appId, long returnAfterMs);

        /// <summary>Brings Navi back to the front now (and cancels the pending return of <see cref="LaunchInBackground"/>).</summary>
        void ReturnToNavi();

        /// <summary>Tizen-only: whether the app [appId] is installed and how it runs now (calls into the TV's app manager: a worker).</summary>
        AppRun AppState(string appId);

        /// <summary>
        /// Tizen-only: starts [appId] with [operation] and the extra data [extra] (one AppControl launch request; Smart
        /// Hub's deep link is operation eden_resume with the extra PAYLOAD). Throws with the platform's message when it
        /// cannot.
        /// </summary>
        void LaunchApp(string appId, string operation, IReadOnlyDictionary<string, string> extra);
    }

    /// <summary>Navi's server as the phone and the browser reach it (Android's PhoneLink).</summary>
    public interface IPhoneLink
    {
        /// <summary>Base URL where browser redirects (OAuth) reach Navi: the background service's API ("https://&lt;TV&gt;:8770", or config api.url).</summary>
        string BaseUrl { get; }

        /// <summary>The phone setup page (fresh PIN if needed) with its PIN, scrolled to [pluginId].</summary>
        string PhoneSetupUrl(string pluginId);
    }

    /// <summary>The media library's active account, lent to another plugin (Android's LibraryBroker, f542272: Seerr's login, H2).</summary>
    public interface ILibraryBroker
    {
        /// <summary>
        /// The media library's active account (profiles, I1; never the demo's), "" when none: a plugin keeps a login per
        /// account (H2). Cheap.
        /// </summary>
        string LibraryAccount { get; }

        /// <summary>
        /// Approves another app's login [code] with the media library's active account (<see cref="IMediaLibrary.ApproveLogin"/>);
        /// false when the library cannot or refused. Never throws.
        /// </summary>
        Task<bool> ApproveLibraryLogin(string code);
    }

    /// <summary>Tizen-only: another app as the TV sees it (<see cref="IDeviceAccess.AppState"/>).</summary>
    public enum AppRun
    {
        /// <summary>Not installed.</summary>
        Missing,
        /// <summary>Installed, not running.</summary>
        Stopped,
        /// <summary>Running behind another app (also started ahead by the TV, Samsung's prelaunch).</summary>
        Background,
        /// <summary>In front.</summary>
        Front,
    }

    /// <summary>A plugin that receives a browser redirect (OAuth) at <c>&lt;BaseUrl&gt;/callback/&lt;id&gt;</c>; returns a short message.</summary>
    public interface IHttpCallback : IPlugin
    {
        Task<string> OnCallback(IDictionary<string, string> query);
    }

    // ---- setup flows (UI-free; Navi renders them) ---------------------------------------------------------------------

    /// <summary>
    /// A plugin that can find its service on the home network for the setup wizard (Android's Discoverable, owner
    /// 2026-12-04: addresses found instead of typed on the phone): Jellyfin by its UDP broadcast, a Samsung TV by SSDP,
    /// Home Assistant by mDNS. A plugin implements it beside its capability (no base class: no defaults).
    /// </summary>
    public interface IDiscoverable
    {
        /// <summary>
        /// What answers on the home network now, best first, within about [timeoutMs]; empty when nothing does. Never
        /// fails (the task does not fault).
        /// </summary>
        Task<IReadOnlyList<Found>> Discover(long timeoutMs = 3000);

        /// <summary>
        /// Takes [found] as this plugin's address (the same validation as the phone page's field,
        /// <see cref="PluginRegistry.ApplyInput"/>); null = ok, else why not, for the person.
        /// </summary>
        Task<string> UseFound(Found found);
    }

    /// <summary>
    /// A service <see cref="IDiscoverable"/> found: [Name] as it calls itself (e.g. „Medienserver“, „Samsung Q60R“),
    /// [Address] its URL or host, [Detail] one more line ("" = none).
    /// </summary>
    public sealed class Found
    {
        public string Name { get; }
        public string Address { get; }
        public string Detail { get; }
        public Found(string name, string address, string detail = "") { Name = name ?? ""; Address = address ?? ""; Detail = detail ?? ""; }
    }

    /// <summary>A guided setup. It runs on a worker thread and talks to the person through <see cref="ISetupUi"/>.</summary>
    public delegate Task SetupFlow(ISetupUi ui);

    public interface ISetupUi
    {
        /// <summary>Shows a status: a title line, an optional big code, and a hint.</summary>
        void Show(string status, string code = null, string hint = "");

        /// <summary>Asks for text (e.g. a PIN); null when cancelled.</summary>
        Task<string> Ask(string prompt, bool numeric);

        /// <summary>Offers buttons; the chosen index, -1 when cancelled.</summary>
        Task<int> Choose(string prompt, IReadOnlyList<string> options);

        /// <summary>
        /// Shows [url] as a QR code to open on a phone (logins, the phone setup page), with [caption]; it stays until the
        /// next <see cref="Show"/>/<see cref="Link"/> or until the flow ends.
        /// </summary>
        void Link(string url, string caption = "");

        bool Cancelled { get; }
    }

    // ---- tools (control API / MCP) ------------------------------------------------------------------------------------

    public sealed class ToolParam
    {
        public string Name { get; }
        public string Description { get; }
        public bool Required { get; }
        /// <summary>The allowed values; null = any.</summary>
        public IReadOnlyList<string> Options { get; }

        public ToolParam(string name, string description, bool required = true, IReadOnlyList<string> options = null)
        { Name = name; Description = description ?? ""; Required = required; Options = options; }
    }

    /// <summary>A callable tool. [Run] gets the JSON arguments and returns text or JSON; it may throw <see cref="ToolError"/>.</summary>
    public sealed class Tool
    {
        public string Name { get; }
        public string Description { get; }
        public IReadOnlyList<ToolParam> Params { get; }
        public Func<Dictionary<string, object>, Task<object>> Run { get; }

        public Tool(string name, string description, IReadOnlyList<ToolParam> parameters, Func<Dictionary<string, object>, Task<object>> run)
        { Name = name; Description = description ?? ""; Params = parameters ?? new ToolParam[0]; Run = run; }
    }

    public sealed class ToolError : Exception
    {
        public ToolError(string message) : base(message) { }
    }

    // ---- defaults ------------------------------------------------------------------------------------------------------

    /// <summary>Android's defaults of <see cref="IPlugin"/> and helpers for the plugin's own settings and secrets.</summary>
    public abstract class PluginBase : IPlugin
    {
        static readonly IReadOnlyList<string> NoNames = new string[0];
        static readonly IReadOnlyList<Field> NoFields = new Field[0];
        static readonly IReadOnlyList<Tool> NoTools = new Tool[0];

        public abstract string Id { get; }
        public abstract string Name { get; }
        public virtual string Description => "";
        public virtual IReadOnlyList<string> SecretNames => NoNames;
        public virtual IReadOnlyList<Field> Fields => NoFields;
        public virtual ISet<string> ProtectedKeys => new HashSet<string>(Fields.Where(f => f.Address).Select(f => f.Key));
        public virtual IReadOnlyList<string> Licenses => NoNames;

        protected IPluginHost Host { get; private set; }

        public virtual void Init(IPluginHost host) => Host = host;

        public abstract PluginStatus Status();

        public virtual SetupFlow Setup() => null;

        public virtual bool HasSetup => Setup() != null;

        public virtual IReadOnlyList<Tool> Tools() => NoTools;

        public virtual IReadOnlyList<PhoneStep> PhoneSteps() => Fields.Select(f => (PhoneStep)new PhoneStep.Input(f.Key, f.Label, f.Secret, f.Hint)).ToList();

        public virtual Task<string> PhoneInput(string key, string value) => Task.FromResult<string>(null);

        public virtual Task<string> Check() => Task.FromResult(Status().Text);

        /// <summary>A setting of this plugin as text ([def] when unset).</summary>
        protected string S(string key, string def = "")
        {
            var v = Host.Setting(Id, key);
            return v == null ? def : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>A numeric setting of this plugin ([def] when unset or not a number).</summary>
        protected long N(string key, long def = 0)
        {
            var v = Host.Setting(Id, key);
            if (v is double d) return (long)d;
            if (v is long l0) return l0;
            if (v is int i0) return i0;
            return v is string s && long.TryParse(s, out var l) ? l : def;
        }

        protected void Put(string key, object value) => Host.SetSetting(Id, key, value);

        /// <summary>A secret of this plugin by its short name ("token" → "&lt;id&gt;.token").</summary>
        protected string Secret(string name) => Host.Secret(Id + "." + name);

        protected void SetSecret(string name, string value) => Host.SetSecret(Id + "." + name, value);

        /// <summary>The secret as the file has it now (the other process may have renewed it).</summary>
        protected string FreshSecret(string name) => Host.FreshSecret(Id + "." + name);

        protected static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
