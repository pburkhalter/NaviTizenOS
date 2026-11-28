using System;
using System.Collections.Generic;
using Navi.Preview;
using Tizen.NUI.BaseComponents;

namespace Tizen.NUI
{
    public delegate R EventHandlerWithReturnType<T, U, R>(T source, U e);

    /// <summary>
    /// A handle to a DALi object. Equality is NUI's: the same object, and a handle whose object is gone (disposed)
    /// equals null. Dispose ends the object; the finalizer does it on the UI thread later (NUI's dispose queue).
    /// </summary>
    public class BaseHandle : IDisposable
    {
        protected bool disposed;

        public BaseHandle() { }

        ~BaseHandle() { Dispose(DisposeTypes.Implicit); }

        internal bool IsDisposedInternal => disposed;

        public bool HasBody() => !disposed;

        public void Dispose()
        {
            Dispose(DisposeTypes.Explicit);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(DisposeTypes type) { disposed = true; }

        public bool IsEqual(BaseHandle rhs) => ReferenceEquals(this, rhs) && !disposed;

        public static bool operator ==(BaseHandle x, BaseHandle y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (!ReferenceEquals(x, null) && !ReferenceEquals(y, null)) return x.IsEqual(y);
            if (ReferenceEquals(x, null)) return !y.HasBody();
            return !x.HasBody();
        }

        public static bool operator !=(BaseHandle x, BaseHandle y) => !(x == y);

        public override bool Equals(object o) => ReferenceEquals(this, o);
        public override int GetHashCode() => global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        public string GetTypeName() => GetType().Name;
    }

    /// <summary>
    /// A handle with indexed properties (DALi's Handle): views implement them. RegisterProperty adds a custom property
    /// (index from DALi's PROPERTY_CUSTOM_START_INDEX on, found by its name, animatable when it is a number or vector;
    /// on the TV each one is also a uniform of the object's shaders under the same name).
    /// </summary>
    public class Animatable : BaseHandle
    {
        public Animatable() { }

        /// <summary>DALi's Property::PROPERTY_CUSTOM_START_INDEX.</summary>
        internal const int CustomStart = 50000000;
        Dictionary<string, int> customNames;
        Dictionary<int, (Prop prop, PropertyType type)> custom;

        internal virtual int GetPropertyIndexCore(string name) => -1;

        /// <summary>DALi's index for a property name ("positionX"), -1 (Property::INVALID_INDEX) when there is none.</summary>
        public int GetPropertyIndex(string name) =>
            customNames != null && name != null && customNames.TryGetValue(name, out var i) ? i : GetPropertyIndexCore(name);

        public string GetPropertyName(int index)
        {
            if (custom != null && custom.ContainsKey(index)) foreach (var kv in customNames) if (kv.Value == index) return kv.Key;
            foreach (var kv in PropertyIndex.ByName) if (kv.Value == index) return kv.Key;
            return "";
        }

        public bool IsPropertyAnimatable(int index) => (custom != null && custom.ContainsKey(index)) || PropertyIndex.Animatable(index) != null;
        public bool IsPropertyWritable(int index) => GetPropertyName(index).Length > 0;

        /// <summary>A custom property (DALi: an existing name only takes the new value); its index.</summary>
        public int RegisterProperty(string name, PropertyValue propertyValue)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("DALi: a custom property needs a name");
            var v = Floats(propertyValue) ?? throw new ArgumentException("preview: only number and vector custom properties are modelled");
            if (customNames == null) { customNames = new Dictionary<string, int>(); custom = new Dictionary<int, (Prop, PropertyType)>(); }
            if (customNames.TryGetValue(name, out var index)) { SetProperty(index, propertyValue); return index; }
            index = CustomStart + customNames.Count;
            customNames[name] = index;
            custom[index] = (new Prop(v), propertyValue.type == PropertyType.Integer ? PropertyType.Float : propertyValue.type);
            return index;
        }

        static float[] Floats(PropertyValue p)
        {
            switch (p.type)
            {
                case PropertyType.Float: return new[] { (float)p.v };
                case PropertyType.Integer: return new[] { (float)(int)p.v };
                case PropertyType.Vector2: case PropertyType.Vector3: case PropertyType.Vector4: return (float[])p.Vector.Clone();
                default: return null;
            }
        }

        /// <summary>The custom property behind [index] (animations write it like a built-in one), or null.</summary>
        internal (Prop prop, PropertyType type)? Custom(int index) =>
            custom != null && custom.TryGetValue(index, out var c) ? c : ((Prop, PropertyType)?)null;

        public void SetProperty(int index, PropertyValue propertyValue)
        {
            var c = Custom(index);
            if (c == null) { SetPropertyCore(index, propertyValue); return; }
            var v = Floats(propertyValue);
            if (v == null || v.Length != c.Value.prop.Target.Length) throw new ArgumentException($"DALi: property {index} expects {c.Value.type}, got {propertyValue.type}");
            c.Value.prop.Write(-1, v);
        }

        public PropertyValue GetProperty(int index)
        {
            var c = Custom(index);
            if (c == null) return GetPropertyCore(index);
            var t = c.Value.prop.Target;
            return c.Value.type == PropertyType.Float ? new PropertyValue(t[0]) : new PropertyValue(c.Value.type, t.Clone());
        }

        internal virtual void SetPropertyCore(int index, PropertyValue value) => Host.NoteOnce("set" + index, $"SetProperty({index}) on {GetType().Name} is not modelled");
        internal virtual PropertyValue GetPropertyCore(int index) => new PropertyValue();
    }

    /// <summary>What holds views: a view or a layer.</summary>
    public abstract class Container : Animatable
    {
        internal readonly List<View> ChildList = new List<View>();

        public abstract void Add(View view);
        public abstract void Remove(View view);
        public abstract View GetChildAt(uint index);
        public abstract Container GetParent();
        public abstract uint GetChildCount();

        public List<View> Children => ChildList;
        public uint ChildCount => GetChildCount();
        public Container Parent => GetParent();

        /// <summary>On the window (connected): the views below take part in size negotiation and draw.</summary>
        internal virtual bool OnWindow => false;

        /// <summary>Takes [v] out without the checks of Remove (a disposed view leaves its parent).</summary>
        internal void RemoveChild(View v)
        {
            if (!ChildList.Remove(v)) return;
            v.parent = null;
            if (OnWindow) v.Disconnect();
        }
    }
}
