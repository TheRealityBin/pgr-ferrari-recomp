// GLSL ES 1.00 (NVIDIA Tegra dialect) -> desktop GLSL 1.20 translator.
// Tegra's compiler accepted implicit vector truncation (vec4 used as vec3), C-style casts, "1.0f" literals,
// tex2D() and "sampler" as a type. Desktop compilers reject all of these, so PGR's shaders are parsed,
// type-checked, and re-emitted with explicit swizzles/conversions where Tegra applied them implicitly.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Microsoft.Xna.Framework.PcPort
{
    public static class Glsl
    {
        public static string Translate(string es, bool fragment)
        {
            var t = new Translator(es, fragment);
            return t.Run();
        }

        // ---------------------------------------------------------------- types
        sealed class Ty
        {
            public readonly string Name; public readonly int Size; public readonly char Kind; // f,i,b,m(atrix),s(ampler),v(oid)
            Ty(string n, int s, char k) { Name = n; Size = s; Kind = k; }
            public bool IsVec => (Kind == 'f' || Kind == 'i' || Kind == 'b') && Size > 1;
            public bool IsScalar => (Kind == 'f' || Kind == 'i' || Kind == 'b') && Size == 1;
            public bool IsMat => Kind == 'm';
            public static readonly Dictionary<string, Ty> All = new();
            static Ty() {
                void A(string n, int s, char k) => All[n] = new Ty(n, s, k);
                A("void", 0, 'v'); A("float", 1, 'f'); A("int", 1, 'i'); A("bool", 1, 'b');
                for (int i = 2; i <= 4; i++) { A("vec" + i, i, 'f'); A("ivec" + i, i, 'i'); A("bvec" + i, i, 'b'); A("mat" + i, i, 'm'); }
                A("sampler2D", 0, 's'); A("samplerCube", 0, 's');
            }
            public static Ty Get(string n) => All.TryGetValue(n, out var t) ? t : null;
            public static Ty Vec(char k, int n) => n == 1 ? Get(k == 'f' ? "float" : k == 'i' ? "int" : "bool") : Get((k == 'f' ? "vec" : k == 'i' ? "ivec" : "bvec") + n);
            public static Ty Float => Get("float");
            public Ty WithSize(int n) => Vec(Kind == 'm' ? 'f' : Kind, n);
            public override string ToString() => Name;
        }

        // ---------------------------------------------------------------- tokens
        enum TK { Id, Num, Op, Pre, End }
        readonly struct Tok { public readonly TK K; public readonly string S; public Tok(TK k, string s) { K = k; S = s; } public override string ToString() => S; }

        static List<Tok> Lex(string src)
        {
            var r = new List<Tok>();
            int i = 0, n = src.Length;
            bool lineStart = true;
            while (i < n)
            {
                char c = src[i];
                if (c == '\n') { lineStart = true; i++; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < n && src[i + 1] == '/') { while (i < n && src[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < n && src[i + 1] == '*') { int e = src.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? n : e + 2; continue; }
                if (c == '#' && lineStart)
                {
                    int e = src.IndexOf('\n', i); if (e < 0) e = n;
                    string line = src.Substring(i, e - i).Trim();
                    // drop ES-only / debugging directives; keep the rest (#define, #ifdef...)
                    if (!(line.StartsWith("#version") || line.StartsWith("#extension") || line.StartsWith("#pragma") || line.StartsWith("#line")))
                        r.Add(new Tok(TK.Pre, line));
                    i = e; continue;
                }
                lineStart = false;
                if (char.IsLetter(c) || c == '_')
                {
                    int s = i; while (i < n && (char.IsLetterOrDigit(src[i]) || src[i] == '_')) i++;
                    r.Add(new Tok(TK.Id, src.Substring(s, i - s))); continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(src[i + 1])))
                {
                    int s = i;
                    while (i < n && (char.IsDigit(src[i]) || src[i] == '.')) i++;
                    if (i < n && (src[i] == 'e' || src[i] == 'E')) { i++; if (i < n && (src[i] == '+' || src[i] == '-')) i++; while (i < n && char.IsDigit(src[i])) i++; }
                    string num = src.Substring(s, i - s);
                    if (i < n && (src[i] == 'f' || src[i] == 'F')) i++;                       // Tegra: 1.0f
                    if (num.StartsWith(".")) num = "0" + num;
                    if (num.EndsWith(".")) num += "0";
                    r.Add(new Tok(TK.Num, num)); continue;
                }
                string[] ops3 = { "<<=", ">>=" };
                string[] ops2 = { "++", "--", "+=", "-=", "*=", "/=", "==", "!=", "<=", ">=", "&&", "||", "^^" };
                string o = null;
                foreach (var op in ops3) if (string.CompareOrdinal(src, i, op, 0, 3) == 0) { o = op; break; }
                if (o == null) foreach (var op in ops2) if (i + 1 < n && string.CompareOrdinal(src, i, op, 0, 2) == 0) { o = op; break; }
                o ??= c.ToString();
                r.Add(new Tok(TK.Op, o)); i += o.Length;
            }
            r.Add(new Tok(TK.End, ""));
            return r;
        }

        // ---------------------------------------------------------------- AST
        abstract class Ex { public Ty T; public abstract string Emit(); }
        sealed class ExId : Ex { public string N; public override string Emit() => N; }
        sealed class ExNum : Ex { public string V; public override string Emit() => V; }
        sealed class ExParen : Ex { public Ex E; public override string Emit() => "(" + E.Emit() + ")"; }
        sealed class ExUn : Ex { public string Op; public Ex E; public bool Post; public override string Emit() => Post ? E.Emit() + Op : Op + E.Emit(); }
        sealed class ExBin : Ex { public string Op; public Ex L, R; public override string Emit() => L.Emit() + " " + Op + " " + R.Emit(); }
        sealed class ExTern : Ex { public Ex C, A, B; public override string Emit() => C.Emit() + " ? " + A.Emit() + " : " + B.Emit(); }
        sealed class ExCall : Ex { public string F; public List<Ex> A = new(); public override string Emit() => F + "(" + string.Join(", ", A.Select(a => a.Emit())) + ")"; }
        sealed class ExIdx : Ex { public Ex E, I; public override string Emit() => E.Emit() + "[" + I.Emit() + "]"; }
        sealed class ExMem : Ex { public Ex E; public string M; public override string Emit() => E.Emit() + "." + M; }

        // ---------------------------------------------------------------- translator
        sealed class Translator
        {
            readonly List<Tok> _t; int _p;
            readonly bool _frag;
            readonly StringBuilder _o = new();
            readonly List<Dictionary<string, (Ty t, bool arr)>> _scopes = new();
            readonly Dictionary<string, (Ty ret, List<Ty> ps)> _funcs = new();
            Ty _ret;

            static readonly HashSet<string> Qual = new() { "uniform", "attribute", "varying", "const", "in", "out", "inout", "lowp", "mediump", "highp", "invariant", "precision" };

            public Translator(string src, bool frag)
            {
                _t = Lex(src); _frag = frag;
                _scopes.Add(new Dictionary<string, (Ty, bool)>
                {
                    ["gl_Position"] = (Ty.Get("vec4"), false), ["gl_FragColor"] = (Ty.Get("vec4"), false), ["gl_FragCoord"] = (Ty.Get("vec4"), false),
                    ["gl_PointSize"] = (Ty.Float, false), ["gl_PointCoord"] = (Ty.Get("vec2"), false), ["gl_FrontFacing"] = (Ty.Get("bool"), false),
                    ["gl_FragData"] = (Ty.Get("vec4"), true),
                });
            }

            Tok Peek(int o = 0) => _t[Math.Min(_p + o, _t.Count - 1)];
            Tok Next() => _t[_p++];
            bool Is(string s, int o = 0) => Peek(o).S == s && Peek(o).K != TK.Pre;
            void Expect(string s) { if (!Is(s)) throw new FormatException($"expected '{s}' near '{Peek()}' (token {_p})"); _p++; }
            static Ty TypeName(string s) => s == "sampler" ? Ty.Get("sampler2D") : Ty.Get(s);
            bool IsTypeTok(int o = 0) => Peek(o).K == TK.Id && TypeName(Peek(o).S) != null;

            void Declare(string n, Ty t, bool arr) => _scopes[^1][n] = (t, arr);
            (Ty t, bool arr)? Lookup(string n) { for (int i = _scopes.Count - 1; i >= 0; i--) if (_scopes[i].TryGetValue(n, out var v)) return v; return null; }

            public string Run()
            {
                _o.Append("#version 120\n#define lowp\n#define mediump\n#define highp\n");
                while (Peek().K != TK.End)
                {
                    if (Peek().K == TK.Pre) { _o.Append(Next().S).Append('\n'); continue; }
                    TopLevel();
                }
                return _o.ToString();
            }

            void TopLevel()
            {
                if (Is("precision")) { while (!Is(";")) _p++; _p++; return; }
                var quals = new List<string>();
                while (Peek().K == TK.Id && Qual.Contains(Peek().S)) quals.Add(Next().S);
                if (Is("struct")) throw new FormatException("struct not supported");
                string tname = Next().S; var ty = TypeName(tname) ?? throw new FormatException("unknown type " + tname);
                string name = Next().S;
                if (Is("("))
                {
                    // function
                    _p++;
                    var ps = new List<(string q, Ty t, string n, bool arr)>();
                    while (!Is(")"))
                    {
                        var pq = new List<string>();
                        while (Peek().K == TK.Id && Qual.Contains(Peek().S)) pq.Add(Next().S);
                        var pt = TypeName(Next().S);
                        if (pt.Kind == 'v' && Is(")")) break;
                        string pn = Peek().K == TK.Id ? Next().S : "";
                        bool parr = false;
                        if (Is("[")) { while (!Is("]")) _p++; _p++; parr = true; }
                        ps.Add((string.Join(" ", pq.Where(q => q == "in" || q == "out" || q == "inout" || q == "const")), pt, pn, parr));
                        if (Is(",")) _p++;
                    }
                    Expect(")");
                    _funcs[name] = (ty, ps.Select(p => p.t).ToList());
                    _o.Append(ty.Name).Append(' ').Append(name).Append('(')
                      .Append(string.Join(", ", ps.Select(p => (p.q.Length > 0 ? p.q + " " : "") + p.t.Name + (p.n.Length > 0 ? " " + p.n : "") + (p.arr ? "[]" : ""))))
                      .Append(')');
                    if (Is(";")) { _p++; _o.Append(";\n"); return; }
                    _scopes.Add(new());
                    foreach (var p in ps) if (p.n.Length > 0) Declare(p.n, p.t, p.arr);
                    _ret = ty;
                    _o.Append('\n');
                    Block(0);
                    _scopes.RemoveAt(_scopes.Count - 1);
                    _o.Append('\n');
                    return;
                }
                // global declaration list
                var q2 = quals.Where(q => q != "lowp" && q != "mediump" && q != "highp" && q != "precision").ToList();
                _o.Append(q2.Count > 0 ? string.Join(" ", q2) + " " : "").Append(ty.Name).Append(' ');
                Declarators(ty, name, 0);
                _o.Append(";\n");
                Expect(";");
            }

            void Declarators(Ty ty, string first, int indent)
            {
                string name = first;
                while (true)
                {
                    bool arr = false; string dim = "";
                    if (Is("[")) { _p++; var d = Expr(); dim = "[" + d.Emit() + "]"; Expect("]"); arr = true; }
                    Declare(name, ty, arr);
                    _o.Append(name).Append(dim);
                    if (Is("=")) { _p++; var init = Assign(); init = Coerce(init, ty); _o.Append(" = ").Append(init.Emit()); }
                    if (!Is(",")) break;
                    _p++; _o.Append(", ");
                    name = Next().S;
                }
            }

            void Ind(int n) { _o.Append(new string('\t', n)); }

            void Block(int ind)
            {
                Expect("{"); Ind(ind); _o.Append("{\n");
                _scopes.Add(new());
                while (!Is("}")) Statement(ind + 1);
                _p++;
                _scopes.RemoveAt(_scopes.Count - 1);
                Ind(ind); _o.Append("}\n");
            }

            void Statement(int ind)
            {
                if (Peek().K == TK.Pre) { _o.Append(Next().S).Append('\n'); return; }
                if (Is("{")) { Block(ind); return; }
                if (Is(";")) { _p++; return; }
                if (Is("if"))
                {
                    _p++; Expect("("); var c = Expr(); Expect(")");
                    Ind(ind); _o.Append("if (").Append(c.Emit()).Append(")\n");
                    Sub(ind);
                    if (Is("else")) { _p++; Ind(ind); _o.Append("else\n"); Sub(ind); }
                    return;
                }
                if (Is("for"))
                {
                    _p++; Expect("(");
                    _scopes.Add(new());
                    var sb = new StringBuilder();
                    var save = _o.Length;
                    if (IsTypeTok() || (Peek().K == TK.Id && Qual.Contains(Peek().S)))
                    {
                        while (Peek().K == TK.Id && Qual.Contains(Peek().S)) _p++;
                        var ty = TypeName(Next().S); string n = Next().S;
                        _o.Append(ty.Name).Append(' '); Declarators(ty, n, 0);
                    }
                    else if (!Is(";")) _o.Append(Expr().Emit());
                    string init = _o.ToString(save, _o.Length - save); _o.Length = save;
                    Expect(";");
                    string cond = Is(";") ? "" : Expr().Emit(); Expect(";");
                    string inc = Is(")") ? "" : Expr().Emit(); Expect(")");
                    Ind(ind); _o.Append("for (").Append(init).Append("; ").Append(cond).Append("; ").Append(inc).Append(")\n");
                    Sub(ind);
                    _scopes.RemoveAt(_scopes.Count - 1);
                    return;
                }
                if (Is("while"))
                {
                    _p++; Expect("("); var c = Expr(); Expect(")");
                    Ind(ind); _o.Append("while (").Append(c.Emit()).Append(")\n"); Sub(ind); return;
                }
                if (Is("return"))
                {
                    _p++; Ind(ind); _o.Append("return");
                    if (!Is(";")) { var e = Coerce(Expr(), _ret); _o.Append(' ').Append(e.Emit()); }
                    Expect(";"); _o.Append(";\n"); return;
                }
                if (Is("discard") || Is("break") || Is("continue")) { Ind(ind); _o.Append(Next().S).Append(";\n"); Expect(";"); return; }
                // declaration?
                int q = 0; while (Peek(q).K == TK.Id && Qual.Contains(Peek(q).S)) q++;
                if (IsTypeTok(q) && Peek(q + 1).K == TK.Id)
                {
                    var quals = new List<string>();
                    for (int i = 0; i < q; i++) { var s = Next().S; if (s == "const") quals.Add(s); }
                    var ty = TypeName(Next().S); string n = Next().S;
                    Ind(ind); _o.Append(quals.Count > 0 ? "const " : "").Append(ty.Name).Append(' ');
                    Declarators(ty, n, ind);
                    Expect(";"); _o.Append(";\n"); return;
                }
                var ex = Expr(); Expect(";");
                Ind(ind); _o.Append(ex.Emit()).Append(";\n");
            }

            void Sub(int ind) { if (Is("{")) Block(ind); else Statement(ind + 1); }

            // ---------------- expressions
            Ex Expr()
            {
                var e = Assign();
                while (Is(",")) { _p++; var r = Assign(); e = new ExBin { Op = ",", L = e, R = r, T = r.T }; }
                return e;
            }

            Ex Assign()
            {
                var l = Ternary();
                if (Is("=") || Is("+=") || Is("-=") || Is("*=") || Is("/="))
                {
                    string op = Next().S;
                    var r = Assign();
                    if (op == "=" || (l.T != null && r.T != null && r.T.IsVec && l.T.IsVec)) r = Coerce(r, l.T);
                    return new ExBin { Op = op, L = l, R = r, T = l.T };
                }
                return l;
            }

            Ex Ternary()
            {
                var c = Bin(0);
                if (!Is("?")) return c;
                _p++; var a = Assign(); Expect(":"); var b = Assign();
                Unify(ref a, ref b);
                return new ExTern { C = c, A = a, B = b, T = a.T ?? b.T };
            }

            static readonly string[][] Levels = { new[] { "||" }, new[] { "^^" }, new[] { "&&" }, new[] { "==", "!=" }, new[] { "<", ">", "<=", ">=" }, new[] { "+", "-" }, new[] { "*", "/", "%" } };

            Ex Bin(int lvl)
            {
                if (lvl == Levels.Length) return Unary();
                var l = Bin(lvl + 1);
                while (Peek().K == TK.Op && Levels[lvl].Contains(Peek().S))
                {
                    string op = Next().S;
                    var r = Bin(lvl + 1);
                    Ty t;
                    if (lvl >= 5) t = Arith(ref l, ref r, op);
                    else if (lvl == 3 || lvl == 4) { if (l.T != null && r.T != null && l.T.IsVec && r.T.IsVec) Unify(ref l, ref r); t = Ty.Get("bool"); }
                    else t = Ty.Get("bool");
                    l = new ExBin { Op = op, L = l, R = r, T = t };
                }
                return l;
            }

            Ty Arith(ref Ex l, ref Ex r, string op)
            {
                var a = l.T; var b = r.T;
                if (a == null || b == null) return a ?? b;
                if (a.IsMat && b.IsMat) return a;
                if (a.IsMat && b.IsVec) { if (b.Size > a.Size) r = Trunc(r, a.Size); return Ty.Vec('f', a.Size); }
                if (a.IsVec && b.IsMat) { if (a.Size > b.Size) l = Trunc(l, b.Size); return Ty.Vec('f', b.Size); }
                if (a.IsMat) return a; if (b.IsMat) return b;
                if (a.IsVec && b.IsVec) { if (a.Size != b.Size) Unify(ref l, ref r); return l.T; }
                if (a.IsVec) return a; if (b.IsVec) return b;
                // scalar op scalar: int/float mixing is also accepted by Tegra -> promote ints to float
                if (a.Kind != b.Kind && (a.Kind == 'f' || b.Kind == 'f'))
                {
                    if (a.Kind == 'i') l = Conv(l, Ty.Float); else r = Conv(r, Ty.Float);
                    return Ty.Float;
                }
                return a;
            }

            /// truncate the wider vector of a pair so both match (Tegra's implicit narrowing)
            void Unify(ref Ex a, ref Ex b)
            {
                if (a.T == null || b.T == null || !a.T.IsVec || !b.T.IsVec || a.T.Size == b.T.Size) return;
                if (a.T.Size > b.T.Size) a = Trunc(a, b.T.Size); else b = Trunc(b, a.T.Size);
            }

            static Ex Trunc(Ex e, int n)
            {
                if (e.T == null || e.T.Size <= n) return e;
                string sw = "xyzw".Substring(0, n);
                Ex inner = e is ExId || e is ExMem || e is ExCall || e is ExIdx || e is ExParen ? e : new ExParen { E = e, T = e.T };
                return new ExMem { E = inner, M = sw, T = e.T.WithSize(n) };
            }

            static Ex Conv(Ex e, Ty t) => new ExCall { F = t.Name, A = { e }, T = t };

            /// adapt an expression to a declared/expected type
            static Ex Coerce(Ex e, Ty want)
            {
                if (want == null || e.T == null) return e;
                if (want.IsVec && e.T.IsVec && e.T.Size > want.Size) return Trunc(e, want.Size);
                if (want.IsScalar && e.T.IsVec) return Trunc(e, 1);
                if (want.IsScalar && e.T.IsScalar && want.Kind != e.T.Kind) return Conv(e, want);
                if (want.IsVec && e.T.IsScalar) return Conv(e, want);
                return e;
            }

            Ex Unary()
            {
                if (Is("-") || Is("+") || Is("!") || Is("++") || Is("--"))
                {
                    string op = Next().S; var e = Unary();
                    return new ExUn { Op = op, E = e, T = op == "!" ? Ty.Get("bool") : e.T };
                }
                // C-style cast: (int) x
                if (Is("(") && IsTypeTok(1) && Is(")", 2))
                {
                    _p++; var t = TypeName(Next().S); _p++;
                    var e = Unary();
                    return Conv(e, t);
                }
                return Postfix(Primary());
            }

            Ex Postfix(Ex e)
            {
                while (true)
                {
                    if (Is("["))
                    {
                        _p++; var i = Expr(); Expect("]");
                        Ty t = e.T;
                        bool isArr = e is ExId id && (Lookup(id.N)?.arr ?? false);
                        if (!isArr && t != null) t = t.IsMat ? Ty.Vec('f', t.Size) : t.IsVec ? t.WithSize(1) : t;
                        if (i.T != null && i.T.Kind == 'f') i = Conv(i, Ty.Get("int"));
                        e = new ExIdx { E = e, I = i, T = t };
                    }
                    else if (Is("."))
                    {
                        _p++; string m = Next().S;
                        e = new ExMem { E = e, M = m, T = e.T?.WithSize(m.Length) };
                    }
                    else if (Is("++") || Is("--")) e = new ExUn { Op = Next().S, E = e, Post = true, T = e.T };
                    else return e;
                }
            }

            Ex Primary()
            {
                var tk = Next();
                if (tk.K == TK.Num)
                    return new ExNum { V = tk.S, T = tk.S.Contains('.') || tk.S.Contains('e') || tk.S.Contains('E') ? Ty.Float : Ty.Get("int") };
                if (tk.S == "(") { var e = Expr(); Expect(")"); return new ExParen { E = e, T = e.T }; }
                if (tk.K != TK.Id) throw new FormatException("unexpected '" + tk.S + "'");
                if (tk.S == "true" || tk.S == "false") return new ExId { N = tk.S, T = Ty.Get("bool") };
                if (Is("("))
                {
                    _p++;
                    var c = new ExCall { F = tk.S == "tex2D" ? "texture2D" : tk.S };
                    while (!Is(")")) { c.A.Add(Assign()); if (Is(",")) _p++; }
                    _p++;
                    TypeCall(c);
                    return c;
                }
                var v = Lookup(tk.S);
                return new ExId { N = tk.S, T = v?.t };
            }

            // builtin signatures
            static readonly HashSet<string> GenSame = new() { "radians", "degrees", "sin", "cos", "tan", "asin", "acos", "exp", "log", "exp2", "log2", "sqrt", "inversesqrt", "abs", "sign", "floor", "ceil", "fract", "normalize" };
            static readonly HashSet<string> GenPair = new() { "pow", "mod", "min", "max", "step", "reflect", "atan" };

            void TypeCall(ExCall c)
            {
                var a = c.A;
                var ctor = Ty.Get(c.F);
                if (ctor != null) { c.T = ctor; FixCtor(c, ctor); return; }
                switch (c.F)
                {
                    case "texture2D": case "texture2DLod": case "texture2DProj":
                        if (a.Count > 1) a[1] = Coerce(a[1], Ty.Get(c.F == "texture2DProj" ? (a[1].T?.Size == 4 ? "vec4" : "vec3") : "vec2"));
                        c.T = Ty.Get("vec4"); return;
                    case "textureCube": c.T = Ty.Get("vec4"); return;
                    case "dot": case "distance":
                        if (a.Count == 2) { var x = a[0]; var y = a[1]; Unify(ref x, ref y); a[0] = x; a[1] = y; }
                        c.T = Ty.Float; return;
                    case "length": c.T = Ty.Float; return;
                    case "cross":
                        for (int i = 0; i < a.Count; i++) a[i] = Coerce(a[i], Ty.Get("vec3"));
                        c.T = Ty.Get("vec3"); return;
                    case "mix": case "clamp": case "smoothstep": case "faceforward": case "refract":
                    {
                        // vector args unify to the narrowest vector among the "genType" args
                        int genArgs = c.F == "smoothstep" ? 3 : c.F == "refract" ? 2 : c.F == "clamp" ? 1 : 2;
                        int start = c.F == "smoothstep" ? 2 : 0;
                        var vecs = a.Where(x => x.T != null && x.T.IsVec).ToList();
                        if (vecs.Count > 0)
                        {
                            int n = vecs.Min(x => x.T.Size);
                            for (int i = 0; i < a.Count; i++) if (a[i].T != null && a[i].T.IsVec && a[i].T.Size > n) a[i] = Trunc(a[i], n);
                        }
                        var first = c.F == "smoothstep" ? a[^1] : a[0];
                        c.T = a.Select(x => x.T).FirstOrDefault(t => t != null && t.IsVec) ?? first.T ?? Ty.Float;
                        if (c.F == "refract") c.T = a[0].T;
                        return;
                    }
                }
                if (GenSame.Contains(c.F)) { c.T = a.Count > 0 ? a[0].T : Ty.Float; return; }
                if (GenPair.Contains(c.F))
                {
                    if (a.Count == 2 && a[0].T != null && a[1].T != null && a[0].T.IsVec && a[1].T.IsVec) { var x = a[0]; var y = a[1]; Unify(ref x, ref y); a[0] = x; a[1] = y; }
                    c.T = c.F == "step" ? a[^1].T : a[0].T ?? a[^1].T;
                    if (a.Count == 2 && a[0].T != null && a[1].T != null && a[0].T.IsScalar && a[1].T.IsVec) c.T = a[1].T;
                    return;
                }
                if (_funcs.TryGetValue(c.F, out var f))
                {
                    for (int i = 0; i < a.Count && i < f.ps.Count; i++) a[i] = Coerce(a[i], f.ps[i]);
                    c.T = f.ret; return;
                }
                c.T = a.Count > 0 ? a[0].T : null;   // unknown builtin: best effort
            }

            /// constructors: vecN(args) must supply exactly N components (or one); Tegra silently dropped extras.
            static void FixCtor(ExCall c, Ty t)
            {
                if (!(t.IsVec) || c.A.Count <= 1) { if (t.IsScalar && c.A.Count == 1) c.A[0] = c.A[0].T != null && c.A[0].T.IsVec ? Trunc(c.A[0], 1) : c.A[0]; return; }
                int need = t.Size, have = 0;
                for (int i = 0; i < c.A.Count; i++)
                {
                    int sz = c.A[i].T?.Size ?? 1; if (c.A[i].T != null && c.A[i].T.IsMat) sz = 99;
                    int left = need - have;
                    if (left <= 0) { c.A.RemoveRange(i, c.A.Count - i); break; }
                    if (sz > left && c.A[i].T != null && c.A[i].T.IsVec)
                    {
                        // last argument is too wide: keep only what fits
                        c.A[i] = Trunc(c.A[i], left);
                        sz = left;
                    }
                    have += Math.Min(sz, left);
                }
            }
        }
    }
}
