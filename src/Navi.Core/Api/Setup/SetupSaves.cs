using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Content;
using static Navi.Core.Strings;

namespace Navi.Core.Api.Setup
{
    /// <summary>The phone page's Zuhause and wake saves (Android's SetupSaves; the config is safe from any thread here).</summary>
    internal static class SetupSaves
    {
        /// <summary>
        /// Up to 5 scenes; the order of what was there stays, new ones come last (like Android). New scenes get the natural
        /// action (the home plugin's Activate), so nothing here knows a home's service names; scenes already chosen keep what
        /// they had. Start's weather as chosen (a form without the field keeps it). The favourites in the order the page sent
        /// them (a form without the section keeps them). Tizen: only what the home offers (or what is chosen already) is
        /// taken, and a home that does not answer saves nothing. Null = saved, else why not.
        /// </summary>
        public static async Task<string> Home(List<(string key, string value)> form)
        {
            var h = PluginRegistry.Home();
            if (h == null) return T("home.no_plugin");
            var asked = await SetupExtras.AskHome().ConfigureAwait(false);
            if (asked == null) return T("web.home.no_answer", h.Name);
            var (all, offered) = asked.Value;
            var known = new Dictionary<string, EntityInfo>();
            foreach (var e in offered.Concat(all)) known[e.Id] = e;
            var cfg = PluginRegistry.Config;
            var oldScenes = cfg.HomeScenes();
            var wantScenes = form.Where(f => f.key == "scene" && known.ContainsKey(f.value)).Select(f => f.value).Distinct().Take(5).ToList();
            // Keep the order of what was there, new ones at the end.
            var scenes = oldScenes.Where(s => wantScenes.Contains(s.Entity)).ToList();
            scenes.AddRange(wantScenes.Where(e => oldScenes.All(s => s.Entity != e))
                .Select(e => new HomeScene { Label = Short(known[e].Name), Icon = "auto_awesome", Action = "", Entity = e }));
            List<string> favs = null;
            if (form.Any(f => f.key == "favs"))
            {
                var current = new HashSet<string>(cfg.HomeFavorites);
                favs = HomeFavorites.Normalize(form.Where(f => f.key == "fav" && (known.ContainsKey(f.value) || current.Contains(f.value))).Select(f => f.value)).ToList();
            }
            // Start's weather: "" (the home's first) or one the home offers, or the one chosen already.
            var w = form.LastOrDefault(f => f.key == "weather");
            string weather = w.key == null ? null : (w.value ?? "").Trim();
            if (weather != null && weather.Length > 0 && !known.ContainsKey(weather) && weather != cfg.HomeWeather) weather = null;
            cfg.SetHomeScenes(scenes);
            if (weather != null && weather != cfg.HomeWeather) cfg.HomeWeather = weather;
            if (favs != null && !favs.SequenceEqual(cfg.HomeFavorites)) cfg.HomeFavorites = favs;
            return null;
        }

        static string Short(string name) => (name ?? "").Length > 22 ? name.Substring(0, 22) : name ?? "";

        /// <summary>The wake devices the page sent (<c>wake.&lt;source id&gt;</c>); sources it does not name keep theirs.</summary>
        public static void Wake(Dictionary<string, string> form)
        {
            var cfg = PluginRegistry.Config;
            var wakes = form.Where(kv => kv.Key.StartsWith("wake.", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key.Substring("wake.".Length), kv => kv.Value.Trim());
            var list = cfg.Sources();
            bool changed = false;
            foreach (var s in list)
            {
                if (!wakes.TryGetValue(s.Id, out var w) || w == s.Wake) continue;
                s.Wake = w;
                changed = true;
            }
            if (changed) cfg.SetSources(list);
        }
    }
}
