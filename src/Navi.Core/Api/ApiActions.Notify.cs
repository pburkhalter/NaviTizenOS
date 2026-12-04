using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Content;

namespace Navi.Core.Api
{
    public sealed partial class ApiActions
    {
        // ---- the bell (owner 2026-12-04; Android's Actions.notifications, 1f2ae65) ---------------------------------------

        /// <summary>
        /// <c>GET /notifications</c> (MCP <c>navi_notifications</c>): the bell of [a]'s profile (the active one by default), as
        /// the UI last polled it while Navi was in front (the API never polls by itself: it reads the shared file);
        /// <c>DELETE</c> / action clear removes its titles first (<c>cleared</c>: how many) and tells the UI. Problems stay
        /// until their service is back.
        /// </summary>
        public async Task<object> Notifications(NotifyArgs a)
        {
            var path = Content.Notifications.PathIn(host.DataDir);
            var profile = a.Profile ?? Content.Notifications.ProfileId();
            int cleared = -1;
            if (a.Clear)
            {
                cleared = await Task.Run(() => Content.Notifications.ClearIn(path, profile)).ConfigureAwait(false);
                if (cleared > 0)
                    try { host.Notify("notifications", new Dictionary<string, string>()); }
                    catch (Exception e) { host.Log("notifications: UI not told: " + e.Message); }
            }
            // Other people's names: the household's profiles (read once when this process has not yet).
            var known = Content.Profiles.Known;
            if (known.Count == 0 && MediaRepo.Ready())
                try { known = await Content.Profiles.Read().ConfigureAwait(false); }
                catch (Exception e) { host.Log("notifications: profiles " + PluginRegistry.Scrub(e.GetBaseException().Message)); }
            string Names(string account)
            {
                if (string.IsNullOrEmpty(account)) return null;
                var norm = account.Replace("-", "").ToLowerInvariant();
                return known.FirstOrDefault(p => p.Id.Replace("-", "").ToLowerInvariant() == norm)?.Name;
            }
            var file = await Task.Run(() => Content.Notifications.Read(path)).ConfigureAwait(false);
            var o = NotifyJson.Of(Content.Notifications.SnapshotOf(file, profile), Names);
            if (cleared >= 0) { o["ok"] = true; o["cleared"] = cleared; }
            return o;
        }
    }
}
