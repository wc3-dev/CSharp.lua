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
  }
}
