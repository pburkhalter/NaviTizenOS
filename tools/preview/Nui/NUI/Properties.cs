using System;
using System.Collections.Generic;

namespace Tizen.NUI
{
    /// <summary>
    /// A DALi Property::Value: one value of one type. Stores a copy (a map or vector given to it can change later
    /// without changing the value, as in DALi); the typed Get(…) fill the caller's object and say whether the type fits.
    /// </summary>
    public class PropertyValue : IDisposable
    {
        internal readonly object v;
        internal readonly PropertyType type;

        public PropertyValue() { type = PropertyType.None; }
        public PropertyValue(bool value) { v = value; type = PropertyType.Boolean; }
        public PropertyValue(int value) { v = value; type = PropertyType.Integer; }
        public PropertyValue(float value) { v = value; type = PropertyType.Float; }
        public PropertyValue(string value) { v = value ?? ""; type = PropertyType.String; }
        public PropertyValue(Vector2 value) { v = new[] { value.X, value.Y }; type = PropertyType.Vector2; }
        public PropertyValue(Vector3 value) { v = new[] { value.X, value.Y, value.Z }; type = PropertyType.Vector3; }
        public PropertyValue(Vector4 value) { v = new[] { value.X, value.Y, value.Z, value.W }; type = PropertyType.Vector4; }
        public PropertyValue(Position value) { v = new[] { value.X, value.Y, value.Z }; type = PropertyType.Vector3; }
        public PropertyValue(Position2D value) { v = new[] { (float)value.X, value.Y }; type = PropertyType.Vector2; }
        public PropertyValue(Size2D value) { v = new[] { (float)value.Width, value.Height }; type = PropertyType.Vector2; }
        public PropertyValue(Color value) { v = new[] { value.R, value.G, value.B, value.A }; type = PropertyType.Vector4; }
        public PropertyValue(Rotation value) { v = new[] { value.x, value.y, value.z, value.w }; type = PropertyType.Rotation; }
        public PropertyValue(PropertyMap value) { v = new PropertyMap(value); type = PropertyType.Map; }
        public PropertyValue(PropertyArray value) { v = new PropertyArray(value); type = PropertyType.Array; }
        public PropertyValue(PropertyType type) { this.type = type; v = Default(type); }
        public PropertyValue(PropertyValue value)
        {
            type = value.type;
            v = value.v is PropertyMap m ? new PropertyMap(m) : value.v is PropertyArray a ? new PropertyArray(a) : value.v is float[] f ? (float[])f.Clone() : value.v;
        }

        internal PropertyValue(PropertyType type, object v) { this.type = type; this.v = v; }

        static object Default(PropertyType t)
        {
            switch (t)
            {
                case PropertyType.Boolean: return false;
                case PropertyType.Float: return 0f;
                case PropertyType.Integer: return 0;
                case PropertyType.String: return "";
                case PropertyType.Vector2: return new float[2];
                case PropertyType.Vector3: return new float[3];
                case PropertyType.Vector4: return new float[4];
                case PropertyType.Rotation: return new float[] { 0, 0, 0, 1 };
                case PropertyType.Map: return new PropertyMap();
                default: return null;
            }
        }

        public new PropertyType GetType() => type;

        public bool Get(out bool value) { if (v is bool b) { value = b; return true; } value = false; return false; }

        public bool Get(out int value)
        {
            if (v is int i) { value = i; return true; }
            if (v is float f) { value = (int)f; return true; }
            if (v is bool b) { value = b ? 1 : 0; return true; }
            value = 0;
            return false;
        }

        public bool Get(out float value)
        {
            if (v is float f) { value = f; return true; }
            if (v is int i) { value = i; return true; }
            if (v is bool b) { value = b ? 1 : 0; return true; }
            value = 0;
            return false;
        }

        public bool Get(out string value) { if (v is string s) { value = s; return true; } value = null; return false; }

        float[] Floats(int n) => v is float[] f && f.Length >= n && (type == PropertyType.Vector2 || type == PropertyType.Vector3 || type == PropertyType.Vector4) ? f : null;

        public bool Get(Vector2 value) { var f = Floats(2); if (f == null) return false; value.X = f[0]; value.Y = f[1]; return true; }
        public bool Get(Vector3 value) { var f = Floats(3); if (f == null) return false; value.X = f[0]; value.Y = f[1]; value.Z = f[2]; return true; }
        public bool Get(Vector4 value) { var f = Floats(4); if (f == null) return false; value.X = f[0]; value.Y = f[1]; value.Z = f[2]; value.W = f[3]; return true; }
        public bool Get(Position value) { var f = Floats(3); if (f == null) return false; value.X = f[0]; value.Y = f[1]; value.Z = f[2]; return true; }
        public bool Get(Position2D value) { var f = Floats(2); if (f == null) return false; value.X = (int)f[0]; value.Y = (int)f[1]; return true; }
        public bool Get(Size2D value) { var f = Floats(2); if (f == null) return false; value.Width = (int)f[0]; value.Height = (int)f[1]; return true; }
        public bool Get(Size value) { var f = Floats(3); if (f == null) return false; value.Width = f[0]; value.Height = f[1]; value.Depth = f[2]; return true; }
        public bool Get(Color value) { var f = Floats(4); if (f == null) return false; value.R = f[0]; value.G = f[1]; value.B = f[2]; value.A = f[3]; return true; }

        public bool Get(Rotation value)
        {
            if (type != PropertyType.Rotation || !(v is float[] f)) return false;
            value.x = f[0]; value.y = f[1]; value.z = f[2]; value.w = f[3];
            return true;
        }

        public bool Get(PropertyArray value)
        {
            if (!(v is PropertyArray a)) return false;
            value.Clear();
            for (uint i = 0; i < a.Count(); i++) value.PushBack(a.GetElementAt(i));
            return true;
        }

        public bool Get(PropertyMap value)
        {
            if (!(v is PropertyMap m)) return false;
            value.Clear();
            value.Merge(m);
            return true;
        }

        /// <summary>NUI's conversion of an AnimateTo destination (a float, a Vector3, a Color …).</summary>
        public static PropertyValue CreateFromObject(object obj)
        {
            switch (obj)
            {
                case null: return new PropertyValue();
                case PropertyValue p: return new PropertyValue(p);
                case bool b: return new PropertyValue(b);
                case int i: return new PropertyValue(i);
                case float f: return new PropertyValue(f);
                case string s: return new PropertyValue(s);
                case Vector2 v2: return new PropertyValue(v2);
                case Vector3 v3: return new PropertyValue(v3);
                case Vector4 v4: return new PropertyValue(v4);
                case Position p3: return new PropertyValue(p3);
                case Position2D p2: return new PropertyValue(p2);
                case Size2D s2: return new PropertyValue(s2);
                case Size s3: return new PropertyValue(new Vector3(s3.Width, s3.Height, s3.Depth));
                case Color c: return new PropertyValue(c);
                case Rotation r: return new PropertyValue(r);
                case PropertyMap m: return new PropertyValue(m);
                default: throw new ArgumentException("preview: no PropertyValue for " + obj.GetType().Name);
            }
        }

        internal float[] Vector => v as float[];

        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>A DALi Property::Array: values in order (gradient stops and colours); copies what it is given.</summary>
    public class PropertyArray : IDisposable
    {
        readonly List<PropertyValue> items = new List<PropertyValue>();

        public PropertyArray() { }
        internal PropertyArray(PropertyArray other) { foreach (var it in other.items) items.Add(new PropertyValue(it)); }

        public PropertyArray Add(PropertyValue value) { PushBack(value); return this; }
        public void PushBack(PropertyValue value) => items.Add(new PropertyValue(value));
        public uint Count() => (uint)items.Count;
        public uint Size() => (uint)items.Count;
        public bool Empty() => items.Count == 0;
        public void Clear() => items.Clear();
        public PropertyValue GetElementAt(uint index) => new PropertyValue(items[(int)index]);
        public PropertyValue this[uint index] => GetElementAt(index);

        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>
    /// A DALi Property::Map: keys are indexes or strings, in insertion order. Add and Insert append without looking for
    /// the key (Find returns the first one), Merge overwrites what the other map has, as in DALi.
    /// </summary>
    public class PropertyMap : IDisposable
    {
        readonly List<(int index, string name, PropertyValue value)> items = new List<(int, string, PropertyValue)>();

        public PropertyMap() { }
        public PropertyMap(PropertyMap other)
        {
            if (other != null) foreach (var it in other.items) items.Add((it.index, it.name, new PropertyValue(it.value)));
        }

        public PropertyMap Add(int key, PropertyValue value) { Insert(key, value); return this; }
        public PropertyMap Add(string key, PropertyValue value) { Insert(key, value); return this; }
        public void Insert(int key, PropertyValue value) => items.Add((key, null, new PropertyValue(value)));
        public void Insert(string key, PropertyValue value) => items.Add((-1, key, new PropertyValue(value)));

        public uint Count() => (uint)items.Count;
        public bool Empty() => items.Count == 0;
        public void Clear() => items.Clear();

        public void Merge(PropertyMap from)
        {
            foreach (var it in from.items)
            {
                int i = items.FindIndex(x => it.name != null ? x.name == it.name : x.name == null && x.index == it.index);
                var copy = (it.index, it.name, new PropertyValue(it.value));
                if (i >= 0) items[i] = copy; else items.Add(copy);
            }
        }

        /// <summary>A copy of the value under [key], or null.</summary>
        public PropertyValue Find(int key)
        {
            foreach (var it in items) if (it.name == null && it.index == key) return new PropertyValue(it.value);
            return null;
        }

        /// <summary>The value under the index [key] or else under the string [stringKey], or null.</summary>
        public PropertyValue Find(int key, string stringKey)
        {
            var hit = Find(key);
            if (hit != null) return hit;
            foreach (var it in items) if (it.name == stringKey) return new PropertyValue(it.value);
            return null;
        }

        public PropertyValue this[int key] => Find(key);

        public PropertyValue this[string key]
        {
            get
            {
                foreach (var it in items) if (it.name == key) return new PropertyValue(it.value);
                return null;
            }
        }

        public PropertyValue GetValue(uint position) => new PropertyValue(items[(int)position].value);

        internal IEnumerable<(int index, string name, PropertyValue value)> Items => items;

        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }
}
