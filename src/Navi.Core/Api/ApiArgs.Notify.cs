using System.Collections.Generic;

namespace Navi.Core.Api
{
    /// <summary><c>GET/DELETE /notifications</c>, MCP <c>navi_notifications</c>: [Profile] null = the active one; [Clear] the titles go.</summary>
    public sealed class NotifyArgs
    {
        public string Profile { get; }
        public bool Clear { get; }
        public NotifyArgs(string profile, bool clear) { Profile = profile; Clear = clear; }
    }

    public static partial class ApiArgs
    {
        // ---- notifications (the bell, owner 2026-12-04; Android's ApiArgs.notifications, 1f2ae65) ----------------------

        /// <summary>[raw]: the query (<c>?profile=</c>) or the MCP arguments ([mcp]: also <c>action</c> list or clear).</summary>
        public static NotifyArgs Notifications(Dictionary<string, object> raw, bool mcp = false)
        {
            if (mcp) Known(raw, "profile", "action"); else Known(raw, "profile");
            var profile = Text(raw, "profile");
            if (profile != null && !ProfileIdPattern.IsMatch(profile)) Bad("profile: a profile's id from GET /api/v1/profiles");
            var action = Text(raw, "action") ?? "list";
            if (action != "list" && action != "clear") Bad("action: list or clear");
            return new NotifyArgs(profile, action == "clear");
        }
    }
}
