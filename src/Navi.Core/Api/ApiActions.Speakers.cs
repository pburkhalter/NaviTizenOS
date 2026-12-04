using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Content;

namespace Navi.Core.Api
{
    /// <summary>The home's speakers in the API and MCP (owner 2026-11-29; Android's Actions, 3bfaaeb and 37f2404).</summary>
    public sealed partial class ApiActions
    {
        /// <summary>
        /// The home's speakers: id, name, a group with its members, and their state as the pages know it (pushed) or as the
        /// home tells now: available, playing, the track, the volume and who plays together. A group plays when any member
        /// plays (that member's track); its volume is the quietest member's.
        /// </summary>
        public async Task<object> MusicSpeakers()
        {
            var list = await HomeRepo.SpeakersBlocking().ConfigureAwait(false);
            var states = await HomeRepo.StatesBlocking(list.Select(s => s.Id).ToList()).ConfigureAwait(false);
            return O(("speakers", list.Select(s =>
            {
                var st = SpeakerVolume.State(s, states);
                var md = st?.Media;
                var o = O(("id", s.Id), ("name", s.Name), ("group", s.Group));
                if (s.Group) o["members"] = s.Members.Cast<object>().ToList();
                o["available"] = st?.Available ?? false;
                o["playing"] = SpeakerVolume.Playing(s, states);
                o["title"] = md?.Title;
                o["artist"] = md?.Artist;
                o["album"] = md?.Album;
                o["volume"] = SpeakerVolume.Of(SpeakerVolume.Members(s, states), states);
                o["grouped"] = (s.Group ? new string[0] : md?.Grouped ?? new string[0]).Cast<object>().ToList();
                return (object)o;
            }).ToList()));
        }

        /// <summary>
        /// A speaker action (<see cref="ApiArgs.Speaker"/>). <c>send</c> plays [a]'s uri (a music service's uri) or what plays
        /// now — its album or playlist, else the track; with nothing playing what played last — there through the home, and
        /// pauses the service's own playback. A group's volume sets every member (it stays aligned).
        /// </summary>
        public async Task<string> MusicSpeaker(SpeakerArgs a)
        {
            var home = HomeRepo.SpeakerHome() ?? throw new ActionError("No home with speakers ready.");
            var speakers = await home.Speakers().ConfigureAwait(false);
            var sp = speakers.FirstOrDefault(s => s.Id == a.Speaker) ?? throw new ApiError(404, "unknown speaker '" + a.Speaker + "' (see GET /api/v1/music/speakers)");
            switch (a.Action)
            {
                case "send":
                {
                    var m = MusicRepo.Service() ?? throw new ActionError("No music service active.");
                    NowPlaying now = null;
                    if (a.Uri == null)
                    {
                        try { now = await m.NowPlaying().ConfigureAwait(false); }
                        catch (Exception e) { host.Log("speaker send: " + PluginRegistry.Scrub(e.GetBaseException().Message)); }
                    }
                    var uri = a.Uri ?? now?.ContextUri ?? now?.TrackUri ?? (await m.LastPlayed().ConfigureAwait(false))?.Context.Uri
                        ?? throw new ActionError("Nothing plays that could continue there.");
                    var link = m.ShareLink(uri) ?? (now?.TrackUri != null ? m.ShareLink(now.TrackUri) : null)
                        ?? throw new ActionError("The music service has no link a speaker can play for '" + uri + "'.");
                    await HomeRepo.PlayOnBlocking(sp.Id, link).ConfigureAwait(false);
                    if (now?.Playing == true) await m.Control(Core.MusicControl.Pause).ConfigureAwait(false);
                    return "Playing on " + sp.Name;
                }
                case "volume":
                    foreach (var id in SpeakerVolume.Members(sp, new Dictionary<string, EntityState>()))
                        await home.SetLevel(id, a.Volume.Value).ConfigureAwait(false);
                    break;
                case "group":
                {
                    var unknown = a.Members.Where(id => !speakers.Any(s => s.Id == id && !s.Group)).ToList();
                    if (unknown.Count > 0) throw new ApiError(404, "unknown speakers: " + string.Join(", ", unknown));
                    await home.Group(sp.Id, a.Members).ConfigureAwait(false);
                    break;
                }
                case "ungroup":
                    await home.Ungroup(sp.Id).ConfigureAwait(false);
                    break;
                default:
                    await home.SpeakerControl(sp.Id, MusicControls.Of(a.Action) ?? throw new ApiError(400, "action")).ConfigureAwait(false);
                    break;
            }
            return "ok";
        }
    }
}
