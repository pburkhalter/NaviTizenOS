using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Tizen.Applications;

namespace Navi
{
    /// <summary>
    /// The developer server's look at another app (<c>GET /appinfo</c>) and its launch with data (<c>POST /appcontrol</c>):
    /// how a TV app takes a deep link (Smart Hub's preview tiles reach an app as operation <see cref="EdenResume"/> with
    /// the extra <c>PAYLOAD</c>; docs: Samsung's „Implementing Public Preview“). Developer only, never part of a page.
    /// </summary>
    static class AppProbe
    {
        public const string EdenResume = "http://samsung.com/appcontrol/operation/eden_resume";

        /// <summary>The operations <see cref="Describe"/> always matches: Smart Hub's deep link, view, default.</summary>
        static readonly string[] Operations = { EdenResume, AppControlOperations.View, AppControlOperations.Default };

        /// <summary>At most this many matched ids per operation in a reply.</summary>
        const int MaxIds = 200;

        /// <summary>
        /// [id]'s application info (label, type, executable, package, every metadata key and value), its package (version,
        /// type, root, privileges) and, per operation (<see cref="Operations"/> plus [ops]), whether
        /// <c>AppControl.GetMatchedApplicationIds</c> lists it, with the ids it lists. Read-only; any thread.
        /// </summary>
        public static Dictionary<string, object> Describe(string id, IEnumerable<string> ops)
        {
            var d = new Dictionary<string, object> { ["id"] = id };
            try
            {
                using (var a = ApplicationManager.GetInstalledApplication(id))
                {
                    d["installed"] = a != null && !string.IsNullOrEmpty(a.ApplicationId);
                    if (a != null && !string.IsNullOrEmpty(a.ApplicationId))
                    {
                        d["label"] = a.Label;
                        d["type"] = a.ApplicationType;
                        d["exec"] = a.ExecutablePath;
                        d["package"] = a.PackageId;
                        d["icon"] = a.IconPath;
                        d["noDisplay"] = a.IsNoDisplay;
                        d["onBoot"] = a.IsOnBoot;
                        d["preload"] = a.IsPreload;
                        d["sharedResource"] = a.SharedResourcePath;
                        d["running"] = ApplicationManager.IsRunning(id);
                        var meta = new Dictionary<string, object>();
                        foreach (var kv in a.Metadata ?? new Dictionary<string, string>()) meta[kv.Key] = kv.Value;
                        d["metadata"] = meta;
                        d["packageInfo"] = PackageInfo(a.PackageId);
                    }
                }
            }
            catch (Exception e) { d["installed"] = false; d["error"] = Why(e); }
            var matched = new Dictionary<string, object>();
            foreach (var op in Operations.Concat(ops ?? Enumerable.Empty<string>()).Where(o => o.Length > 0).Distinct())
                matched[op] = Matched(op, id);
            d["matched"] = matched;
            return d;
        }

        static object PackageInfo(string packageId)
        {
            if (string.IsNullOrEmpty(packageId)) return null;
            try
            {
                var p = PackageManager.GetPackage(packageId);
                return new Dictionary<string, object>
                {
                    ["id"] = p.Id,
                    ["label"] = p.Label,
                    ["version"] = p.Version,
                    ["type"] = p.PackageType.ToString(),
                    ["root"] = p.RootPath,
                    ["system"] = p.IsSystemPackage,
                    ["preloaded"] = p.IsPreloaded,
                    ["removable"] = p.IsRemovable,
                    ["privileges"] = (p.Privileges ?? Enumerable.Empty<string>()).ToList(),
                };
            }
            catch (Exception e) { return new Dictionary<string, object> { ["error"] = Why(e) }; }
        }

        /// <summary>The apps the platform finds for [op] (no uri, no mime) and whether [id] is one of them.</summary>
        static object Matched(string op, string id)
        {
            try
            {
                var ids = AppControl.GetMatchedApplicationIds(new AppControl { Operation = op })?.ToList() ?? new List<string>();
                return new Dictionary<string, object>
                {
                    ["includes"] = ids.Contains(id),
                    ["count"] = ids.Count,
                    ["ids"] = ids.Take(MaxIds).ToList(),
                };
            }
            catch (Exception e) { return new Dictionary<string, object> { ["error"] = Why(e) }; }
        }

        /// <summary>
        /// Sends one launch request: <c>{appId, operation (default: Tizen's default), uri?, mime?, extra: {key: value | [values]}}</c>;
        /// an extra that is a number, a boolean or an object goes as its JSON text (so a <c>PAYLOAD</c> can be written as an
        /// object). The error text, or null. UI thread (like <see cref="Apps.Launch"/>).
        /// </summary>
        public static string Launch(Dictionary<string, object> o)
        {
            var id = o.Str("appId");
            if (id.Length == 0) return "appId expected";
            var c = new AppControl { ApplicationId = id, Operation = o.Str("operation", AppControlOperations.Default) };
            if (c.Operation.Length == 0) c.Operation = AppControlOperations.Default;
            if (o.StrOrNull("uri") is string uri) c.Uri = uri;
            if (o.StrOrNull("mime") is string mime) c.Mime = mime;
            var extra = o.Obj("extra") ?? new Dictionary<string, object>();
            foreach (var kv in extra)
            {
                if (kv.Value is List<object> list) c.ExtraData.Add(kv.Key, list.Strings());
                else if (kv.Value != null) c.ExtraData.Add(kv.Key, kv.Value as string ?? Json.Write(kv.Value));
            }
            try
            {
                AppControl.SendLaunchRequest(c);
                Diag.Note("appcontrol " + id + " " + c.Operation + (extra.Count > 0 ? " (" + string.Join(",", extra.Keys) + ")" : "") + " sent");
                return null;
            }
            catch (Exception e)
            {
                Diag.Note("appcontrol " + id + ": " + Why(e));
                return Why(e);
            }
        }

        static string Why(Exception e) => e.GetType().Name + ": " + e.Message;
    }
}
