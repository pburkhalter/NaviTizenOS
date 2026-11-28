using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Preview
{
    internal enum PropKind { Position, Size, Scale, Orientation, Color }

    /// <summary>
    /// One animatable property of one view, with DALi's three values: the event-side value (what the getters return;
    /// set by the app and, when an animation is played, to the animation's target at once), the scene graph's base
    /// value (set by the app, baked by animations when they end or stop) and the value of the last update frame
    /// (base plus the animators that run).
    /// </summary>
    internal sealed class Prop
    {
        public readonly float[] Target, Base, Current;

        public Prop(params float[] v)
        {
            Target = (float[])v.Clone();
            Base = (float[])v.Clone();
            Current = (float[])v.Clone();
        }

        /// <summary>The app sets a value (all components when [comp] is -1): event side and scene graph alike.</summary>
        public void Write(int comp, float[] v)
        {
            if (comp >= 0) { Target[comp] = Base[comp] = Current[comp] = v[0]; return; }
            Array.Copy(v, Target, Target.Length);
            Array.Copy(v, Base, Base.Length);
            Array.Copy(v, Current, Current.Length);
        }

        public void Write(int comp, float v) => Write(comp, new[] { v });
    }

    /// <summary>DALi's actor property indexes (Actor::Property, DevelActor) by the names GetPropertyIndex takes.</summary>
    internal static class PropertyIndex
    {
        public const int Size = 8, SizeWidth = 9, SizeHeight = 10, Position = 12, PositionX = 13, PositionY = 14, PositionZ = 15,
            Orientation = 20, Scale = 22, ScaleX = 23, ScaleY = 24, ScaleZ = 25, Visible = 27, Color = 28, ColorAlpha = 32,
            Name = 35, ClippingMode = 53, SiblingOrder = 54, Opacity = 55;

        public static readonly Dictionary<string, int> ByName = new Dictionary<string, int>
        {
            ["size"] = Size, ["sizeWidth"] = SizeWidth, ["sizeHeight"] = SizeHeight, ["sizeDepth"] = 11,
            ["position"] = Position, ["positionX"] = PositionX, ["positionY"] = PositionY, ["positionZ"] = PositionZ,
            ["orientation"] = Orientation, ["scale"] = Scale, ["scaleX"] = ScaleX, ["scaleY"] = ScaleY, ["scaleZ"] = ScaleZ,
            ["visible"] = Visible, ["color"] = Color, ["colorRed"] = 29, ["colorGreen"] = 30, ["colorBlue"] = 31,
            ["colorAlpha"] = ColorAlpha, ["name"] = Name, ["clippingMode"] = ClippingMode, ["siblingOrder"] = SiblingOrder,
            ["opacity"] = Opacity,
        };

        /// <summary>The animatable property and component (-1 = all) behind an index; null when it is not one.</summary>
        public static (PropKind kind, int comp, PropertyType type)? Animatable(int index)
        {
            switch (index)
            {
                case Size: return (PropKind.Size, -1, PropertyType.Vector3);
                case SizeWidth: return (PropKind.Size, 0, PropertyType.Float);
                case SizeHeight: return (PropKind.Size, 1, PropertyType.Float);
                case 11: return (PropKind.Size, 2, PropertyType.Float);
                case Position: return (PropKind.Position, -1, PropertyType.Vector3);
                case PositionX: return (PropKind.Position, 0, PropertyType.Float);
                case PositionY: return (PropKind.Position, 1, PropertyType.Float);
                case PositionZ: return (PropKind.Position, 2, PropertyType.Float);
                case Orientation: return (PropKind.Orientation, -1, PropertyType.Rotation);
                case Scale: return (PropKind.Scale, -1, PropertyType.Vector3);
                case ScaleX: return (PropKind.Scale, 0, PropertyType.Float);
                case ScaleY: return (PropKind.Scale, 1, PropertyType.Float);
                case ScaleZ: return (PropKind.Scale, 2, PropertyType.Float);
                case Color: return (PropKind.Color, -1, PropertyType.Vector4);
                case 29: return (PropKind.Color, 0, PropertyType.Float);
                case 30: return (PropKind.Color, 1, PropertyType.Float);
                case 31: return (PropKind.Color, 2, PropertyType.Float);
                case ColorAlpha: case Opacity: return (PropKind.Color, 3, PropertyType.Float);
                default: return null;
            }
        }
    }

    /// <summary>
    /// DALi's "process events" and update thread for the preview: size negotiation of the views on the window (a
    /// dimension the app never sized takes the view's natural size: a label its text, an image its picture), and the
    /// animations that play, one update frame at a time.
    /// </summary>
    internal static class Stage
    {
        /// <summary>Something on the window may have a new natural size (text, picture, a view added).</summary>
        public static bool Dirty;
        static readonly List<AnimationCore> playing = new List<AnimationCore>();
        /// <summary>Stopped since the last frame: their Finished signal follows the next update, as in DALi.</summary>
        static readonly List<AnimationCore> stopped = new List<AnimationCore>();
        static HashSet<Prop> live = new HashSet<Prop>();

        public static bool Animating => playing.Count > 0 || stopped.Count > 0;

        public static void MarkDirty() { Dirty = true; MainLoop.RequestFrame(); }

        public static void Started(AnimationCore a)
        {
            if (!playing.Contains(a)) playing.Add(a);
            MainLoop.RequestFrame();
        }

        public static void Stopped(AnimationCore a, bool notify)
        {
            playing.Remove(a);
            if (notify && !stopped.Contains(a)) stopped.Add(a);
            MainLoop.RequestFrame();
        }

        public static void ProcessEvents()
        {
            if (!Dirty) return;
            Dirty = false;
            var w = Window.Instance;
            if (w == null) return;
            foreach (var layer in w.Layers)
                foreach (var v in layer.ChildList) Relayout(v);
        }

        /// <summary>DALi's USE_NATURAL_SIZE (the default until the app sets a size): the negotiated size is the natural one.</summary>
        static void Relayout(View v)
        {
            if (!v.fixedWidth || !v.fixedHeight)
            {
                var n = v.NaturalSizeOf();
                if (!v.fixedWidth) v.size.Write(0, n.w);
                if (!v.fixedHeight) v.size.Write(1, n.h);
            }
            foreach (var c in v.ChildList) Relayout(c);
        }

        /// <summary>One update frame at [now] (ms): every playing animation applies its animators, finished ones bake.</summary>
        public static void UpdateFrame(double now)
        {
            var next = new HashSet<Prop>();
            var snapshot = playing.ToArray();
            foreach (var a in snapshot) if (a.State == Animation.States.Playing) a.CollectProps(next);
            // Every property starts the frame at its base value; the animators then write over it in play order.
            foreach (var p in live) Array.Copy(p.Base, p.Current, p.Base.Length);
            foreach (var p in next) Array.Copy(p.Base, p.Current, p.Base.Length);
            live = next;
            var done = new List<AnimationCore>();
            foreach (var a in snapshot)
                if (a.State == Animation.States.Playing && a.Update(now)) done.Add(a);
            foreach (var a in done)
            {
                a.Finish();
                playing.Remove(a);
                a.QueueFinished();
            }
            foreach (var a in stopped) a.QueueFinished();
            stopped.Clear();
        }
    }
}
