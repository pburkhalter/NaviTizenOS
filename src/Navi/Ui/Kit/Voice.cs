using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Navi.Core;
using Navi.Core.Content;

namespace Navi.Kit
{
    /// <summary>
    /// Speaking a search (owner 2026-11-29, H1; Android's Voice.kt): the TV's own speech recognition (Tizen.Uix.Stt) while
    /// the TV reports one and a microphone; else the phone page's field, where the phone's keyboard dictates
    /// (<see cref="PhoneDictation"/>). <see cref="Listen"/> starts, <see cref="Finish"/> (OK) ends and takes what was
    /// understood, <see cref="Cancel"/> (Back) drops it. Tizen: whether a Samsung TV of 2019 lets an app recognise speech
    /// is not known (its voice belongs to Bixby), and the package does not ask for the microphone yet
    /// (<c>http://tizen.org/privilege/recorder</c>: whether a TV installs a package with it under our certificate is a
    /// device check, docs/device-checks.md); anything that fails before the TV listens goes to the phone page, so the key
    /// always leads somewhere. The first check notes the TV's two features in the log. The recognizer lives behind
    /// <see cref="ISpeech"/>: a TV without Tizen.Uix.Stt fails when <see cref="Make"/> is compiled, and that failure is
    /// caught. Main thread.
    /// </summary>
    sealed class VoiceInput
    {
        public interface IListener
        {
            /// <summary>Listening (true) or not any more.</summary>
            void Listening(bool on);
            /// <summary>What is understood so far.</summary>
            void Partial(string text);
            /// <summary>The loudness, 0..1 (the field's bars).</summary>
            void Level(float v);
            /// <summary>The end: the words, or null (nothing understood, an error, or [cancelled] by Back).</summary>
            void Done(string text, bool cancelled);
        }

        /// <summary>The recognizer as VoiceInput uses it (no Tizen.Uix.Stt type in its signatures).</summary>
        internal interface ISpeech
        {
            /// <summary>Prepares and starts; [recording] once the TV listens, [partial] and [final] words, [failed] why not.</summary>
            void Start(string language, Action recording, Action<string> partial, Action<string> final, Action<string> failed);
            void Stop();
            void Cancel();
            /// <summary>The recording's loudness (dB as the engine reports it).</summary>
            float Volume { get; }
        }

        /// <summary>How long the recognizer may take to start listening before the phone page takes over.</summary>
        const int StartMs = 4000;
        const int LevelMs = 100;

        /// <summary>Whether the TV can listen: −1 not known yet, 0 no, 1 yes (asked once per process on a worker).</summary>
        static volatile int available = -1;
        readonly IListener listener;
        ISpeech speech;
        IDisposable startTimer, levelTimer;
        /// <summary>Asked to listen, the recognizer not recording yet.</summary>
        bool starting;
        int run;

        public VoiceInput(IListener listener)
        {
            this.listener = listener;
            if (available < 0) Bg.Io.StartNew(() => available = Supported() ? 1 : 0);
        }

        /// <summary>Listening now (the field shows it; OK ends, Back cancels).</summary>
        public bool Active { get; private set; }

        /// <summary>The TV's speech recognition and a microphone (Tizen's features; the Mac preview has neither).</summary>
        static bool Supported()
        {
            try
            {
                bool stt = Tizen.System.Information.TryGetValue("http://tizen.org/feature/speech.recognition", out bool a) && a;
                bool mic = Tizen.System.Information.TryGetValue("http://tizen.org/feature/microphone", out bool b) && b;
                Diag.Note("voice: speech.recognition " + stt + ", microphone " + mic);
                return stt && mic;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Starts listening; [elsewhere] when the TV cannot (the phone page's field then).</summary>
        public void Listen(Action elsewhere)
        {
            if (Active || starting) return;
            if (available != 1) { elsewhere(); return; }
            try { speech = speech ?? Make(); }
            catch (Exception e)
            {
                Diag.Note("voice: " + e.GetType().Name + " " + e.Message);
                available = 0;
                elsewhere();
                return;
            }
            starting = true;
            int r = ++run;
            void Fallback(string why)
            {
                if (r != run || !starting) return;
                starting = false;
                startTimer?.Dispose();
                Diag.Note("voice: " + why + "; the phone page instead");
                try { speech.Cancel(); } catch (Exception) { }
                elsewhere();
            }
            startTimer = MainTimer.After(StartMs, () => Fallback("not listening after " + StartMs + " ms"));
            try
            {
                speech.Start(Language(), () =>
                {
                    if (r != run || !starting) return;
                    starting = false;
                    startTimer?.Dispose();
                    Active = true;
                    listener.Listening(true);
                    Poll(r);
                }, text => { if (r == run && Active) listener.Partial(text); }, text => End(r, text, false), why =>
                {
                    if (starting) Fallback(why);
                    else { Diag.Note("voice: " + why); End(r, null, false); }
                });
            }
            catch (Exception e) { Fallback(e.GetType().Name + " " + e.Message); }
        }

        /// <summary>OK: what was said so far is the search.</summary>
        public void Finish()
        {
            if (!Active) return;
            try { speech.Stop(); } catch (Exception e) { Diag.Note("voice: stop " + e.Message); End(run, null, false); }
        }

        /// <summary>Back, or the page goes: nothing is searched.</summary>
        public void Cancel()
        {
            if (starting) { starting = false; run++; startTimer?.Dispose(); try { speech.Cancel(); } catch (Exception) { } return; }
            if (!Active) return;
            try { speech.Cancel(); } catch (Exception) { }
            End(run, null, true);
        }

        void End(int r, string text, bool cancelled)
        {
            if (r != run || !Active) return;
            Active = false;
            levelTimer?.Dispose();
            listener.Listening(false);
            text = text?.Trim();
            listener.Done(cancelled || string.IsNullOrEmpty(text) ? null : text, cancelled);
        }

        /// <summary>The bars follow the recording's loudness (-50..0 dB → 0..1) while it listens.</summary>
        void Poll(int r)
        {
            levelTimer = MainTimer.After(LevelMs, () =>
            {
                if (r != run || !Active) return;
                float db = 0f;
                try { db = speech.Volume; } catch (Exception) { }
                listener.Level(Math.Max(0f, Math.Min(1f, (db + 50f) / 50f)));
                Poll(r);
            });
        }

        /// <summary>The engine's name for the UI language ("de_DE", "en_US").</summary>
        static string Language() => Navi.Core.I18n.Language == "de" ? "de_DE" : "en_US";

        /// <summary>The TV's recognizer; throws on a TV without Tizen.Uix.Stt (compiled only when called).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static ISpeech Make() => new TvSpeech();

        /// <summary>Tizen.Uix.Stt's client: prepared on each start, unprepared after (the engine holds the microphone).</summary>
        sealed class TvSpeech : ISpeech
        {
            readonly Tizen.Uix.Stt.SttClient client = new Tizen.Uix.Stt.SttClient();
            string language;
            Action recording;
            Action<string> partial, final, failed;
            bool wanted, began;

            public TvSpeech()
            {
                // The engine's callbacks come from its own loop: the UI thread hears them.
                client.StateChanged += (s, e) => { var now = e.Current; Ui.Post(() => Ui.Safe("voice", () => State(now))); };
                client.RecognitionResult += (s, e) =>
                {
                    var kind = e.Result;
                    var text = string.Join(" ", e.Data ?? Enumerable.Empty<string>()).Trim();
                    Ui.Post(() => Ui.Safe("voice", () => Result(kind, text)));
                };
                client.ErrorOccurred += (s, e) =>
                {
                    string why;
                    try { why = e.ErrorValue + " " + e.ErrorMessage; } catch (Exception) { why = "error"; }
                    Ui.Post(() => Ui.Safe("voice", () => Fail(why)));
                };
            }

            public float Volume => client.RecordingVolume;

            public void Start(string lang, Action recording, Action<string> partial, Action<string> final, Action<string> failed)
            {
                language = lang;
                this.recording = recording; this.partial = partial; this.final = final; this.failed = failed;
                wanted = true;
                began = false;
                if (client.CurrentState == Tizen.Uix.Stt.State.Ready) Begin();
                else if (client.CurrentState == Tizen.Uix.Stt.State.Created) client.Prepare();
            }

            void State(Tizen.Uix.Stt.State now)
            {
                if (now == Tizen.Uix.Stt.State.Ready && wanted && !began) Begin();
                else if (now == Tizen.Uix.Stt.State.Recording && wanted) recording?.Invoke();
            }

            void Begin()
            {
                began = true;
                var langs = client.GetSupportedLanguages()?.ToList();
                var lang = langs != null && langs.Contains(language) ? language : client.DefaultLanguage;
                var type = client.IsRecognitionTypeSupported(Tizen.Uix.Stt.RecognitionType.Partial)
                    ? Tizen.Uix.Stt.RecognitionType.Partial : Tizen.Uix.Stt.RecognitionType.Free;
                client.Start(lang, type);
            }

            void Result(Tizen.Uix.Stt.ResultEvent kind, string text)
            {
                if (!wanted) return;
                if (kind == Tizen.Uix.Stt.ResultEvent.PartialResult) { partial?.Invoke(text); return; }
                Done();
                if (kind == Tizen.Uix.Stt.ResultEvent.FinalResult) final?.Invoke(text); else failed?.Invoke("no result");
            }

            void Fail(string why)
            {
                if (!wanted) return;
                Done();
                failed?.Invoke(why);
            }

            public void Stop()
            {
                if (client.CurrentState == Tizen.Uix.Stt.State.Recording) client.Stop();
            }

            public void Cancel()
            {
                wanted = false;
                var s = client.CurrentState;
                if (s == Tizen.Uix.Stt.State.Recording || s == Tizen.Uix.Stt.State.Processing) client.Cancel();
                Unprepare();
            }

            /// <summary>Heard or failed: the engine lets go of the microphone.</summary>
            void Done()
            {
                wanted = false;
                Ui.Post(Unprepare);
            }

            void Unprepare()
            {
                try { if (client.CurrentState == Tizen.Uix.Stt.State.Ready) client.Unprepare(); } catch (Exception) { }
            }
        }
    }

    /// <summary>
    /// Dictation on the phone (H1 without speech recognition on the TV): the phone page's search field sends its words
    /// (`POST /setup/search` in the service, the UI command "dictation"), and the search page that opened the phone page
    /// takes them. Main thread.
    /// </summary>
    static class PhoneDictation
    {
        static Action<string> taker;

        /// <summary>[cb] takes the next words; one at a time.</summary>
        public static void Await(Action<string> cb) => taker = cb;

        public static void Stop() => taker = null;

        /// <summary>The phone sent [text]: false when nobody waits for it.</summary>
        public static bool Deliver(string text)
        {
            var cb = taker;
            if (cb == null) return false;
            Ui.Post(() => Ui.Safe("dictation", () => cb(text)));
            return true;
        }
    }
}
