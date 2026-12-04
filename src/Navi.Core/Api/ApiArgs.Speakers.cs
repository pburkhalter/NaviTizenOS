using System.Collections.Generic;
using System.Linq;

namespace Navi.Core.Api
{
    /// <summary><c>POST /music/speakers</c>: a speaker of the home, the action and its value (Android's SpeakerArgs, 3bfaaeb).</summary>
    public sealed class SpeakerArgs
    {
        public string Speaker { get; }
        public string Action { get; }
        public int? Volume { get; }
        public IReadOnlyList<string> Members { get; }
        public string Uri { get; }

        public SpeakerArgs(string speaker, string action, int? volume, IReadOnlyList<string> members, string uri)
        { Speaker = speaker; Action = action; Volume = volume; Members = members; Uri = uri; }
    }

    public static partial class ApiArgs
    {
        /// <summary>What <c>POST /music/speakers</c> may do with a speaker.</summary>
        public static readonly IReadOnlyList<string> SpeakerActions = new[] { "send", "play", "pause", "toggle", "next", "previous", "volume", "group", "ungroup" };

        const int MaxUri = 256;

        /// <summary>
        /// <c>POST /music/speakers</c>, MCP <c>navi_speaker</c> (owner 2026-11-29): a speaker of the home (<see cref="SpeakerArgs.Speaker"/>,
        /// an id from <c>GET /music/speakers</c>) and what to do: <c>send</c> (what plays now, or <see cref="SpeakerArgs.Uri"/>,
        /// plays there), the transport, <c>volume</c> (0–100), <c>group</c> (<see cref="SpeakerArgs.Members"/> play with it),
        /// <c>ungroup</c>.
        /// </summary>
        public static SpeakerArgs Speaker(Dictionary<string, object> o)
        {
            Known(o, "speaker", "action", "volume", "members", "uri");
            var id = Text(o, "speaker") ?? Bad<string>("speaker missing");
            if (!ItemIdPattern.IsMatch(id)) Bad("speaker: letters, digits and : _ . - only (at most 128)");
            var action = Text(o, "action")?.ToLowerInvariant() ?? Bad<string>("action missing");
            if (!SpeakerActions.Contains(action)) Bad("action: one of " + string.Join(", ", SpeakerActions));
            var volume = Int(o, "volume");
            if (action == "volume" && (volume == null || volume < 0 || volume > 100)) Bad("volume: 0 to 100");
            var members = new List<string>();
            if (o.TryGetValue("members", out var m) && m != null)
            {
                if (!(m is List<object> list)) { Bad("members: a list of speaker ids"); return null; }
                foreach (var x in list)
                    members.Add(x is string s && ItemIdPattern.IsMatch(s) ? s : Bad<string>("members: speaker ids"));
            }
            if (action == "group" && members.Count == 0) Bad("members missing");
            string uri = null;
            if (o.TryGetValue("uri", out var u) && u != null)
            {
                // Its own length limit (a uri may be longer than a text argument).
                var raw = (u as string ?? Bad<string>("uri: a text")).Trim();
                if (raw.Length > 0)
                {
                    if (action != "send") Bad("uri only with send");
                    if (raw.Length > MaxUri) Bad("uri: at most " + MaxUri + " characters");
                    uri = raw;
                }
            }
            return new SpeakerArgs(id, action, volume, members, uri);
        }
    }
}
