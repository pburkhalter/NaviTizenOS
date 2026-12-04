using System;

namespace Navi.Core.Navigation
{
    /// <summary>
    /// The keys of the subpages outside the navigation model (Android's nav/Routes.kt, docs/navigation.md): built here,
    /// never by hand. Destinations ("watch", "home" …) are <see cref="Nav"/>'s keys. <see cref="Parse"/> is the one reading
    /// of a key (the app and the API switch to it).
    /// </summary>
    public static class Routes
    {
        public const string Wizard = "wizard";
        /// <summary>The phone setup page (QR code, PIN) without a section.</summary>
        public const string Phone = "phone";
        /// <summary>Omni (Android 96f3733): a title the API brought to the front (<see cref="Content.Omni"/>).</summary>
        public const string Omni = "omni";

        const string SetupPrefix = "setup:";
        const string PhonePrefix = "phone:";
        const string PairPrefix = "pair:";

        /// <summary>
        /// Where plugin [p] is set up: its guided flow when it has one (<see cref="IPlugin.HasSetup"/>: login, pairing,
        /// permissions), else the phone page at its section (addresses and tokens). The one rule for every page and status view.
        /// </summary>
        public static string Setup(IPlugin p) => p.HasSetup ? Flow(p.Id) : PhoneAt(p.Id);

        /// <summary>
        /// <see cref="Setup"/> for a plugin that has anything to set up (a guided flow or steps on the phone page), else
        /// null: lists of services (Einstellungen → Dienste &amp; Zugänge, Profil) offer OK only then, never an
        /// empty phone section.
        /// </summary>
        public static string SetupOrNull(IPlugin p) => p.HasSetup || p.PhoneSteps().Count > 0 ? Setup(p) : null;

        /// <summary>The guided setup flow of plugin [pluginId] (only for a plugin that has one).</summary>
        public static string Flow(string pluginId) => SetupPrefix + pluginId;

        /// <summary>The phone setup page, scrolled to [anchor] (a plugin id or a section such as the home section).</summary>
        public static string PhoneAt(string anchor = null) => string.IsNullOrEmpty(anchor) ? Phone : PhonePrefix + anchor;

        /// <summary>The TV's answer to pairing request [id] ("Zulassen").</summary>
        public static string Pair(string id) => PairPrefix + id;

        /// <summary>What a page key stands for: one of the subclasses (Android's sealed interface Route).</summary>
        public abstract class Route
        {
            Route() { }

            /// <summary>The key or id the route carries (for equality).</summary>
            protected abstract string Value { get; }

            public override bool Equals(object o) => o != null && o.GetType() == GetType() && ((Route)o).Value == Value;
            public override int GetHashCode() => GetType().GetHashCode() * 31 + (Value?.GetHashCode() ?? 0);
            public override string ToString() => GetType().Name + "(" + Value + ")";

            /// <summary>A destination or a plain subpage (<see cref="Wizard"/>, <see cref="Phone"/>; Android's "share" is platform).</summary>
            public sealed class Page : Route
            {
                public string Key { get; }
                public Page(string key) { Key = key; }
                protected override string Value => Key;
            }

            public sealed class Setup : Route
            {
                public string PluginId { get; }
                public Setup(string pluginId) { PluginId = pluginId; }
                protected override string Value => PluginId;
            }

            public sealed class Phone : Route
            {
                public string Anchor { get; }
                public Phone(string anchor) { Anchor = anchor; }
                protected override string Value => Anchor;
            }

            public sealed class PairRequest : Route
            {
                public string Id { get; }
                public PairRequest(string id) { Id = id; }
                protected override string Value => Id;
            }
        }

        public static Route Parse(string key)
        {
            if (key.StartsWith(SetupPrefix, StringComparison.Ordinal)) return new Route.Setup(key.Substring(SetupPrefix.Length));
            if (key.StartsWith(PhonePrefix, StringComparison.Ordinal)) return new Route.Phone(key.Substring(PhonePrefix.Length));
            if (key.StartsWith(PairPrefix, StringComparison.Ordinal)) return new Route.PairRequest(key.Substring(PairPrefix.Length));
            return new Route.Page(key);
        }
    }
}
