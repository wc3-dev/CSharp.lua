using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The compiler keeps a type's methods in locals of the chunk it writes the type in, which the types nested in it see. A
  /// method of a nested type with the name of an outer type's method hid that local there, so owner.Accepts(unit) in the
  /// nested type, on an owner of the outer type, ran the nested type's Accepts (with the owner as its this, or no this at
  /// all for a static one). A call of the outer method from such a type is now made through a local of another name. Each
  /// prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class NestedMethodShadowingTests {
    private const string Members = @"
class GateAreas {
  bool Accepts(int unit) => unit > 5;
  static int Count(int n) => n;
  static string Label(string text) => ""outer "" + text;
  string Name(int unit) => ""outer"" + unit;

  public sealed class Ground {
    public bool Accepts(int unit) => unit > 100;
    public static int Count(int n) => n * 10;
    public string Name(int unit) => ""ground"" + unit;
    public string Check(GateAreas owner, int unit) => owner.Accepts(unit) + "" "" + Accepts(unit) + "" "" + GateAreas.Count(2) + "" "" + Count(2) + "" "" + owner.Name(unit) + "" "" + Name(unit);
    public string Delegates(GateAreas owner) {
      Func<int, bool> outer = owner.Accepts;
      Func<int, bool> own = Accepts;
      Func<int, int> count = GateAreas.Count;
      return outer(7) + "" "" + own(7) + "" "" + count(3);
    }

    public sealed class Deeper {
      public static string Label(string text) => ""deeper "" + text;
      public string Check(GateAreas owner, int unit) => owner.Accepts(unit) + "" "" + GateAreas.Label(""a"") + "" "" + Label(""b"");
    }
  }

  public string Run(int unit) => Accepts(unit) + "" "" + Count(1) + "" "" + Name(unit);
}
";

    [TestMethod]
    public void TestAMethodOfANestedTypeNamedLikeAnOuterOne() {
      SameAsNet.Prints(@"
var areas = new GateAreas();
var ground = new GateAreas.Ground();
Console.WriteLine(ground.Check(areas, 7));
Console.WriteLine(ground.Delegates(areas));
Console.WriteLine(new GateAreas.Ground.Deeper().Check(areas, 7));
Console.WriteLine(areas.Run(7));", Members);
    }
  }
}
