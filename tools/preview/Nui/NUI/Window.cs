using System;
using System.Collections.Generic;
using Navi.Preview;
using Tizen.NUI.BaseComponents;

namespace Tizen.NUI
{
    /// <summary>
    /// A layer: a full-window container drawn in layer order (the default layer first). Like NUI's Layer, its children
    /// are only the views added to it (an added layer is not among the default layer's children).
    /// </summary>
    public class Layer : Container
    {
        internal Window window;
        bool visible = true;
        float opacity = 1f;
        string name = "";

        public Layer() { }

        public override void Add(View child)
        {
            MainLoop.AssertUiThread("Layer.Add");
            if (child == null) return;
            var old = child.parent;
            if (ReferenceEquals(old, this)) return;
            old?.Remove(child);
            child.parent = this;
            ChildList.Add(child);
            if (OnWindow) child.Connect();
        }

        public override void Remove(View child)
        {
            if (child == null || !ReferenceEquals(child.parent, this)) return;
            RemoveChild(child);
        }

        public override View GetChildAt(uint index) => index < ChildList.Count ? ChildList[(int)index] : null;
        public override uint GetChildCount() => (uint)ChildList.Count;
        public new uint ChildCount => GetChildCount();
        public override Container GetParent() => window != null && window.Layers.Count > 0 && !ReferenceEquals(window.Layers[0], this) ? window.Layers[0] : null;
        internal override bool OnWindow => window != null;

        public bool Visibility { get => visible; set => visible = value; }
        public float Opacity { get => opacity; set => opacity = value; }
        public string Name { get => name; set => name = value ?? ""; }
        public uint Depth => window == null ? 0u : (uint)window.Layers.IndexOf(this);

        public void Raise() => Swap(+1);
        public void Lower() => Swap(-1);
        public void RaiseToTop() => Place(() => window.Layers.Count);
        public void LowerToBottom() => Place(() => 0);
        public void MoveAbove(Layer target) { if (target?.window == window && !ReferenceEquals(target, this)) Place(() => window.Layers.IndexOf(target) + 1); }
        public void MoveBelow(Layer target) { if (target?.window == window && !ReferenceEquals(target, this)) Place(() => window.Layers.IndexOf(target)); }

        void Swap(int dir)
        {
            if (window == null) return;
            var list = window.Layers;
            int i = list.IndexOf(this), j = i + dir;
            if (j < 0 || j >= list.Count) return;
            list[i] = list[j];
            list[j] = this;
        }

        /// <summary>Takes the layer out and inserts it where [at] says (computed without it).</summary>
        void Place(Func<int> at)
        {
            if (window == null) return;
            window.Layers.Remove(this);
            window.Layers.Insert(Math.Max(0, Math.Min(window.Layers.Count, at())), this);
        }

        internal void Attach(Window w)
        {
            window = w;
            foreach (var c in ChildList.ToArray()) c.Connect();
        }

        internal void Detach()
        {
            foreach (var c in ChildList.ToArray()) c.Disconnect();
            window = null;
        }

        public static Layer DownCast(BaseHandle handle) => handle as Layer;
    }

    /// <summary>A key event: the DALi key name ("Left", "Return", "XF86Back") and down or up.</summary>
    public class Key : IDisposable
    {
        public enum StateType { Down = 0, Up = 1, Last = 2 }

        public Key() { }

        public string KeyPressedName { get; set; } = "";
        public string KeyPressed => "";
        public string LogicalKey => KeyPressedName;
        public int KeyCode { get; set; }
        public int KeyModifier { get; set; }
        public uint Time { get; set; }
        public StateType State { get; set; }
        public string DeviceName => "preview";
        public bool IsShiftModifier() => false;
        public bool IsCtrlModifier() => false;
        public bool IsAltModifier() => false;

        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>Which mouse button a touch point is (DALi: Primary 1, Tertiary 2, Secondary 3).</summary>
    public enum MouseButton { Invalid = -1, Primary = 1, Secondary = 3, Tertiary = 2 }

    /// <summary>A touch or hover point's state.</summary>
    public enum PointStateType { Down = 0, Finished = 1, Interrupted = 5, Leave = 3, Motion = 2, Started = 0, Stationary = 4, Up = 1 }

    /// <summary>A touch event (points with screen positions, states and mouse buttons). The preview has no pointer: none is made.</summary>
    public class Touch : BaseHandle
    {
        public Touch() { }
        public uint GetPointCount() => 0;
        public Vector2 GetScreenPosition(uint point) => new Vector2(0, 0);
        public PointStateType GetState(uint point) => PointStateType.Finished;
        public MouseButton GetMouseButton(uint point) => MouseButton.Invalid;
    }

    /// <summary>A hover event (a mouse moving without a button). The preview has no pointer: none is made.</summary>
    public class Hover : IDisposable
    {
        public Hover() { }
        public uint GetPointCount() => 0;
        public Vector2 GetScreenPosition(uint point) => new Vector2(0, 0);
        public PointStateType GetState(uint point) => PointStateType.Finished;
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>A wheel event: Direction 0 vertical, 1 horizontal; Z the steps (negative: up or left).</summary>
    public class Wheel : IDisposable
    {
        public enum WheelType { MouseWheel = 0, CustomWheel = 1 }

        public Wheel() { }
        public int Direction { get; internal set; }
        public int Z { get; internal set; }
        public WheelType Type { get; internal set; }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>
    /// The app's window: 1920×1080 (the TV's UI plane), layers in draw order, the key event. Lower sends Navi to the
    /// back: as on the TV the app is paused shortly after (the input behind it shows).
    /// </summary>
    public class Window : BaseHandle
    {
        internal static Window instance;
        internal readonly List<Layer> Layers = new List<Layer>();
        Color background = new Color(0, 0, 0, 1);
        internal bool transparent;

        internal Window()
        {
            var root = new Layer();
            Layers.Add(root);
            root.Attach(this);
        }

        public static Window Instance => instance;

        public event EventHandler<KeyEventArgs> KeyEvent;

        public class KeyEventArgs : EventArgs
        {
            public Key Key { get; set; }
        }

        public Layer GetDefaultLayer() => Layers[0];

        public void AddLayer(Layer layer)
        {
            MainLoop.AssertUiThread("Window.AddLayer");
            if (layer == null || Layers.Contains(layer)) return;
            Layers.Add(layer);
            layer.Attach(this);
        }

        public void RemoveLayer(Layer layer)
        {
            if (layer == null || ReferenceEquals(layer, Layers[0]) || !Layers.Remove(layer)) return;
            layer.Detach();
        }

        public uint LayerCount => (uint)Layers.Count;
        public Layer GetLayer(uint depth) => depth < Layers.Count ? Layers[(int)depth] : null;

        public void Add(View view) => GetDefaultLayer().Add(view);
        public void Remove(View view) => GetDefaultLayer().Remove(view);

        public Color BackgroundColor
        {
            get => new Color(background.R, background.G, background.B, background.A);
            set => background = new Color(value.R, value.G, value.B, value.A);
        }

        public Size2D Size => new Size2D(1920, 1080);
        public Size2D WindowSize { get => new Size2D(1920, 1080); set { } }
        public Position2D WindowPosition { get => new Position2D(0, 0); set { } }
        public Vector2 Dpi => new Vector2(320, 320);
        public string Title { get; set; } = "";

        public void SetTransparency(bool transparent) => this.transparent = transparent;

        public void Show() { }
        public void Hide() { }
        public bool IsVisible() => true;
        public void Activate() => NUIApplication.Instance?.Front("window activated");
        public void Raise() => NUIApplication.Instance?.Front("window raised");

        /// <summary>To the back: the app is paused soon after (on the TV: the input or the app behind shows).</summary>
        public void Lower()
        {
            Host.Note("window lowered: the app pauses (scripts/preview.sh launch brings it back)");
            var t = new TimerCore { Interval = 100 };
            t.Fire = () => { NUIApplication.Instance?.Away("window lowered"); return false; };
            t.Start();
        }

        /// <summary>Delivers a key like the remote's: KeyEvent on the UI thread (DALi's FeedKey).</summary>
        public void FeedKey(Key keyEvent) => KeyEvent?.Invoke(this, new KeyEventArgs { Key = keyEvent });

        public static void FeedKeyEvent(Key keyEvent) => instance?.FeedKey(keyEvent);
    }
}
