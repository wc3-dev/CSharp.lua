using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A class, struct, record, interface or enum declared inside a record was never made: the compiler listed a class's
  /// nested types among the program's types, but not a record's, so new Outer.Inner() called nil and an enum's member
  /// showed its number. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class TypeInRecordTests {
    private const string Types = @"
record Outer(int Size) {
  public class Inner { public int Three => 3; }
  public struct Pair { public int A; public Pair(int a) { A = a; } }
  public record Shape(int Sides, int Size);
  public enum Kind { A, B }
  public interface IShow { string Show(); }
  public class Shown : IShow { public string Show() => ""shown""; }
  public static class Helper { public static int Two() => 2; }
  public int FromInside() => new Inner().Three + Size;
}

record struct Value(int X) {
  public class Inner { public int Four => 4; }
}
";

    [TestMethod]
    public void TestATypeDeclaredInARecord() {
      SameAsNet.Prints(@"
Console.WriteLine(new Outer.Inner().Three + "" "" + new Outer.Pair(5).A + "" "" + new Outer.Shape(4, 6) + "" "" + Outer.Kind.B);
IShowOf(new Outer.Shown());
Console.WriteLine(Outer.Helper.Two() + "" "" + new Outer(1).FromInside() + "" "" + new Value.Inner().Four);
static void IShowOf(Outer.IShow s) => Console.WriteLine(s.Show());", Types);
    }
  }
}
