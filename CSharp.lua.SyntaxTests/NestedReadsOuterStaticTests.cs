using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A type nested in another read the outer type's private static field by its bare name as a local of the outer chunk, which
  /// does not run the outer type's static constructor: it was nil when the nested type was used before the outer type (C149).
  /// The nested type's own static function now runs the outer's first, for a field the outer sets in its static constructor or
  /// starts with a value that is no constant.
  /// </summary>
  [TestClass]
  public class NestedReadsOuterStaticTests {
    private const string Types = """
class Outer {
  static List<int> Items;
  static int Count = 5;
  static string Name;
  static List<string> Started = new List<string> { "a", "b" };
  static Outer() { Items = new List<int> { 1, 2 }; Name = "n"; }
  public class Inner {
    public static int Total() { return Items.Count + Count; }
    public static string N() { return Name; }
    public static int S() { return Started.Count; }
    public int Instance() { return Items.Count * 10; }
    public static void Add() { Items.Add(9); }
    public class Deep { public static int D() { return Items.Count + Started.Count; } }
  }
}
class OnlyInitializers {
  static Dictionary<string, int> Table = new Dictionary<string, int> { ["x"] = 4 };
  public struct Reader { public static int Get() { return Table["x"]; } }
}
static class Plain {
  static int Seed = 3;
  public class Use { public static int Seed2() { return Seed * 2; } }
}
class Order {
  public static List<string> Log = new List<string>();
  static int Value = Make();
  static int Make() { Log.Add("outer"); return 7; }
  public class Nested { public static int Read() { Log.Add("nested"); return Value; } }
}
""";

    [TestMethod]
    public void TestNestedTypeUsedBeforeTheOuter() {
      SameAsNet.Prints("""
Console.WriteLine(Outer.Inner.Total());
Console.WriteLine(Outer.Inner.N());
Console.WriteLine(Outer.Inner.S());
Console.WriteLine(new Outer.Inner().Instance());
Outer.Inner.Add();
Console.WriteLine(Outer.Inner.Deep.D());
Console.WriteLine(OnlyInitializers.Reader.Get());
Console.WriteLine(Plain.Use.Seed2());
Console.WriteLine(Order.Nested.Read());
Console.WriteLine(string.Join(",", Order.Log));
""", Types);
    }

    // The outer type's own static constructor makes an object of the nested type and reads its statics, and two types are each
    // the other's outer and nested: no loop and no half-made type, in the order .NET runs them.
    [TestMethod]
    public void TestOuterConstructorUsesTheNestedType() {
      SameAsNet.Prints("""
Console.WriteLine(Outer2.Inner2.Read());
Console.WriteLine(Outer2.Inner2.Log());
Console.WriteLine(Outer2.Inner2.Read());
Console.WriteLine(A.NA.Get());
Console.WriteLine(B.NB.Get());
Console.WriteLine(C.NC.Get());
Console.WriteLine(D.ND.Get());
""", """
class Outer2 {
  static List<Inner2> made = new List<Inner2>();
  static int Count;
  static string log = "";
  static Outer2() { log += "O"; Count = 1; made.Add(new Inner2()); Inner2.Hits++; }
  public class Inner2 {
    public static int Hits;
    static int seen = Count + 10;
    public Inner2() { log += "i"; }
    public static int Read() { return Count + made.Count + seen + Hits; }
    public static string Log() { return log; }
  }
}
class A {
  static int x = 5;
  static int ax;
  static A() { ax = B.NB.Get() + 100; }
  public class NA { public static int Get() { return x + ax; } }
}
class B {
  static int y = 7;
  static int by;
  static B() { by = A.NA.Get() + 1000; }
  public class NB { public static int Get() { return y + by; } }
}
class C {
  static int x = 5;
  static int ax;
  static C() { ax = D.ND.Get() + 100; }
  public class NC { public static int Get() { return x + ax; } }
}
class D {
  static int y = 7;
  static int by;
  static D() { by = 1000; }
  public class ND { public static int Get() { return y + by; } }
}
""");
    }
  }
}
