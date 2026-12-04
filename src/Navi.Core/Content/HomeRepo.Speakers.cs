using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core.Net;
using static Navi.Core.Strings;

namespace Navi.Core.Content
{
    /// <summary>
    /// The home's speakers for Musik's Audioausgabe, the hero while a speaker plays and Gäste (owner 2026-11-29; Android's
    /// HomeRepo, 41910cd, 3bfaaeb, 37f2404): the list cached like the rooms, their states through <see cref="Watch"/>
    /// (<see cref="EntityState.Media"/>, the volume = <see cref="EntityState.Level"/>), the actions optimistic like the
    /// tiles', and the API's blocking variants.
    /// </summary>
    public static partial class HomeRepo
    {
        /// <summary>
        /// The home's speakers a music service plays on (<see cref="IHomeControl.Speakers"/>: Home Assistant's Sonos and their
        /// groups), cached like the rooms. Empty without a ready home; null when it could not be asked.
        /// </summary>
        public static void Speakers(Action<IReadOnlyList<Speaker>> cb)
        {
            var h = Current();
            if (h == null || !h.Status().Ready) { cb(new Speaker[0]); return; }
            cache.Get("speakers:" + h.Id, cb, () => h.Speakers());
        }

        /// <summary>The speaker Navi last sent music to (Musik's hero shows it first while it plays). Main thread.</summary>
        public static string SentTo { get; set; }

        /// <summary>The speakers known from the last answer (Musik's hero looks for one that plays); empty before it. Main thread.</summary>
        public static IReadOnlyList<Speaker> SpeakersNow()
        {
            var h = Current();
            return (h == null ? null : cache.Last<IReadOnlyList<Speaker>>("speakers:" + h.Id)) ?? new Speaker[0];
        }

        /// <summary>Main thread: the states the pages know (pushed), for <see cref="SpeakerVolume"/>'s rules.</summary>
        public static IReadOnlyDictionary<string, EntityState> StatesNow() => states;

        /// <summary>
        /// Plays the share link [link] on [speaker] (<see cref="IHomeControl.PlayLink"/>; a group joins its members first).
        /// [done] on the main thread with null or the error's message.
        /// </summary>
        public static void PlayOn(string speaker, string link, Action<string> done)
        {
            var h = Current();
            if (h == null) { done(T("home.no_plugin")); return; }
            Local(speaker, false, s => s.With(active: true, media: Playing(s.Media, true)));
            Bg.Io.StartNew(async () =>
            {
                string err = null;
                try { await h.PlayLink(speaker, link).ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": play on " + speaker + ": " + e.Message); err = Errors.Text(e); }
                Bg.Post(() =>
                {
                    if (err != null) Failed(speaker);
                    else SentTo = speaker;
                    done(err);
                });
            });
        }

        /// <summary>⏯, ⏮, ⏭ of a speaker: the pages show play/pause at once.</summary>
        public static void SpeakerControl(string speaker, MusicControl action, Action<string> onError)
        {
            bool? flip;
            switch (action)
            {
                case MusicControl.Toggle: flip = null; break;
                case MusicControl.Play: flip = true; break;
                case MusicControl.Pause: flip = false; break;
                default: Run(speaker, onError, h => h.SpeakerControl(speaker, action)); return;
            }
            Local(speaker, false, s => s.Media == null ? s : s.With(media: Playing(s.Media, flip ?? !s.Media.Playing)));
            Run(speaker, onError, h => h.SpeakerControl(speaker, action));
        }

        /// <summary>
        /// The volume of [ids] together (<see cref="SpeakerVolume"/>: a group's members, a speaker alone) one step [up] or down
        /// from what they show (the quietest one's): every one of them to the new value. Returns it, or null when none is
        /// known. Main thread.
        /// </summary>
        public static int? StepVolume(IReadOnlyList<string> ids, bool up, Action<string> onError)
        {
            var cur = SpeakerVolume.Of(ids, states);
            if (cur == null) return null;
            int to = SpeakerVolume.Step(cur.Value, up);
            foreach (var id in ids) if (State(id)?.Level != to) SetLevel(id, to, onError);
            return to;
        }

        /// <summary>[members] play with [leader] (<see cref="IHomeControl.Group"/>); the speakers' groups change by push.</summary>
        public static void Group(string leader, IReadOnlyList<string> members, Action<string> onError) =>
            Run(leader, onError, h => h.Group(leader, members));

        public static void Ungroup(string speaker, Action<string> onError) => Run(speaker, onError, h => h.Ungroup(speaker));

        /// <summary>[m] (or a new one) playing or not: the rest as it was (Android's copy(playing = …)).</summary>
        static SpeakerMedia Playing(SpeakerMedia m, bool playing) => m == null ? new SpeakerMedia(playing)
            : new SpeakerMedia(playing, m.Title, m.Artist, m.Album, m.Image, m.PositionMs, m.DurationMs, m.At, m.Grouped);

        // ---- the API ("blocking": awaited on its own threads, never the main thread) --------------------------------------

        /// <summary>The home in use for a speaker action, null without a ready one. Cheap.</summary>
        public static IHomeControl SpeakerHome() => Control() is IHomeControl h && h.Status().Ready ? h : null;

        /// <summary>The speakers, asked again. Throws when the home cannot be asked; empty without a ready home.</summary>
        public static async Task<IReadOnlyList<Speaker>> SpeakersBlocking() =>
            SpeakerHome() is IHomeControl h ? await h.Speakers().ConfigureAwait(false) : new Speaker[0];

        /// <summary><see cref="PlayOn"/> on the caller's thread; throws what the home threw.</summary>
        public static async Task PlayOnBlocking(string speaker, string link)
        {
            var h = SpeakerHome() ?? throw new InvalidOperationException("no home");
            await h.PlayLink(speaker, link).ConfigureAwait(false);
            Bg.Post(() => SentTo = speaker);
        }
    }
}
