using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Util;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// Where music plays now, for Musik's hero and the full-screen player (owner 2026-11-29; Android's content/ActiveOutput.kt,
    /// 41910cd and 37f2404): the music service's own playback (Navi itself or a Connect device, <see cref="ServiceOutput"/>),
    /// or a speaker of the home (a Sonos or a group of them, through the home, <see cref="HomeOutput"/>).
    /// </summary>
    public abstract class ActiveOutput
    {
        ActiveOutput() { }

        /// <summary>The service's own playback.</summary>
        public sealed class ServiceOutput : ActiveOutput
        {
            public MusicNow Now { get; }
            public ServiceOutput(MusicNow now) { Now = now; }
        }

        /// <summary>
        /// A speaker of the home: [State] what it plays (a group: its member that plays), [Ids] the speakers its volume
        /// stands for (a group's members; a speaker playing with others: all of them).
        /// </summary>
        public sealed class HomeOutput : ActiveOutput
        {
            public Speaker Speaker { get; }
            public EntityState State { get; }
            public IReadOnlyList<string> Ids { get; }
            public HomeOutput(Speaker speaker, EntityState state, IReadOnlyList<string> ids) { Speaker = speaker; State = state; Ids = ids; }
        }
    }

    /// <summary>The one rule for <see cref="ActiveOutput"/> and what the pages do with it: its name, its volume, a volume step.</summary>
    public static class ActiveOutputs
    {
        /// <summary>The device the service plays on when it names none: Navi itself.</summary>
        public const string Navi = "Navi";

        /// <summary>A volume set here is shown for this long, until the answers carry it.</summary>
        public const long HoldMs = 3000L;

        /// <summary>
        /// What the service plays, else a speaker of the home that plays ([sentTo], where Navi sent music, first; one alone
        /// before a group), else what the service holds paused; null: nothing.
        /// </summary>
        public static ActiveOutput Pick(MusicNow now, IReadOnlyList<Speaker> speakers, IReadOnlyDictionary<string, EntityState> states, string sentTo)
        {
            if (now != null && now.Np.Playing) return new ActiveOutput.ServiceOutput(now);
            ActiveOutput.HomeOutput Home(Speaker s)
            {
                if (!SpeakerVolume.Playing(s, states)) return null;
                var st = SpeakerVolume.State(s, states);
                if (st?.Media == null) return null;
                IReadOnlyList<string> ids = s.Group ? s.Members : st.Media.Grouped.Count > 1 ? st.Media.Grouped : new[] { s.Id };
                return new ActiveOutput.HomeOutput(s, st, ids);
            }
            if (sentTo != null && speakers.FirstOrDefault(x => x.Id == sentTo) is Speaker sent && Home(sent) is ActiveOutput.HomeOutput h) return h;
            // One alone before a group (a stable sort: the home's order otherwise).
            foreach (var s in speakers.OrderBy(x => x.Group))
                if (Home(s) is ActiveOutput.HomeOutput o) return o;
            return now != null ? new ActiveOutput.ServiceOutput(now) : null;
        }

        /// <summary>
        /// Its name: the service's device; a speaker by its name, a group of the home's by the group's („Lautsprecher
        /// Wohnung“), Sonos playing together by the home's group of exactly them, else „Wohnzimmer + 2“.
        /// </summary>
        public static string Name(ActiveOutput o, IReadOnlyList<Speaker> speakers)
        {
            if (o is ActiveOutput.ServiceOutput svc) return svc.Now.Np.Device ?? Navi;
            var h = (ActiveOutput.HomeOutput)o;
            if (h.Speaker.Group || h.Ids.Count < 2) return h.Speaker.Name;
            var set = new HashSet<string>(h.Ids);
            var group = speakers.FirstOrDefault(s => s.Group && set.SetEquals(s.Members));
            if (group != null) return group.Name;
            var first = speakers.FirstOrDefault(s => s.Id == h.Ids[0])?.Name ?? h.Speaker.Name;
            return T("music.speaker_and", first, h.Ids.Count - 1);
        }

        /// <summary>The player's room line: the name, and for several speakers „· 3 Lautsprecher“.</summary>
        public static string RoomLine(ActiveOutput o, IReadOnlyList<Speaker> speakers)
        {
            var n = Name(o, speakers);
            return o is ActiveOutput.HomeOutput h && h.Ids.Count > 1 ? T("music.output.speakers", n, h.Ids.Count) : n;
        }

        /// <summary>Its volume: the device's (null when it has none), a group's quietest member's.</summary>
        public static int? Volume(ActiveOutput o, IReadOnlyDictionary<string, EntityState> states) =>
            o is ActiveOutput.ServiceOutput svc ? svc.Now.Np.Volume : SpeakerVolume.Of(((ActiveOutput.HomeOutput)o).Ids, states);

        /// <summary>
        /// One step [up] or down from [current] (<see cref="SpeakerVolume.Step"/>: the multiples of 5): the service's device
        /// through the service, a speaker or group through the home (every member to the new value). Returns the new value,
        /// null when the volume is not known. Main thread.
        /// </summary>
        public static int? Step(ActiveOutput o, int? current, bool up, Action<string> onError)
        {
            if (o is ActiveOutput.ServiceOutput svc)
            {
                if (current == null) return null;
                int to = SpeakerVolume.Step(current.Value, up);
                MusicRepo.SetVolume(svc.Now.Service, to, e => { if (e != null) onError(e); });
                return to;
            }
            return HomeRepo.StepVolume(((ActiveOutput.HomeOutput)o).Ids, up, onError);
        }

        /// <summary>Where a speaker's track is now (its position run on by the clock while it plays), and its length.</summary>
        public static (long positionMs, long durationMs) HomePosition(ActiveOutput.HomeOutput o, long? nowMs = null)
        {
            var md = o.State.Media;
            if (md == null) return (0L, 0L);
            long now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long p = md.Playing && md.At > 0 ? md.PositionMs + (now - md.At) : md.PositionMs;
            return (md.DurationMs > 0 ? Math.Max(0, Math.Min(md.DurationMs, p)) : p, md.DurationMs);
        }

        /// <summary>Uptime now (the pages' hold of a volume they set).</summary>
        public static long Clock() => Idle.Clock();
    }
}
