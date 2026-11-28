using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Navi.Preview;

namespace Tizen.NUI.BaseComponents
{
    /// <summary>
    /// A DALi actor/control. Properties as in NUI API 5: the getters return the event-side value (what was set, or an
    /// animation's target from the moment it plays), new value objects each time; Position2D/Size2D truncate to ints.
    /// Defaults like NUI's View: ParentOrigin TopLeft, PivotPoint Center, PositionUsesPivotPoint false. A dimension that
    /// was never sized takes the natural size at the next size negotiation (DALi's USE_NATURAL_SIZE). Children keep
    /// their order (RaiseToTop moves one to the end, it then draws last); Add moves a view from its old parent. Dispose
    /// takes the view out of its parent and unparents its children; using a disposed view throws, as DALi asserts.
    /// </summary>
    public class View : Container
    {
        internal readonly Prop position = new Prop(0, 0, 0);
        internal readonly Prop size = new Prop(0, 0, 0);
        internal readonly Prop scale = new Prop(1, 1, 1);
        internal readonly Prop orientation = new Prop(0, 0, 0, 1);
        internal readonly Prop color = new Prop(1, 1, 1, 1);
        internal float[] parentOrigin = { 0f, 0f, 0.5f }, pivot = { 0.5f, 0.5f, 0.5f };
        internal bool positionUsesPivot, visible = true, fixedWidth, fixedHeight;
        internal ClippingModeType clipping = ClippingModeType.Disabled;
        internal Color background;
        internal string backgroundImage = "";
        internal PropertyMap backgroundMap;
        internal Container parent;
        string name = "";

        public View() { Work.Views++; }

        /// <summary>NUI's own focus directions: a nested type, so inside a View subclass the bare name means this one.</summary>
        public enum FocusDirection { Left = 0, Right = 1, Up = 2, Down = 3, PageUp = 4, PageDown = 5 }

        internal Prop Prop(PropKind k)
        {
            switch (k)
            {
                case PropKind.Position: return position;
                case PropKind.Size: return size;
                case PropKind.Scale: return scale;
                case PropKind.Orientation: return orientation;
                default: return color;
            }
        }

        internal void Use(string what)
        {
            if (disposed) throw new ObjectDisposedException(GetType().Name, "DALi: the view's handle is empty (" + what + " after Dispose)");
            MainLoop.AssertUiThread(GetType().Name + "." + what);
        }

        // ---- events -------------------------------------------------------------------------------------------------

        public event EventHandler AddedToWindow;
        public event EventHandler RemovedFromWindow;
        public event EventHandler Relayout;

        // Pointer signals (a mouse, a touch screen): the preview has no pointer, so they never come (Navi's own
        // developer route POST /pointer feeds its Pointer directly). DALi delivers them only to views that connect them.
        public event EventHandlerWithReturnType<object, TouchEventArgs, bool> TouchEvent;
        public event EventHandlerWithReturnType<object, HoverEventArgs, bool> HoverEvent;
        public event EventHandlerWithReturnType<object, WheelEventArgs, bool> WheelEvent;

        public class TouchEventArgs : EventArgs
        {
            public Touch Touch { get; set; }
        }

        public class HoverEventArgs : EventArgs
        {
            public Hover Hover { get; set; }
        }

        public class WheelEventArgs : EventArgs
        {
            public Wheel Wheel { get; set; }
        }

        /// <summary>Not used: keeps the compiler from warning about signals the preview never raises.</summary>
        internal bool PointerConnected => TouchEvent != null || HoverEvent != null || WheelEvent != null;

        // ---- tree ---------------------------------------------------------------------------------------------------

        public override void Add(View child)
        {
            Use("Add");
            if (child == null) return;
            if (ReferenceEquals(child, this)) throw new InvalidOperationException("DALi: cannot add a view to itself");
            var old = child.parent;
            if (ReferenceEquals(old, this)) return;
            old?.Remove(child);
            child.parent = this;
            ChildList.Add(child);
            if (OnWindow) child.Connect();
        }

        public override void Remove(View child)
        {
            Use("Remove");
            if (child == null || !ReferenceEquals(child.parent, this)) return;
            ChildList.Remove(child);
            child.parent = null;
            if (OnWindow) child.Disconnect();
        }

        public override View GetChildAt(uint index) => index < ChildList.Count ? ChildList[(int)index] : null;
        public override uint GetChildCount() => (uint)ChildList.Count;
        public new uint ChildCount => GetChildCount();
        public override Container GetParent() => parent;

        internal override bool OnWindow => connected;
        bool connected;

        internal void Connect()
        {
            if (connected) return;
            connected = true;
            Stage.MarkDirty();
            foreach (var c in ChildList.ToArray()) c.Connect();
            AddedToWindow?.Invoke(this, EventArgs.Empty);
        }

        internal void Disconnect()
        {
            if (!connected) return;
            connected = false;
            foreach (var c in ChildList.ToArray()) c.Disconnect();
            RemovedFromWindow?.Invoke(this, EventArgs.Empty);
        }

        public void RaiseToTop() => Reorder(int.MaxValue);
        public void LowerToBottom() => Reorder(int.MinValue);

        public int SiblingOrder
        {
            get => parent == null ? 0 : parent.ChildList.IndexOf(this);
            set => Reorder(value);
        }

        void Reorder(int to)
        {
            Use("reorder");
            if (parent == null) return;
            var list = parent.ChildList;
            int i = list.IndexOf(this);
            int j = Math.Max(0, Math.Min(list.Count - 1, to));
            if (i == j) return;
            list.RemoveAt(i);
            list.Insert(j, this);
        }

        protected override void Dispose(DisposeTypes type)
        {
            if (disposed) return;
            if (type == DisposeTypes.Explicit)
            {
                parent?.RemoveChild(this);
                foreach (var c in ChildList.ToArray()) { c.parent = null; if (connected) c.Disconnect(); }
                ChildList.Clear();
            }
            base.Dispose(type);
        }

        // ---- geometry -----------------------------------------------------------------------------------------------

        public Position Position
        {
            get { Use("Position"); return new Position(position.Target[0], position.Target[1], position.Target[2]); }
            set { Use("Position"); position.Write(-1, new[] { value.X, value.Y, value.Z }); }
        }

        public Position2D Position2D
        {
            get { Use("Position2D"); return new Position2D((int)position.Target[0], (int)position.Target[1]); }
            set { Use("Position2D"); position.Write(-1, new[] { (float)value.X, value.Y, 0f }); }
        }

        public float PositionX { get { Use("PositionX"); return position.Target[0]; } set { Use("PositionX"); position.Write(0, value); } }
        public float PositionY { get { Use("PositionY"); return position.Target[1]; } set { Use("PositionY"); position.Write(1, value); } }
        public float PositionZ { get { Use("PositionZ"); return position.Target[2]; } set { Use("PositionZ"); position.Write(2, value); } }

        public Size2D Size2D
        {
            get { Use("Size2D"); return new Size2D((int)size.Target[0], (int)size.Target[1]); }
            set { Use("Size2D"); SetSize(value.Width, value.Height, 0f); }
        }

        public Size Size
        {
            get { Use("Size"); return new Size(size.Target[0], size.Target[1], size.Target[2]); }
            set { Use("Size"); SetSize(value.Width, value.Height, value.Depth); }
        }

        public float SizeWidth
        {
            get { Use("SizeWidth"); return size.Target[0]; }
            set { Use("SizeWidth"); fixedWidth = true; size.Write(0, value); SizeChanged(); }
        }

        public float SizeHeight
        {
            get { Use("SizeHeight"); return size.Target[1]; }
            set { Use("SizeHeight"); fixedHeight = true; size.Write(1, value); SizeChanged(); }
        }

        void SetSize(float w, float h, float d)
        {
            fixedWidth = fixedHeight = true;
            size.Write(-1, new[] { w, h, d });
            SizeChanged();
        }

        internal virtual void SizeChanged() { }

        public Position ParentOrigin
        {
            get { Use("ParentOrigin"); return new Position(parentOrigin[0], parentOrigin[1], parentOrigin[2]); }
            set { Use("ParentOrigin"); parentOrigin = new[] { value.X, value.Y, value.Z }; }
        }

        public Position PivotPoint
        {
            get { Use("PivotPoint"); return new Position(pivot[0], pivot[1], pivot[2]); }
            set { Use("PivotPoint"); pivot = new[] { value.X, value.Y, value.Z }; }
        }

        public bool PositionUsesPivotPoint { get { Use("PositionUsesPivotPoint"); return positionUsesPivot; } set { Use("PositionUsesPivotPoint"); positionUsesPivot = value; } }
        public bool PositionUsesAnchorPoint { get => PositionUsesPivotPoint; set => PositionUsesPivotPoint = value; }

        public Vector3 Scale
        {
            get { Use("Scale"); return new Vector3(scale.Target[0], scale.Target[1], scale.Target[2]); }
            set { Use("Scale"); scale.Write(-1, new[] { value.X, value.Y, value.Z }); }
        }

        public float ScaleX { get { Use("ScaleX"); return scale.Target[0]; } set { Use("ScaleX"); scale.Write(0, value); } }
        public float ScaleY { get { Use("ScaleY"); return scale.Target[1]; } set { Use("ScaleY"); scale.Write(1, value); } }
        public float ScaleZ { get { Use("ScaleZ"); return scale.Target[2]; } set { Use("ScaleZ"); scale.Write(2, value); } }

        public Rotation Orientation
        {
            get { Use("Orientation"); var o = orientation.Target; return new Rotation(o[0], o[1], o[2], o[3]); }
            set { Use("Orientation"); orientation.Write(-1, new[] { value.x, value.y, value.z, value.w }); }
        }

        public float Opacity { get { Use("Opacity"); return color.Target[3]; } set { Use("Opacity"); color.Write(3, value); } }

        public bool Visibility { get { Use("Visibility"); return visible; } }
        public void Show() { Use("Show"); visible = true; }
        public void Hide() { Use("Hide"); visible = false; }

        public ClippingModeType ClippingMode { get { Use("ClippingMode"); return clipping; } set { Use("ClippingMode"); clipping = value; } }

        public string Name { get { Use("Name"); return name; } set { Use("Name"); name = value ?? ""; } }

        /// <summary>NUI keeps the background as a color visual; a view without one reads back transparent black.</summary>
        public Color BackgroundColor
        {
            get { Use("BackgroundColor"); return background == null ? new Color(0, 0, 0, 0) : new Color(background.R, background.G, background.B, background.A); }
            set { Use("BackgroundColor"); background = value == null ? null : new Color(value.R, value.G, value.B, value.A); backgroundImage = ""; backgroundMap = null; }
        }

        public string BackgroundImage
        {
            get { Use("BackgroundImage"); return backgroundImage; }
            set { Use("BackgroundImage"); backgroundImage = value ?? ""; background = null; backgroundMap = null; if (backgroundImage.Length > 0) Work.Pictures++; }
        }

        /// <summary>The background visual as a property map (a gradient …); reads back a copy, an empty map when none.</summary>
        public PropertyMap Background
        {
            get { Use("Background"); return backgroundMap == null ? new PropertyMap() : new PropertyMap(backgroundMap); }
            set { Use("Background"); backgroundMap = value == null ? null : new PropertyMap(value); background = null; backgroundImage = ""; if (OnWindow) Stage.MarkDirty(); }
        }

        // ---- renderers ----------------------------------------------------------------------------------------------

        /// <summary>DALi's renderers of the view: an image view's picture adds one once it is loaded (<see cref="ImageView"/>).</summary>
        internal readonly List<Renderer.State> renderers = new List<Renderer.State>();

        public uint RendererCount { get { Use("RendererCount"); return (uint)renderers.Count; } }

        /// <summary>
        /// API 5's answer: null, as NUI wraps only renderers it made itself and a picture's renderer is its image visual's
        /// (TizenFX API5 View.GetRendererAt asks its registry; API 6 and later wrap it anew). Navi takes API 5's internal way
        /// then (src/Navi/Ui/Renderers.cs: <see cref="getCPtr"/>, <see cref="NDalicPINVOKE.Actor_GetRendererAt"/>, the
        /// renderer's handle constructor), so the preview runs the Q60R's path.
        /// </summary>
        public Renderer GetRendererAt(uint index) { Use("GetRendererAt"); return null; }

        /// <summary>API 5's internal handle of the view (the native call below finds the view through its wrapper).</summary>
        internal static HandleRef getCPtr(View obj) => new HandleRef(obj, IntPtr.Zero);

        /// <summary>The native side of <see cref="NDalicPINVOKE.Actor_GetRendererAt"/>: a handle to renderer [index]'s state, or zero.</summary>
        internal IntPtr NativeRendererAt(uint index)
        {
            Use("GetRendererAt");
            return index < renderers.Count ? GCHandle.ToIntPtr(GCHandle.Alloc(renderers[(int)index])) : IntPtr.Zero;
        }

        // ---- natural size -------------------------------------------------------------------------------------------

        /// <summary>The size the view would like (a plain view none; labels their text, images their picture).</summary>
        internal virtual (float w, float h) NaturalSizeOf() => (0f, 0f);

        public Vector3 NaturalSize { get { Use("NaturalSize"); var n = NaturalSizeOf(); return new Vector3(n.w, n.h, 0f); } }

        public Size2D NaturalSize2D { get { Use("NaturalSize2D"); var n = NaturalSizeOf(); return new Size2D((int)n.w, (int)n.h); } }

        public float GetHeightForWidth(float width) { Use("GetHeightForWidth"); return HeightForWidthOf(width); }

        public float GetWidthForHeight(float height) { Use("GetWidthForHeight"); var n = NaturalSizeOf(); return n.h > 0 ? n.w * height / n.h : n.w; }

        /// <summary>DALi keeps the aspect of the natural size; a label wraps its text instead.</summary>
        internal virtual float HeightForWidthOf(float width) { var n = NaturalSizeOf(); return n.w > 0 ? n.h * width / n.w : n.h; }

        // ---- indexed properties -------------------------------------------------------------------------------------

        internal override int GetPropertyIndexCore(string n) => PropertyIndex.ByName.TryGetValue(n ?? "", out var i) ? i : -1;

        internal override void SetPropertyCore(int index, PropertyValue value)
        {
            Use("SetProperty");
            var a = PropertyIndex.Animatable(index);
            if (a != null)
            {
                var (kind, comp, type) = a.Value;
                if (value.type != type) throw new ArgumentException($"DALi: property {index} expects {type}, got {value.type}");
                var v = type == PropertyType.Float ? new[] { (float)value.v } : value.Vector;
                if (kind == PropKind.Size)
                {
                    if (comp <= 0) fixedWidth = true;
                    if (comp < 0 || comp == 1) fixedHeight = true;
                }
                Prop(kind).Write(comp, v);
                if (kind == PropKind.Size) SizeChanged();
                return;
            }
            switch (index)
            {
                case PropertyIndex.Visible: if (value.Get(out bool b)) visible = b; return;
                case PropertyIndex.ClippingMode: if (value.Get(out int c)) clipping = (ClippingModeType)c; return;
                case PropertyIndex.Name: if (value.Get(out string s)) name = s; return;
                case PropertyIndex.SiblingOrder: if (value.Get(out int o)) SiblingOrder = o; return;
            }
            base.SetPropertyCore(index, value);
        }

        internal override PropertyValue GetPropertyCore(int index)
        {
            Use("GetProperty");
            var a = PropertyIndex.Animatable(index);
            if (a != null)
            {
                var (kind, comp, type) = a.Value;
                var t = Prop(kind).Target;
                if (comp >= 0) return new PropertyValue(t[comp]);
                return new PropertyValue(type, t.Clone());
            }
            switch (index)
            {
                case PropertyIndex.Visible: return new PropertyValue(visible);
                case PropertyIndex.ClippingMode: return new PropertyValue((int)clipping);
                case PropertyIndex.Name: return new PropertyValue(name);
                case PropertyIndex.SiblingOrder: return new PropertyValue(SiblingOrder);
            }
            return base.GetPropertyCore(index);
        }
    }
}
