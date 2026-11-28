using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace SurfaceCheck
{
    /// <summary>
    /// Compares the preview's Tizen stand-in with TizenFX API 5.
    ///   SurfaceCheck &lt;stub.dll&gt; &lt;api5-ref-dir&gt;          every public/protected type and member of the stub in a
    ///                                                    Tizen.* namespace must exist in API 5 with the same kind,
    ///                                                    base type, signature, static/virtual and accessors
    ///   SurfaceCheck dump &lt;api5-ref-dir&gt; &lt;type&gt;…         the real members of those types (for writing stubs)
    ///   SurfaceCheck uses &lt;app.dll&gt;                       the Tizen members an assembly built for the TV references
    /// Types are matched by full name, members by name and decoded signature; members a type inherits count (the
    /// stub may declare an override where API 5 only has the base declaration). Exit code 1 on any difference.
    /// </summary>
    static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "dump") return Dump(args[1], args.Skip(2));
            if (args.Length == 2 && args[0] == "uses") return Uses(args[1]);
            if (args.Length != 2) { Console.Error.WriteLine("usage: SurfaceCheck <stub.dll> <api5-ref-dir> | dump <api5-ref-dir> <type>… | uses <app.dll>"); return 2; }
            return Check(args[0], args[1]);
        }

        static int Dump(string refDir, IEnumerable<string> names)
        {
            var real = Surface.LoadDir(refDir);
            foreach (var n in names)
            {
                var hits = real.Types.Values.Where(t => t.Name == n || t.Name.EndsWith("." + n) || t.Name.EndsWith("+" + n)).ToList();
                if (hits.Count == 0) { Console.WriteLine($"// {n}: not in API 5"); continue; }
                foreach (var t in hits)
                {
                    Console.WriteLine($"// {t.Assembly}: {t.Header}" + (t.BaseType != null && t.BaseType != "System.Object" ? " : " + t.BaseType : ""));
                    foreach (var m in t.Members.OrderBy(m => m)) Console.WriteLine("    " + m);
                }
            }
            return 0;
        }

        /// <summary>Every Tizen type and member the assembly references (its TypeRef and MemberRef tables).</summary>
        static int Uses(string file)
        {
            using (var fs = File.OpenRead(file))
            using (var pe = new PEReader(fs))
            {
                var md = pe.GetMetadataReader();
                var sig = new Sig(md);
                var lines = new SortedSet<string>();
                foreach (var h in md.TypeReferences)
                {
                    var n = sig.TypeOf(h);
                    if (n.StartsWith("Tizen")) lines.Add(n);
                }
                foreach (var h in md.MemberReferences)
                {
                    var m = md.GetMemberReference(h);
                    var parent = m.Parent.Kind == HandleKind.TypeReference || m.Parent.Kind == HandleKind.TypeSpecification ? sig.TypeOf((EntityHandle)m.Parent) : "";
                    if (!parent.StartsWith("Tizen")) continue;
                    string what = m.GetKind() == MemberReferenceKind.Method
                        ? md.GetString(m.Name) + "(" + string.Join(", ", m.DecodeMethodSignature(sig, null).ParameterTypes) + ") : " + m.DecodeMethodSignature(sig, null).ReturnType
                        : md.GetString(m.Name) + " : " + m.DecodeFieldSignature(sig, null);
                    lines.Add(parent + " :: " + what);
                }
                foreach (var l in lines) Console.WriteLine(l);
            }
            return 0;
        }

        static int Check(string stubPath, string refDir)
        {
            var real = Surface.LoadDir(refDir);
            var stub = Surface.Load(stubPath);
            int problems = 0, types = 0, members = 0;
            void Problem(string s) { problems++; Console.WriteLine("  " + s); }
            foreach (var t in stub.Types.Values.Where(t => t.Name.StartsWith("Tizen.") || t.Name == "Tizen").OrderBy(t => t.Name))
            {
                types++;
                if (!real.Types.TryGetValue(t.Name, out var r)) { Problem($"{t.Name}: type not in API 5"); continue; }
                if (t.Header != r.Header) Problem($"{t.Name}: declared as `{t.Header}`, API 5 has `{r.Header}`");
                // The stub may leave out intermediate base classes the app never names (Tizen.NUI.Binding.Element), never
                // add one: its base must be API 5's base or one of that base's ancestors.
                if (t.BaseType != r.BaseType && t.BaseType != "System.Object" && !real.Chain(r).Skip(1).Any(x => x.Name == t.BaseType))
                    Problem($"{t.Name}: derives from {t.BaseType}, API 5 from {r.BaseType}");
                foreach (var i in t.Interfaces) if (!real.AllInterfaces(r).Contains(i)) Problem($"{t.Name}: implements {i}, API 5 does not");
                foreach (var m in t.Members)
                {
                    members++;
                    if (!real.Has(r, m)) Problem($"{t.Name}: `{m}` not in API 5" + Near(real, r, m));
                }
            }
            Console.WriteLine(problems == 0
                ? $"surface: {types} types, {members} members, all in TizenFX API 5"
                : $"surface: {problems} difference(s) from TizenFX API 5 in {types} types");
            return problems == 0 ? 0 : 1;
        }

        /// <summary>A hint: the API 5 members with the same name (another signature, or a getter only).</summary>
        static string Near(Surface real, TypeShape r, string member)
        {
            string name = Surface.MemberName(member);
            var same = real.Chain(r).SelectMany(t => t.Members).Where(x => Surface.MemberName(x) == name).Distinct().ToList();
            return same.Count == 0 ? "" : "; API 5: " + string.Join(" | ", same);
        }
    }

    sealed class TypeShape
    {
        public string Name, Assembly, Header, BaseType;
        public readonly List<string> Interfaces = new List<string>();
        public readonly HashSet<string> Members = new HashSet<string>();
    }

    /// <summary>The visible surface of a set of assemblies: types by full name with their member keys.</summary>
    sealed class Surface
    {
        public readonly Dictionary<string, TypeShape> Types = new Dictionary<string, TypeShape>();

        /// <summary>System.Object's own members count as present on every class.</summary>
        static readonly string[] ObjectMembers =
        {
            "method virtual Finalize() : System.Void", "method virtual ToString() : System.String",
            "method virtual Equals(System.Object) : System.Boolean", "method virtual GetHashCode() : System.Int32",
            "method MemberwiseClone() : System.Object", "method GetType() : System.Type",
        };

        public static Surface LoadDir(string dir)
        {
            var s = new Surface();
            foreach (var f in Directory.GetFiles(dir, "*.dll")) s.Add(f);
            return s;
        }

        public static Surface Load(string file)
        {
            var s = new Surface();
            s.Add(file);
            return s;
        }

        public IEnumerable<TypeShape> Chain(TypeShape t)
        {
            for (var x = t; x != null; x = x.BaseType != null && Types.TryGetValue(x.BaseType, out var b) ? b : null) yield return x;
        }

        public HashSet<string> AllInterfaces(TypeShape t) => new HashSet<string>(Chain(t).SelectMany(x => x.Interfaces));

        public bool Has(TypeShape t, string member)
        {
            if (Chain(t).Any(x => x.Members.Contains(member))) return true;
            if (ObjectMembers.Contains(member)) return true;
            // An override in the stub of an abstract method of API 5.
            return member.StartsWith("method virtual ") && Chain(t).Any(x => x.Members.Contains("method abstract " + member.Substring(15)));
        }

        public static string MemberName(string key)
        {
            var parts = key.Split(' ');
            var word = parts.Skip(1).First(p => p != "static" && p != "virtual" && p != "abstract" && p != "const");
            int cut = word.IndexOfAny(new[] { '(', '<' });
            return cut >= 0 ? word.Substring(0, cut) : word;
        }

        void Add(string file)
        {
            using (var fs = File.OpenRead(file))
            using (var pe = new PEReader(fs))
            {
                if (!pe.HasMetadata) return;
                var md = pe.GetMetadataReader();
                string asm = md.GetString(md.GetAssemblyDefinition().Name);
                var sig = new Sig(md);
                foreach (var h in md.TypeDefinitions)
                {
                    var td = md.GetTypeDefinition(h);
                    if (!Visible(md, td)) continue;
                    var shape = Shape(md, sig, h, td, asm);
                    if (!Types.ContainsKey(shape.Name)) Types[shape.Name] = shape;
                }
            }
        }

        /// <summary>Public, and every enclosing type public too (nested types can be public in an internal one).</summary>
        static bool Visible(MetadataReader md, TypeDefinition td)
        {
            var vis = td.Attributes & TypeAttributes.VisibilityMask;
            if (vis == TypeAttributes.Public) return true;
            if (vis == TypeAttributes.NestedPublic || vis == TypeAttributes.NestedFamily || vis == TypeAttributes.NestedFamORAssem)
                return Visible(md, md.GetTypeDefinition(td.GetDeclaringType()));
            return false;
        }

        public static string FullName(MetadataReader md, TypeDefinitionHandle h)
        {
            var td = md.GetTypeDefinition(h);
            var name = md.GetString(td.Name);
            if (td.IsNested) return FullName(md, td.GetDeclaringType()) + "+" + name;
            var ns = md.GetString(td.Namespace);
            return ns.Length > 0 ? ns + "." + name : name;
        }

        static TypeShape Shape(MetadataReader md, Sig sig, TypeDefinitionHandle h, TypeDefinition td, string asm)
        {
            var t = new TypeShape { Name = FullName(md, h), Assembly = asm };
            string baseType = td.BaseType.IsNil ? null : sig.TypeOf(td.BaseType);
            t.BaseType = baseType;
            string kind = (td.Attributes & TypeAttributes.Interface) != 0 ? "interface"
                : baseType == "System.Enum" ? "enum"
                : baseType == "System.ValueType" ? "struct"
                : baseType == "System.MulticastDelegate" ? "delegate"
                : "class";
            bool isAbstract = (td.Attributes & TypeAttributes.Abstract) != 0, isSealed = (td.Attributes & TypeAttributes.Sealed) != 0;
            string mods = kind == "class" ? (isAbstract && isSealed ? "static " : isAbstract ? "abstract " : isSealed ? "sealed " : "") : "";
            t.Header = mods + kind + " " + t.Name;
            foreach (var ih in td.GetInterfaceImplementations()) t.Interfaces.Add(sig.TypeOf(md.GetInterfaceImplementation(ih).Interface));

            foreach (var fh in td.GetFields())
            {
                var f = md.GetFieldDefinition(fh);
                if (!VisibleMember((MethodAttributes)(f.Attributes & FieldAttributes.FieldAccessMask))) continue;
                var name = md.GetString(f.Name);
                if (kind == "enum")
                {
                    if ((f.Attributes & FieldAttributes.Static) == 0) continue; // value__
                    t.Members.Add("enum " + name + " = " + Constant(md, f.GetDefaultValue()));
                    continue;
                }
                string type = f.DecodeSignature(sig, null);
                bool lit = (f.Attributes & FieldAttributes.Literal) != 0, st = (f.Attributes & FieldAttributes.Static) != 0;
                t.Members.Add("field " + (lit ? "const " : st ? "static " : "") + name + " : " + type);
            }
            foreach (var mh in td.GetMethods())
            {
                var m = md.GetMethodDefinition(mh);
                if (!VisibleMember(m.Attributes & MethodAttributes.MemberAccessMask)) continue;
                var ms = m.DecodeSignature(sig, null);
                var name = md.GetString(m.Name);
                int arity = m.GetGenericParameters().Count;
                bool st = (m.Attributes & MethodAttributes.Static) != 0;
                bool virt = (m.Attributes & MethodAttributes.Virtual) != 0 && (m.Attributes & MethodAttributes.Final) == 0 && kind != "interface";
                bool abs = (m.Attributes & MethodAttributes.Abstract) != 0 && kind != "interface";
                t.Members.Add("method " + (st ? "static " : "") + (abs ? "abstract " : virt ? "virtual " : "") + name +
                    (arity > 0 ? "<" + arity + ">" : "") + "(" + string.Join(", ", ms.ParameterTypes) + ") : " + ms.ReturnType);
            }
            foreach (var ph in td.GetProperties())
            {
                var p = md.GetPropertyDefinition(ph);
                var acc = p.GetAccessors();
                bool get = !acc.Getter.IsNil && VisibleMember(md.GetMethodDefinition(acc.Getter).Attributes & MethodAttributes.MemberAccessMask);
                bool set = !acc.Setter.IsNil && VisibleMember(md.GetMethodDefinition(acc.Setter).Attributes & MethodAttributes.MemberAccessMask);
                if (!get && !set) continue;
                var ps = p.DecodeSignature(sig, null);
                var idx = ps.ParameterTypes.Length > 0 ? "[" + string.Join(", ", ps.ParameterTypes) + "]" : "";
                // Accessors are listed as methods; the property itself only by name and type.
                t.Members.Add("property " + md.GetString(p.Name) + idx + " : " + ps.ReturnType);
            }
            foreach (var eh in td.GetEvents())
            {
                var e = md.GetEventDefinition(eh);
                var acc = e.GetAccessors();
                if (acc.Adder.IsNil || !VisibleMember(md.GetMethodDefinition(acc.Adder).Attributes & MethodAttributes.MemberAccessMask)) continue;
                t.Members.Add("event " + md.GetString(e.Name) + " : " + sig.TypeOf(e.Type));
            }
            foreach (var nh in td.GetNestedTypes())
            {
                var n = md.GetTypeDefinition(nh);
                var vis = n.Attributes & TypeAttributes.VisibilityMask;
                if (vis == TypeAttributes.NestedPublic || vis == TypeAttributes.NestedFamily || vis == TypeAttributes.NestedFamORAssem)
                    t.Members.Add("nested " + md.GetString(n.Name));
            }
            return t;
        }

        static bool VisibleMember(MethodAttributes access) =>
            access == MethodAttributes.Public || access == MethodAttributes.Family || access == MethodAttributes.FamORAssem;

        static string Constant(MetadataReader md, ConstantHandle h)
        {
            if (h.IsNil) return "?";
            var c = md.GetConstant(h);
            var b = md.GetBlobReader(c.Value);
            switch (c.TypeCode)
            {
                case ConstantTypeCode.Int32: return b.ReadInt32().ToString();
                case ConstantTypeCode.UInt32: return b.ReadUInt32().ToString();
                case ConstantTypeCode.Int64: return b.ReadInt64().ToString();
                case ConstantTypeCode.UInt64: return b.ReadUInt64().ToString();
                case ConstantTypeCode.Int16: return b.ReadInt16().ToString();
                case ConstantTypeCode.UInt16: return b.ReadUInt16().ToString();
                case ConstantTypeCode.Byte: return b.ReadByte().ToString();
                case ConstantTypeCode.SByte: return b.ReadSByte().ToString();
                default: return c.TypeCode.ToString();
            }
        }
    }

    /// <summary>Decodes signatures into readable type names ("System.Collections.Generic.List`1&lt;System.String&gt;").</summary>
    sealed class Sig : ISignatureTypeProvider<string, object>
    {
        readonly MetadataReader md;
        public Sig(MetadataReader md) { this.md = md; }

        public string TypeOf(EntityHandle h)
        {
            switch (h.Kind)
            {
                case HandleKind.TypeDefinition: return Surface.FullName(md, (TypeDefinitionHandle)h);
                case HandleKind.TypeReference: return Ref((TypeReferenceHandle)h);
                case HandleKind.TypeSpecification: return md.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(this, null);
                default: return h.Kind.ToString();
            }
        }

        string Ref(TypeReferenceHandle h)
        {
            var tr = md.GetTypeReference(h);
            var name = md.GetString(tr.Name);
            if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return Ref((TypeReferenceHandle)tr.ResolutionScope) + "+" + name;
            var ns = md.GetString(tr.Namespace);
            return ns.Length > 0 ? ns + "." + name : name;
        }

        public string GetPrimitiveType(PrimitiveTypeCode c) => "System." + (c == PrimitiveTypeCode.IntPtr ? "IntPtr" : c == PrimitiveTypeCode.UIntPtr ? "UIntPtr" : c.ToString());
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte kind) => Surface.FullName(r, h);
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte kind) => Ref(h);
        public string GetTypeFromSpecification(MetadataReader r, object ctx, TypeSpecificationHandle h, byte kind) => r.GetTypeSpecification(h).DecodeSignature(this, ctx);
        public string GetSZArrayType(string e) => e + "[]";
        public string GetArrayType(string e, ArrayShape s) => e + "[" + new string(',', s.Rank - 1) + "]";
        public string GetByReferenceType(string e) => e + "&";
        public string GetPointerType(string e) => e + "*";
        public string GetPinnedType(string e) => e;
        public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
        public string GetGenericTypeParameter(object ctx, int i) => "!" + i;
        public string GetGenericMethodParameter(object ctx, int i) => "!!" + i;
        public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
        public string GetModifiedType(string mod, string unmod, bool required) => unmod;
    }
}
