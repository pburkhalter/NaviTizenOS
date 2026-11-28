using System;
using System.Collections.Generic;
using Navi.Preview;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Tizen.NUI
{
    /// <summary>
    /// A DALi animation. Play sets every animated property's event-side value to its target at once (the getters, and
    /// so /scene, show where it ends); the rendered value moves frame by frame from the property's base value. The end
    /// bakes per EndAction; Stop bakes the current value (Cancel), the target (StopFinal) or nothing (Discard) and also
    /// signals Finished after the next frame; Clear stops without that signal. An animation whose C# object is collected
    /// stops where it is (the reason the app keeps every animation in a field on the TV).
    /// </summary>
    public class Animation : BaseHandle
    {
        public enum EndActions { Cancel = 0, Discard = 1, StopFinal = 2 }
        public enum States { Stopped = 0, Playing = 1, Paused = 2 }
        public enum Interpolation { Linear = 0, Cubic = 1 }

        internal readonly AnimationCore core;

        public Animation() : this(0) { }

        public Animation(int durationMilliSeconds)
        {
            core = new AnimationCore(this) { DurationMs = Math.Max(0, durationMilliSeconds) };
        }

        public event EventHandler Finished;
        public event EventHandler ProgressReached;

        internal void RaiseFinished() => Finished?.Invoke(this, EventArgs.Empty);
        internal void RaiseProgressReached() => ProgressReached?.Invoke(this, EventArgs.Empty);

        public int Duration
        {
            get => (int)core.DurationMs;
            set => core.DurationMs = Math.Max(0, value);
        }

        public AlphaFunction DefaultAlphaFunction { get; set; } = new AlphaFunction(AlphaFunction.BuiltinFunctions.Default);
        public States State => core.State;
        public EndActions EndAction { get => core.EndAction; set => core.EndAction = value; }
        public EndActions DisconnectAction { get; set; } = EndActions.StopFinal;
        /// <summary>DALi: looping = a loop count other than 1 (0 = for ever).</summary>
        public bool Looping { get => core.LoopCount != 1; set => core.LoopCount = value ? 0 : 1; }
        public int LoopCount { get => core.LoopCount; set => core.LoopCount = Math.Max(0, value); }
        public int CurrentLoop => core.CurrentLoop;
        public float SpeedFactor { get => core.Speed; set => core.Speed = value; }
        public float CurrentProgress { get => core.Progress(MainLoop.Now); set => core.Seek(value); }
        public float ProgressNotification { get => core.ProgressMarker; set => core.ProgressMarker = value; }

        public void AnimateTo(View target, string property, object destinationValue, AlphaFunction alphaFunction = null) =>
            Add(target, property, destinationValue, false, 0, (int)core.DurationMs, alphaFunction);

        public void AnimateTo(View target, string property, object destinationValue, int startTime, int endTime, AlphaFunction alphaFunction = null) =>
            Add(target, property, destinationValue, false, startTime, endTime, alphaFunction);

        public void AnimateBy(View target, string property, object relativeValue, AlphaFunction alphaFunction = null) =>
            Add(target, property, relativeValue, true, 0, (int)core.DurationMs, alphaFunction);

        public void AnimateBy(View target, string property, object relativeValue, int startTime, int endTime, AlphaFunction alphaFunction = null) =>
            Add(target, property, relativeValue, true, startTime, endTime, alphaFunction);

        /// <summary>NUI lower-cases the first letter ("Opacity" → "opacity") and converts the value; DALi checks the type.</summary>
        void Add(View target, string property, object value, bool by, int startMs, int endMs, AlphaFunction alpha)
        {
            MainLoop.AssertUiThread("Animation.Animate");
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (string.IsNullOrEmpty(property)) throw new ArgumentException("property");
            var name = char.ToLowerInvariant(property[0]) + property.Substring(1);
            int index = target.GetPropertyIndex(name);
            // A registered (custom) property animates like a built-in one of its type.
            var custom = index >= 0 ? target.Custom(index) : null;
            var p = custom != null ? (PropKind.Position, -1, custom.Value.type) : index >= 0 ? PropertyIndex.Animatable(index) : null;
            if (p == null) throw new ArgumentException($"DALi: property '{name}' of {target.GetType().Name} is not animatable");
            var pv = PropertyValue.CreateFromObject(value);
            if (pv.type != p.Value.type)
                throw new ArgumentException($"DALi: Property and target types don't match ({name} is {p.Value.type}, the value {pv.type})");
            float[] v = p.Value.type == PropertyType.Float ? new[] { (float)pv.v } : pv.Vector;
            core.Animators.Add(new Animator
            {
                Target = target, Kind = p.Value.kind, Comp = p.Value.comp, Custom = custom != null ? index : -1, Value = (float[])v.Clone(),
                By = by, Alpha = alpha ?? DefaultAlphaFunction, DelayMs = startMs, DurMs = Math.Max(0, endMs - startMs),
            });
        }

        public void Play()
        {
            MainLoop.AssertUiThread("Animation.Play");
            core.Play(0);
        }

        public void PlayFrom(float progress)
        {
            core.Seek(progress);
            core.Play(0);
        }

        public void PlayAfter(int delayMilliseconds) => core.Play(Math.Max(0, delayMilliseconds));

        public void Pause() => core.Pause();
        public void Stop() => core.Stop(core.EndAction);
        public void Stop(EndActions action) => core.Stop(action);
        public void Clear() => core.Clear();

        public static Animation DownCast(BaseHandle handle) => handle as Animation;

        protected override void Dispose(DisposeTypes type)
        {
            if (disposed) return;
            // The native animation goes: a playing one bakes where it is. Implicit (the finalizer): on the UI thread later.
            if (type == DisposeTypes.Explicit) core.Destroy();
            else MainLoop.Post(core.Destroy);
            base.Dispose(type);
        }
    }

    /// <summary>The time curve of an animator: DALi's built-in functions, a cubic Bézier or a delegate (float → float).</summary>
    public class AlphaFunction : IDisposable
    {
        public enum BuiltinFunctions
        {
            Default = 0, Linear = 1, Reverse = 2, EaseInSquare = 3, EaseOutSquare = 4, EaseIn = 5, EaseOut = 6, EaseInOut = 7,
            EaseInSine = 8, EaseOutSine = 9, EaseInOutSine = 10, Bounce = 11, Sin = 12, EaseOutBack = 13, Count = 14,
        }

        public enum Modes { BuiltinFunction = 0, CustomFunction = 1, Bezier = 2 }

        readonly BuiltinFunctions builtin;
        readonly Modes mode;
        readonly Delegate custom;
        readonly float x1, y1, x2, y2;

        public AlphaFunction() : this(BuiltinFunctions.Default) { }
        public AlphaFunction(BuiltinFunctions function) { builtin = function; mode = Modes.BuiltinFunction; }
        public AlphaFunction(Delegate func) { custom = func; mode = Modes.CustomFunction; }

        public AlphaFunction(Vector2 controlPoint0, Vector2 controlPoint1)
        {
            mode = Modes.Bezier;
            x1 = Math.Max(0, Math.Min(1, controlPoint0.X)); y1 = controlPoint0.Y;
            x2 = Math.Max(0, Math.Min(1, controlPoint1.X)); y2 = controlPoint1.Y;
        }

        public BuiltinFunctions GetBuiltinFunction() => builtin;
        public Modes GetMode() => mode;

        public void GetBezierControlPoints(out Vector2 controlPoint0, out Vector2 controlPoint1)
        {
            controlPoint0 = new Vector2(x1, y1);
            controlPoint1 = new Vector2(x2, y2);
        }

        /// <summary>The value at [t] in 0..1, with DALi's formulas (alpha-function.cpp).</summary>
        internal float Eval(float t)
        {
            if (mode == Modes.CustomFunction) return Convert.ToSingle(custom.DynamicInvoke(t));
            if (mode == Modes.Bezier) return Bezier(t);
            const float pi = (float)Math.PI;
            switch (builtin)
            {
                case BuiltinFunctions.Reverse: return 1f - t;
                case BuiltinFunctions.EaseInSquare: return t * t;
                case BuiltinFunctions.EaseOutSquare: return 1f - (1f - t) * (1f - t);
                case BuiltinFunctions.EaseIn: return t * t * t;
                case BuiltinFunctions.EaseOut: { float u = t - 1f; return u * u * u + 1f; }
                case BuiltinFunctions.EaseInOut: return t * t * (3f - 2f * t);
                case BuiltinFunctions.EaseInSine: return -(float)Math.Cos(t * pi * 0.5f) + 1f;
                case BuiltinFunctions.EaseOutSine: return (float)Math.Sin(t * pi * 0.5f);
                case BuiltinFunctions.EaseInOutSine: return -0.5f * ((float)Math.Cos(pi * t) - 1f);
                case BuiltinFunctions.Bounce: return (float)Math.Sin(t * pi);
                case BuiltinFunctions.Sin: return 0.5f - (float)Math.Cos(t * 2f * pi) * 0.5f;
                case BuiltinFunctions.EaseOutBack: { const float s = 1.70158f; float u = t - 1f; return 1f + u * u * ((s + 1f) * u + s); }
                default: return t; // Default and Linear
            }
        }

        float Bezier(float x)
        {
            // Solve x(s) = x for the curve parameter s (x(s) rises monotonically for control x in 0..1), then y(s).
            float lo = 0, hi = 1, s = x;
            for (int i = 0; i < 30; i++)
            {
                float bx = B(s, x1, x2);
                if (Math.Abs(bx - x) < 1e-5f) break;
                if (bx < x) lo = s; else hi = s;
                s = (lo + hi) / 2;
            }
            return B(s, y1, y2);
        }

        static float B(float s, float p1, float p2) { float u = 1 - s; return 3 * u * u * s * p1 + 3 * u * s * s * p2 + s * s * s; }

        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }
}

namespace Navi.Preview
{
    /// <summary>One property change of an animation over its time window.</summary>
    internal sealed class Animator
    {
        public View Target;
        public PropKind Kind;
        public int Comp;
        /// <summary>The index of a registered (custom) property, else -1.</summary>
        public int Custom = -1;
        public float[] Value;
        public bool By;
        public AlphaFunction Alpha;
        public double DelayMs, DurMs;
        public bool Applied;

        public Prop Prop => Custom >= 0 ? Target.Custom(Custom).Value.prop : Target.Prop(Kind);

        /// <summary>DALi's functors: To = current + (target − current) · alpha, By = current + relative · alpha.</summary>
        public void Apply(double elapsedMs)
        {
            if (Target.IsDisposedInternal || elapsedMs < DelayMs) return;
            float t = DurMs <= 0 ? 1f : (float)Math.Min(1.0, (elapsedMs - DelayMs) / DurMs);
            float a = Alpha.Eval(t);
            var p = Prop;
            Applied = true;
            if (Kind == PropKind.Orientation && Comp < 0)
            {
                var cur = new Rotation(p.Current[0], p.Current[1], p.Current[2], p.Current[3]);
                Rotation dest;
                if (By)
                {
                    // Relative rotation: current · relative^alpha, as a slerp from identity.
                    var rel = Rotation.Slerp(new Rotation(), new Rotation(Value[0], Value[1], Value[2], Value[3]), a);
                    dest = Multiply(cur, rel);
                }
                else dest = Rotation.Slerp(cur, new Rotation(Value[0], Value[1], Value[2], Value[3]), a);
                p.Current[0] = dest.x; p.Current[1] = dest.y; p.Current[2] = dest.z; p.Current[3] = dest.w;
                return;
            }
            if (Comp >= 0)
            {
                float c = p.Current[Comp];
                p.Current[Comp] = By ? c + Value[0] * a : c + (Value[0] - c) * a;
                return;
            }
            for (int i = 0; i < Value.Length && i < p.Current.Length; i++)
            {
                float c = p.Current[i];
                p.Current[i] = By ? c + Value[i] * a : c + (Value[i] - c) * a;
            }
        }

        /// <summary>At Play: the event side jumps to the target (To) or by the relative value (By).</summary>
        public void NotifyTarget()
        {
            if (Target.IsDisposedInternal) return;
            var p = Prop;
            if (Kind == PropKind.Orientation && Comp < 0)
            {
                var d = By ? Multiply(new Rotation(p.Target[0], p.Target[1], p.Target[2], p.Target[3]), new Rotation(Value[0], Value[1], Value[2], Value[3]))
                    : new Rotation(Value[0], Value[1], Value[2], Value[3]);
                p.Target[0] = d.x; p.Target[1] = d.y; p.Target[2] = d.z; p.Target[3] = d.w;
                return;
            }
            if (Comp >= 0) { p.Target[Comp] = By ? p.Target[Comp] + Value[0] : Value[0]; return; }
            for (int i = 0; i < Value.Length && i < p.Target.Length; i++) p.Target[i] = By ? p.Target[i] + Value[i] : Value[i];
        }

        /// <summary>The value the animator ends with (StopFinal bakes it).</summary>
        public void BakeFinal()
        {
            if (Target.IsDisposedInternal) return;
            var p = Prop;
            if (Kind == PropKind.Orientation && Comp < 0)
            {
                var d = By ? Multiply(new Rotation(p.Base[0], p.Base[1], p.Base[2], p.Base[3]), new Rotation(Value[0], Value[1], Value[2], Value[3]))
                    : new Rotation(Value[0], Value[1], Value[2], Value[3]);
                p.Base[0] = p.Current[0] = d.x; p.Base[1] = p.Current[1] = d.y; p.Base[2] = p.Current[2] = d.z; p.Base[3] = p.Current[3] = d.w;
                return;
            }
            float end = Alpha.Eval(1f);
            if (Comp >= 0) { float b = p.Base[Comp]; p.Base[Comp] = p.Current[Comp] = By ? b + Value[0] * end : b + (Value[0] - b) * end; return; }
            for (int i = 0; i < Value.Length && i < p.Base.Length; i++)
            {
                float b = p.Base[i];
                p.Base[i] = p.Current[i] = By ? b + Value[i] * end : b + (Value[i] - b) * end;
            }
        }

        static Rotation Multiply(Rotation q, Rotation r) => new Rotation(
            q.w * r.x + q.x * r.w + q.y * r.z - q.z * r.y,
            q.w * r.y - q.x * r.z + q.y * r.w + q.z * r.x,
            q.w * r.z + q.x * r.y - q.y * r.x + q.z * r.w,
            q.w * r.w - q.x * r.x - q.y * r.y - q.z * r.z);
    }

    /// <summary>The scene-graph side of an Animation; held by the stage while it plays, the public object only weakly.</summary>
    internal sealed class AnimationCore
    {
        readonly WeakReference<Animation> owner;
        public readonly List<Animator> Animators = new List<Animator>();
        public double DurationMs;
        public Animation.States State = Animation.States.Stopped;
        public Animation.EndActions EndAction = Animation.EndActions.Cancel;
        public int LoopCount = 1, CurrentLoop;
        public float Speed = 1f, ProgressMarker;
        int playedCount, notifiedCount;
        double startedAt, elapsedAtPause, seekMs, delayUntil;
        bool markerSignalled;

        public AnimationCore(Animation owner) { this.owner = new WeakReference<Animation>(owner); }

        double Elapsed(double now)
        {
            if (State == Animation.States.Paused) return elapsedAtPause;
            if (State != Animation.States.Playing) return seekMs;
            return Math.Max(0, now - Math.Max(startedAt, delayUntil)) * Speed + seekMs;
        }

        public float Progress(double now) => DurationMs <= 0 ? 0f : (float)Math.Min(1.0, Elapsed(now) / DurationMs);

        public void Seek(float progress)
        {
            seekMs = Math.Max(0, Math.Min(1, progress)) * DurationMs;
            if (State == Animation.States.Playing) startedAt = MainLoop.Now;
            if (State == Animation.States.Paused) elapsedAtPause = seekMs;
        }

        public void Play(int delayMs)
        {
            double now = MainLoop.Now;
            if (State == Animation.States.Paused) { seekMs = elapsedAtPause; startedAt = now; }
            else if (State == Animation.States.Stopped) { startedAt = now; CurrentLoop = 0; markerSignalled = false; }
            delayUntil = now + delayMs;
            State = Animation.States.Playing;
            foreach (var a in Animators) a.NotifyTarget();
            Stage.Started(this);
        }

        public void Pause()
        {
            if (State != Animation.States.Playing) return;
            elapsedAtPause = Elapsed(MainLoop.Now);
            State = Animation.States.Paused;
        }

        /// <summary>Stop: bake per [action], the event side follows; Finished after the next frame.</summary>
        public void Stop(Animation.EndActions action)
        {
            if (State == Animation.States.Stopped) return;
            Bake(action, notify: true);
            State = Animation.States.Stopped;
            seekMs = 0;
            playedCount++;
            Stage.Stopped(this, notify: true);
        }

        /// <summary>Clear: the scene object is replaced (a playing one bakes per EndAction), no Finished signal follows.</summary>
        public void Clear()
        {
            if (State != Animation.States.Stopped)
            {
                Bake(EndAction, notify: EndAction == Animation.EndActions.Cancel);
                State = Animation.States.Stopped;
                Stage.Stopped(this, notify: false);
            }
            Animators.Clear();
            playedCount = notifiedCount = 0;
            seekMs = 0;
        }

        /// <summary>The native animation is destroyed: a playing one bakes per EndAction; the event side keeps the targets.</summary>
        public void Destroy()
        {
            if (State != Animation.States.Stopped) Bake(EndAction, notify: false);
            State = Animation.States.Stopped;
            Stage.Stopped(this, notify: false);
        }

        void Bake(Animation.EndActions action, bool notify)
        {
            foreach (var a in Animators)
            {
                if (a.Target.IsDisposedInternal) continue;
                var p = a.Prop;
                if (action == Animation.EndActions.StopFinal) a.BakeFinal();
                else if (action == Animation.EndActions.Cancel) Array.Copy(p.Current, p.Base, p.Base.Length);
                if (notify && action != Animation.EndActions.Discard) Array.Copy(action == Animation.EndActions.Cancel ? p.Current : p.Base, p.Target, p.Target.Length);
            }
        }

        public void CollectProps(HashSet<Prop> into)
        {
            foreach (var a in Animators) if (!a.Target.IsDisposedInternal) into.Add(a.Prop);
        }

        /// <summary>One frame; true when the animation has played to its end.</summary>
        public bool Update(double now)
        {
            if (now < delayUntil) return false;
            double e = Elapsed(now);
            bool done = false;
            if (DurationMs <= 0) done = true;
            else if (e >= DurationMs)
            {
                if (LoopCount != 1 && (LoopCount == 0 || CurrentLoop + 1 < LoopCount))
                {
                    int loops = (int)(e / DurationMs);
                    CurrentLoop += loops;
                    startedAt = now; seekMs = e % DurationMs;
                    e = seekMs;
                    markerSignalled = false;
                }
                else done = true;
            }
            double at = done ? DurationMs : e;
            foreach (var a in Animators) a.Apply(at);
            if (ProgressMarker > 0 && !markerSignalled && DurationMs > 0 && at / DurationMs >= ProgressMarker)
            {
                markerSignalled = true;
                if (owner.TryGetTarget(out var o)) MainLoop.Signal(o.RaiseProgressReached);
            }
            return done;
        }

        /// <summary>Played to the end: bake per EndAction (the event side already holds the targets since Play).</summary>
        public void Finish()
        {
            if (EndAction != Animation.EndActions.Discard)
                foreach (var a in Animators) if (!a.Target.IsDisposedInternal && a.Applied) Array.Copy(a.Prop.Current, a.Prop.Base, a.Prop.Base.Length);
            State = Animation.States.Stopped;
            seekMs = 0;
            playedCount++;
        }

        /// <summary>The Finished signal on the UI thread's next turn, unless a Clear came first.</summary>
        public void QueueFinished()
        {
            MainLoop.Signal(() =>
            {
                if (playedCount <= notifiedCount) return;
                notifiedCount = playedCount;
                if (owner.TryGetTarget(out var o) && !o.IsDisposedInternal) o.RaiseFinished();
            });
        }
    }
}
