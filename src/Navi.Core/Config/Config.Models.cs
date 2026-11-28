using System;
using System.Collections.Generic;
using System.Globalization;
using static Navi.Core.Strings;

namespace Navi.Core
{
    /// <summary>
    /// An external source on a TV input (console, player, …; config `sources[]`). [Category] decides where the UI shows
    /// it ("console" → Spielen; "live" → Ansehen's Live-TV: a TV receiver the TV switches to like a console, owner
    /// 2026-11-27, Android's ExternalSource.LIVE). [Source] = "&lt;plugin&gt;:&lt;id&gt;" of a source control that brings it onto the screen
    /// ("samsungtv:HDMI3"); "" = not detected yet, the card shows [Hint] instead. [Hdmi] 0 = unknown.
    /// </summary>
    public sealed class ExternalSource
    {
        public const string Console = "console", Player = "player", Other = "other", Live = "live";
        public static readonly string[] Categories = { Console, Player, Other, Live };
        const int DefaultColor = unchecked((int)0xFF333A55);

        public string Id = "", Category = Console, Name = "", Short = "", Source = "", Hint = "";
        /// <summary>Text under the logo on the card ("" when the logo already carries the name).</summary>
        public string Caption = "";
        /// <summary>
        /// A Home device whose natural action wakes this source before Navi puts it on the TV (the Switch 2's ESP32 waker:
        /// `button.switch_2_wake`; chosen on the phone page), "" = none.
        /// </summary>
        public string Wake = "";
        public int Hdmi;
        /// <summary>The card's colour as ARGB (config "#RRGGBB").</summary>
        public int Color = DefaultColor;
        public bool Enabled = true;

        /// <summary>One entry of `sources[]`, or null without an id (Android's rules: short defaults to the name, the caption to short).</summary>
        public static ExternalSource From(Dictionary<string, object> o)
        {
            if (o == null) return null;
            var id = o.Str("id");
            if (id.Length == 0) return null;
            var name = o.Has("name") ? o.Str("name") : id;
            var shortName = o.Has("short") ? o.Str("short") : name;
            var category = o.Str("category", Console);
            return new ExternalSource
            {
                Id = id, Name = name, Short = shortName, Hdmi = (int)o.Long("hdmi", 0), Color = ParseColor(o.Str("color", "#333A55")),
                Enabled = !o.Has("enabled") || OptBool(o["enabled"], true), Source = o.Str("source"), Hint = o.Str("hint"),
                Caption = o.Has("caption") ? o.Str("caption") : shortName, Category = category.Length > 0 ? category : Console,
                Wake = o.Str("wake"),
            };
        }

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["id"] = Id, ["category"] = Category, ["name"] = Name, ["short"] = Short, ["hdmi"] = (double)Hdmi,
            ["color"] = "#" + (Color & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture), ["enabled"] = Enabled,
            ["source"] = Source, ["hint"] = Hint, ["caption"] = Caption, ["wake"] = Wake,
        };

        /// <summary>The category's name in the UI language.</summary>
        public static string CategoryName(string category)
        {
            switch (category)
            {
                case Console: return T("source.category.console");
                case Player: return T("source.category.player");
                case Other: return T("source.category.other");
                case Live: return T("source.category.live");
                default: return category;
            }
        }

        /// <summary>"#RRGGBB" or "#AARRGGBB" (Android's Color.parseColor for the forms the config uses), else the default.</summary>
        static int ParseColor(string s)
        {
            if (s == null || s.Length < 7 || s[0] != '#') return DefaultColor;
            if (!uint.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return DefaultColor;
            if (s.Length == 7) return unchecked((int)(0xFF000000 | v));
            return s.Length == 9 ? unchecked((int)v) : DefaultColor;
        }

        static bool OptBool(object v, bool def) =>
            v is bool b ? b : v is string s && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("false", StringComparison.OrdinalIgnoreCase))
                ? s.Equals("true", StringComparison.OrdinalIgnoreCase) : def;
    }

    /// <summary>An app shortcut (`watch.apps[]`, `music.apps[]`): the app's id (Android: package), an optional activity and label override.</summary>
    public sealed class AppRef
    {
        public string Pkg = "";
        /// <summary>Android's explicit activity (kept in the file, unused on the TV); null = none.</summary>
        public string Activity;
        /// <summary>Label override; null = the app's own.</summary>
        public string Label;

        public AppRef() { }
        public AppRef(string pkg, string activity = null, string label = null) { Pkg = pkg ?? ""; Activity = activity; Label = label; }

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object> { ["pkg"] = Pkg };
            if (Activity != null) d["activity"] = Activity;
            if (Label != null) d["label"] = Label;
            return d;
        }

        /// <summary>One entry, or null without a package.</summary>
        public static AppRef From(Dictionary<string, object> o)
        {
            var pkg = o.Str("pkg");
            if (pkg.Length == 0) return null;
            string Opt(string k) { var v = o.Str(k); return v.Length > 0 ? v : null; }
            return new AppRef(pkg, Opt("activity"), Opt("label"));
        }
    }

    /// <summary>
    /// A scene the owner chose (`home.scenes[]`; Android's data/HomeScene): runs [Entity] through the home
    /// plugin. [Action] is the home plugin's own word for how (JSON "service", opaque here; Home Assistant:
    /// "script.turn_on"), "" = the entity's natural action. Needs an entity or an action.
    /// </summary>
    public sealed class HomeScene
    {
        public string Label = "", Icon = "", Action = "", Entity = "";
        public bool Confirm;

        /// <summary>What names it as a favourite (`home.favorites`): its entity, else its action.</summary>
        public string Id => Entity.Length > 0 ? Entity : Action;

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
            { ["label"] = Label, ["icon"] = Icon, ["service"] = Action, ["entity"] = Entity, ["confirm"] = Confirm };

        /// <summary>One entry, or null without entity and action (label defaults to the entity or action, icon to "auto_awesome").</summary>
        public static HomeScene From(Dictionary<string, object> o)
        {
            if (o == null) return null;
            var action = o.Str("service");
            var entity = o.Str("entity");
            if (action.Length == 0 && entity.Length == 0) return null;
            return new HomeScene
            {
                Label = o.Has("label") ? o.Str("label") : entity.Length > 0 ? entity : action,
                Icon = o.Has("icon") ? o.Str("icon") : "auto_awesome", Action = action, Entity = entity,
                Confirm = o.TryGetValue("confirm", out var c) && Config.AsBool(c, false),
            };
        }
    }
}
