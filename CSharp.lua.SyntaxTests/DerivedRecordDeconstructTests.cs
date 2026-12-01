using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A positional record's Deconstruct is the core's, which reads the record's own members. A record derived from another
  /// was given Deconstruct1, as an overload of its base's, which nothing has: its deconstruction stopped the script. Each
  /// prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class DerivedRecordDeconstructTests {
    private const string Members = @"
record Shape(int Sides);
record Square(int Sides, int Size) : Shape(Sides);
sealed record Cube(int Sides, int Size, int Depth) : Square(Sides, Size);
";

    [TestMethod]
    public void TestADerivedRecordIsDeconstructed() {
      SameAsNet.Prints(@"
var a = new Square(4, 1);
var b = a with { Size = 5 };
var (sides, size) = b;
new Shape(3).Deconstruct(out var only);
var (x, y, z) = new Cube(6, 2, 9);
Console.WriteLine(a.Sides + "" "" + a.Size + "" "" + b.Sides + "" "" + b.Size + "" "" + sides + "" "" + size + "" "" + only + "" "" + x + y + z);", Members);
    }
  }
}
