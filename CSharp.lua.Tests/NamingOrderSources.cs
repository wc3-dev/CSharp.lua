using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CSharpLua.Tests {
  /// <summary>Sets of source files built so that a name, a number or an order in the Lua has to be decided somewhere.</summary>
  internal static class NamingOrderSources {
    public static IEnumerable<(string Name, (string Text, string Path)[] Files)> All() {
      yield return ("Hierarchy", Hierarchy());
      yield return ("NewVirtual", NewVirtual());
      yield return ("Statics", Statics());
      yield return ("Partial", Partial());
      yield return ("Nested", Nested());
      yield return ("ForcePublic", ForcePublic());
      yield return ("ForcePublicGeneric", ForcePublicGeneric());
      yield return ("InnerFields", InnerFields());
      yield return ("Misc", Misc());
    }

    // Same-named members down a chain of classes: new, new virtual and override mixed; a private member of the same name as
    // the base's; properties and events, plain and virtual, and a file that uses all of them.
    private static (string, string)[] Hierarchy() => new[] {
      (@"namespace N {
  public class Base {
    public string Default { get { return ""Base""; } }
    public void Run() { }
    public virtual int Size() { return 0; }
    public int Count;
    private int secret;
    public event System.Action Changed;
    public int Auto { get; set; }
    public int Both { get { return secret; } set { secret = value; } }
    private void Hidden() { }
    public int GetSecret() { Hidden(); return secret; }
  }
}", "Base.cs"),
      (@"namespace N {
  public class Mid : Base {
    public new virtual string Default { get { return ""Mid""; } }
    public new void Run() { }
    public override int Size() { return 1; }
    public new int Count;
    private int secret;
    public new event System.Action Changed;
    public new int Auto { get; set; }
    public new virtual int Both { get { return secret; } set { secret = value; } }
    private void Hidden() { }
    public int MidOnly() { Hidden(); return secret + Count; }
  }
}", "Mid.cs"),
      (@"namespace N {
  public class Leaf : Mid {
    public override string Default { get { return ""Leaf""; } }
    public new virtual void Run() { }
    public new virtual int Size() { return 2; }
    public new int Count;
    private int secret;
    public new virtual event System.Action Changed { add { } remove { } }
    public new virtual int Auto { get; set; }
    public override int Both { get { return secret; } set { secret = value; } }
    public int LeafOnly() { return secret + Count; }
  }
}", "Leaf.cs"),
      (@"namespace N.Deep {
  public class Deep : N.Leaf {
    public new string Default { get { return ""Deep""; } }
    public override void Run() { }
    public override int Size() { return 3; }
    public new virtual int Count { get; set; }
    public override event System.Action Changed { add { } remove { } }
    public override int Auto { get; set; }
    public new int Both { get; set; }
    private int secret;
    public int DeepOnly() { return secret + Count; }
  }
  public class Deeper : Deep {
    public new virtual string Default { get { return ""Deeper""; } }
    public new void Run() { }
    public override int Count { get; set; }
    public new int Auto { get; set; }
  }
}", "Deep.cs"),
      (@"namespace N {
  public class User {
    public string Use(Base b, Mid m, Leaf l, N.Deep.Deep d, N.Deep.Deeper e) {
      b.Run(); m.Run(); l.Run(); d.Run(); e.Run();
      int s = b.Size() + m.Size() + l.Size() + d.Size() + e.Size();
      s += b.Count + m.Count + l.Count + d.Count + e.Count;
      s += b.Auto + m.Auto + l.Auto + d.Auto + e.Auto;
      s += b.Both + m.Both + l.Both + d.Both + e.Both;
      b.Changed += () => { }; m.Changed += () => { }; l.Changed += () => { }; d.Changed += () => { };
      return b.Default + m.Default + l.Default + d.Default + e.Default + s + b.GetSecret() + m.MidOnly() + l.LeafOnly() + d.DeepOnly();
    }
  }
}", "User.cs"),
    };

    // A new virtual member sorts before the members of its base classes whatever their depth, so a member's number depends on
    // which class's group of same-named members it was counted in.
    private static (string, string)[] NewVirtual() => new[] {
      ("namespace F { public class C0 { public int Alpha; private int Beta { get; set; } } }", "C0.cs"),
      ("namespace F { public class C1 : C0 { public new int Alpha { get; set; } public event System.Action Beta; } }", "C1.cs"),
      ("namespace F { public class C2 : C1 { public new virtual int Alpha { get; set; } public new virtual void Beta() { } } }", "C2.cs"),
      ("namespace F { public class C3 : C2 { public new virtual void Beta() { } public new int Alpha; } }", "C3.cs"),
      (@"namespace F { public class Use { public void Go(C0 c0, C1 c1, C2 c2, C3 c3) {
    c0.Alpha = c0.Alpha + 1; c1.Alpha = c1.Alpha + 1; c1.Beta += () => { }; c2.Alpha = c2.Alpha + 1; c2.Beta(); c3.Beta(); c3.Alpha = c3.Alpha + 1;
  } } }", "Use.cs"),
    };

    // Overloads that get index names in static classes, extension methods in two static classes with one name, generic methods,
    // static local functions named like the index names, and files that call them first.
    private static (string, string)[] Statics() => new[] {
      (@"namespace N {
  public static class Ext1 {
    public static int Early(int a) { static int Run1(int v) => v; static int Twice1(int v) => v; return Run1(a) + Twice1(a); }
    public static int Twice(this int x) { return x * 2; }
    public static int Twice(this string x) { return x.Length * 2; }
    public static int Twice<T>(this T[] x) { return x.Length * 2; }
    public static void Run(int a) { static int Foo1(int v) => v; Foo1(a); }
    public static void Run(string a) { }
    public static void Run(long a) { }
    public static void Foo(int a) { }
    public static void Foo(string a) { }
    public static void Foo(long a) { }
    public static void Foo1(double a) { }
  }
}", "Ext1.cs"),
      (@"namespace N {
  public static class Ext2 {
    public static int Twice(this long x) { return (int)x * 2; }
    public static int Twice(this double x) { return (int)x * 2; }
    public static T Pick<T>(T a, T b) { return a; }
    public static T Pick<T>(T a, T b, T c) { return b; }
    public static int Work(int n) {
      static int Local(int v) => v + 1;
      int Plain(int v) => v + 2;
      return Local(n) + Plain(n) + Local(n);
    }
    public static int Work(string s) { static int Local(int v) => v + 3; static int Local1(int v) => v + 4; return Local(s.Length) + Local1(1); }
    public static int Work(long s) { static int Local(int v) => v + 5; return Local((int)s); }
    public static void Run(int a) { }
    public static void Run(string a) { }
  }
}", "Ext2.cs"),
      (@"namespace N {
  public static class Late {
    public static int Work(int n) { static int Local(int v) => v + 6; return Local(n); }
    public static int Work(string n) { static int Local(int v) => v + 7; return Local(n.Length); }
    public static int Twice(this char c) { return 2; }
    public static int Twice(this byte c) { return 2; }
  }
}", "Late.cs"),
      (@"namespace N {
  public class Caller {
    public int Call() {
      Ext1.Run(1); Ext1.Run(""a""); Ext1.Run(2L); Ext1.Early(1);
      Ext1.Foo(1); Ext1.Foo(""a""); Ext1.Foo(1L); Ext1.Foo1(1.0);
      int a = 1.Twice() + ""a"".Twice() + new int[1].Twice() + 1L.Twice() + 1.0.Twice() + 'c'.Twice() + ((byte)1).Twice();
      return a + Ext2.Pick(1, 2) + Ext2.Pick(1, 2, 3) + Ext2.Pick(""a"", ""b"").Length + Ext2.Work(1) + Ext2.Work(""s"") + Ext2.Work(2L) + Late.Work(1) + Late.Work(""s"");
    }
  }
}", "Caller.cs"),
    };

    // A partial class over three files, each with static local functions of one name, and members used across the files.
    private static (string, string)[] Partial() => new[] {
      (@"namespace N {
  public partial class Part {
    public int Value { get; set; }
    public void Step(int a) { static int Local(int v) => v + 1; Value = Local(a); }
    public void Step(string a) { static int Local(int v) => v + 2; Value = Local(a.Length); }
    partial void Hook(int a);
    public class Inner { public int Step() { static int Local() => 1; return Local(); } }
  }
}", "Part1.cs"),
      (@"namespace N {
  public partial class Part {
    public event System.Action Done;
    public int Step(long a) { static int Local(int v) => v + 3; Hook(1); return Local((int)a) + Value; }
    partial void Hook(int a) { Done?.Invoke(); }
    public int Value2 { get; set; }
    public class Inner2 { public int Step() { static int Local() => 2; return Local(); } }
  }
}", "Part2.cs"),
      (@"namespace N {
  public partial class Part {
    public void Step(double a) { static int Local(int v) => v + 4; Value = Local((int)a); }
    public new string ToString() { return ""x""; }
    public int Value3 => Value;
  }
  public class PartUser { public int Go(Part p) { p.Step(1); p.Step(""a""); p.Step(1L); p.Step(1.0); p.Done += () => { }; return p.Value + p.Value2 + p.Value3 + new Part.Inner().Step() + new Part.Inner2().Step(); } }
}", "Part3.cs"),
    };

    // Nested types, generic types and methods, a private member of an outer type read in a nested one.
    private static (string, string)[] Nested() => new[] {
      (@"namespace N {
  public class Outer<T> {
    private static int count;
    private int own;
    public class In1 { public int Get(Outer<T> o) { return count + o.own; } }
    public class In2<U> { public int Get(Outer<T> o, U u) { return count + o.own; } public int Count { get; set; } }
    public static int Add<V>(V v) { return count++; }
    public static int Add<V, W>(V v, W w) { return count++; }
  }
}", "Outer.cs"),
      (@"namespace N {
  public class Use {
    public int Go() {
      var a = new Outer<int>.In1(); var b = new Outer<string>.In2<long>();
      return a.Get(null) + b.Get(null, 1) + b.Count + Outer<int>.Add(1) + Outer<int>.Add(1, 2) + Outer<string>.Add(""a"");
    }
  }
  public class Outer2 {
    private int hidden;
    private static int shown;
    public class Child { public int Read(Outer2 o) { return o.hidden + shown; } }
    public class Child2 : Outer2 { public int Hidden { get; set; } private int hidden; public int Read() { return hidden + Hidden; } }
  }
}", "Use.cs"),
    };

    // A partial type whose private members are read by a nested type of another of its files, in both directions.
    private static (string, string)[] ForcePublic() => new[] {
      (@"namespace N {
  public partial class Outer {
    private int field;
    private static int sfield;
    private int Prop { get; set; }
    private static int SProp { get; set; }
    private void Hid() { }
    private static void SHid() { }
    private event System.Action Ev;
    public int Own() { Ev?.Invoke(); Hid(); SHid(); return field + sfield + Prop + SProp + new Back().Read(this); }
    public class Front { public int Read(Outer o) { return o.back + o.BackProp + Outer.sback + Outer.SBackProp; } }
  }
}", "OuterA.cs"),
      (@"namespace N {
  public partial class Outer {
    private int back;
    private static int sback;
    private int BackProp { get; set; }
    private static int SBackProp { get; set; }
    public class Nested {
      public int Read(Outer o) { o.Hid(); SHid(); o.Ev += () => { }; return o.field + sfield + o.Prop + SProp + Outer.SProp + o.back; }
    }
    private class Back { public int Read(Outer o) { return o.field + o.Prop + sfield; } }
  }
}", "OuterB.cs"),
      (@"namespace N { public class OuterUser { public int Go(Outer o) { return o.Own() + new Outer.Nested().Read(o) + new Outer.Front().Read(o); } } }", "OuterUser.cs"),
    };

    private static (string, string)[] ForcePublicGeneric() => new[] {
      (@"namespace N {
  public partial class Pool<T> {
    private static int count;
    private static T last;
    private int own;
    public int Take() { return count + own; }
    public static int Other() { return Pool<int>.count + Pool<List<T>>.count; }
  }
  public class List<T> { }
}", "PoolA.cs"),
      (@"namespace N {
  public partial class Pool<T> {
    public class Inner { public int Get(Pool<T> p) { return count + p.own + Pool<string>.count; } public T Last() { return last; } }
    public int Mixed() { return Pool<List<T>>.count + Pool<T[]>.count; }
  }
}", "PoolB.cs"),
    };

    // Properties and events that keep their value in a field of its own: interface ones, virtual ones, ones of a name a
    // derived class's member has.
    private static (string, string)[] InnerFields() => new[] {
      (@"namespace N {
  public interface IThing { int Value { get; set; } event System.Action Fired; int Other { get; } }
  public class Thing : IThing { public int Value { get; set; } public event System.Action Fired; public int Other { get; } }
  public class Thing2 : Thing { public new int Value1 { get; set; } public int Value2; public new event System.Action Fired1; }
}", "Thing.cs"),
      (@"namespace N {
  public class Virt { public virtual int Value { get; set; } public virtual event System.Action Fired; public virtual int X { get; set; } public int X1; }
  public class Virt2 : Virt { public override int Value { get; set; } public new virtual int X { get; set; } public int Value1; public int X2; }
  public class Virt3 : Virt2 { public new int Value { get; set; } public override int X { get; set; } public int Value2; public event System.Action Fired1; }
}", "Virt.cs"),
      (@"namespace N {
  public class Fld { public int Field { get { return field; } set { field = value; } } public static int Shared { get => field; set => field = value; } public int Field1; }
  public class VirtUse { public int Go(Virt v, Virt2 w, Virt3 x, IThing t, Thing2 u) { v.Fired += () => { }; return v.Value + w.Value + x.Value + v.X + w.X + x.X + t.Value + t.Other + u.Value + u.Value1 + u.Value2 + new Fld().Field; } }
}", "Fld.cs"),
    };

    // Whatever else: enums, attributes, an entry point, generics that import each other, inlined members used before and
    // after their declaration.
    private static (string, string)[] Misc() => new[] {
      (@"using System.Runtime.CompilerServices;
[assembly: System.Reflection.AssemblyTitle(""one"")]
namespace N {
  public enum Colour { Red, Green }
  public class Inl {
    public int Backing;
    public int Prop { [MethodImpl(MethodImplOptions.AggressiveInlining)] get { return Backing + 1; } }
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public int Twice(int x) { return x * 2; }
    public static int Main() { return new Inl().Prop + new Inl().Twice(1); }
  }
}", "Misc1.cs"),
      (@"[assembly: System.Reflection.AssemblyDescription(""two"")]
namespace N {
  public class Ping<T> { public Pong<T> Other; public int Go(Inl i) { return i.Prop + i.Twice(2) + (int)Colour.Green; } }
  public class Pong<T> { public Ping<T> Other; public Ping<int> Plain; public Ping<string> Text; }
  public class UseInl { public int Go(Inl i) { var j = i; return j.Prop + j.Twice(3) + (j?.Prop ?? 0) + (j?.Twice(4) ?? 0); } }
}", "Misc2.cs"),
      (@"[assembly: System.Reflection.AssemblyCompany(""three"")]
namespace N {
  public class Gen<A, B> { public Gen<B, A> Swap; public Ping<A> P; public Pong<B> Q; public Colour C; public System.Collections.Generic.List<Gen<int, string>> Items; }
  public class Last { public Gen<Last, Inl> G; public Gen<Inl, Last> H; public Colour C = Colour.Red; }
}", "Misc3.cs"),
    };
  }
}
