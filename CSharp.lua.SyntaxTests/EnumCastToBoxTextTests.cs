using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// An enum cast to object, Enum or IComparable, or a nullable enum or char cast to object, and then joined to text,
  /// put in a hole, given to string.Format or asked for its ToString, shows its name (or letter), as the enum itself does.
  /// ((Enum)color).ToString() stopped the compiler. An enum kept in a variable of such a type has no type to name it by.
  /// </summary>
  [TestClass]
  public class EnumCastToBoxTextTests {
    [TestMethod]
    public void TestCastEnumsAsText() {
      SameAsNet.Prints("""
Color c = Color.Green;
Color? m = Color.Blue;
Color? n = null;
char? ch = 'q';
Console.WriteLine("x" + (object)m);
Console.WriteLine("x" + (object)n + "|");
Console.WriteLine("x" + (object)c);
Console.WriteLine("x" + (Enum)c);
Console.WriteLine("x" + (IComparable)c);
Console.WriteLine("x" + (object)ch);
Console.WriteLine($"{(Enum)c}");
Console.WriteLine($"{(IComparable)c}");
Console.WriteLine($"{(object)c}");
Console.WriteLine($"{(object)m} {(object)n}|");
Console.WriteLine(((object)m).ToString());
Console.WriteLine(((Enum)c).ToString());
Console.WriteLine(((IComparable)c).ToString());
Console.WriteLine(string.Format("{0} {1} {2}", m, (object)c, (Enum)c));
Console.WriteLine(string.Concat((object)m, (object)c));
Console.WriteLine("x" + (Fl?)Fl.B);
Console.WriteLine(((object)(Fl?)(Fl.A | Fl.B)).ToString());
""", "enum Color { Red, Green, Blue }\n[Flags] enum Fl { None = 0, A = 1, B = 2 }");
    }
  }
}
