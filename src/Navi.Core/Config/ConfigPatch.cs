using System;
using System.Collections.Generic;

namespace Navi.Core
{
    /// <summary>
    /// Config patches (`PATCH /api/v1/config`, the developer server): what they may contain and how they merge (Android's
    /// data/ConfigPatch.kt). Which keys an API client may not change at all is the API's rule (ApiStore.ProtectedKey).
    /// </summary>
    public static class ConfigPatch
    {
        /// <summary>
        /// Why [patch] must not be applied, or null when it may. Checked before anything changes: `version` belongs to
        /// Navi (an older number would migrate the config again at the next start), `start` would otherwise drop what
        /// Start cannot show without a word (Android's startProblem, its texts), and a scene of `home.scenes` must be one
        /// the home plugin runs ([sceneProblem]: <see cref="IHomeControl.SceneProblem"/>; security review 2026-11-28).
        /// Android also checks `keys.map`, the box's Menu key rules: a Samsung TV has no Menu key of Navi's, its `keys`
        /// are only stored.
        /// </summary>
        public static string Problem(Dictionary<string, object> patch, Func<string, string, string> sceneProblem = null)
        {
            if (patch == null) return null;
            if (patch.ContainsKey("version")) return "version is set by Navi";
            if (patch.TryGetValue("start", out var start))
            {
                var p = StartProblem(start);
                if (p != null) return "start: " + p;
            }
            return sceneProblem != null ? SceneProblem(patch, sceneProblem) : null;
        }

        /// <summary>
        /// Why a scene of [patch] (<c>home.scenes[i]</c>) must not be stored, or null (Android's ConfigPatch.sceneProblem, its
        /// texts): [check] is the home plugin's own rule (<see cref="IHomeControl.SceneProblem"/>: what may run as a scene; a
        /// paired client could otherwise store any service as a "scene" and run it). A scene that is no object, or without an
        /// entity, is refused too.
        /// </summary>
        public static string SceneProblem(Dictionary<string, object> patch, Func<string, string, string> check)
        {
            if (patch == null || !(patch.TryGetValue("home", out var home) && home is Dictionary<string, object> h)) return null;
            if (!h.TryGetValue("scenes", out var raw) || raw == null) return null;
            if (!(raw is List<object> scenes)) return "home.scenes: must be a list of scenes";
            for (int i = 0; i < scenes.Count; i++)
            {
                if (!(scenes[i] is Dictionary<string, object> o)) return "home.scenes[" + i + "]: must be an object with label and entity";
                var entity = o.Str("entity");
                if (entity.Length == 0) return "home.scenes[" + i + "]: entity missing";
                var p = check(o.Str("service"), entity);
                if (p != null) return "home.scenes[" + i + "]: " + p;
            }
            return null;
        }

        /// <summary>
        /// Start's entries (config `start`): top-level pages and Filme/Serien (<see cref="Navigation.Nav.StartKeys"/>,
        /// Android f542272); other sections and unknown keys are not.
        /// </summary>
        static string StartProblem(object v)
        {
            if (v == null) return null;
            var keys = Navigation.Nav.StartKeys;
            var pages = string.Join(", ", keys);
            if (!(v is List<object> list)) return "must be a list of pages (" + pages + ")";
            foreach (var x in list)
            {
                if (!(x is string k)) return "must be a list of pages (" + pages + ")";
                if (!keys.Contains(k)) return "'" + k + "' is not a page Start can show (sections but movies and series open from Ansehen); possible: " + pages;
            }
            return null;
        }

        /// <summary>
        /// Deep-merges [src] into [dst]: objects merge, null removes, everything else replaces; objects new to [dst] go
        /// through [wrap] (default: a copy, so the document never shares an object with the patch).
        /// </summary>
        public static void Merge(Dictionary<string, object> dst, Dictionary<string, object> src, Func<Dictionary<string, object>, Dictionary<string, object>> wrap = null)
        {
            foreach (var kv in src)
            {
                var v = kv.Value;
                dst.TryGetValue(kv.Key, out var cur);
                if (v is Dictionary<string, object> s && cur is Dictionary<string, object> d) Merge(d, s, wrap);
                else if (v == null) dst.Remove(kv.Key);
                else dst[kv.Key] = v is Dictionary<string, object> o ? (wrap ?? Copy)(o) : Normalize(v);
            }
        }

        static Dictionary<string, object> Copy(Dictionary<string, object> o) => (Dictionary<string, object>)Json.Parse(Json.Write(o));

        static object Normalize(object v)
        {
            switch (v)
            {
                case int i: return (double)i;
                case long l: return (double)l;
                case float f: return (double)f;
                case List<object> list: return Json.Parse(Json.Write(list));
                default: return v;
            }
        }
    }
}
