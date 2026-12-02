using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// float.Parse and double.Parse made their value a float by adding 0.0, which turned -0.0 into 0.0, so a parsed negative
  /// zero lost its sign; and "-0", which Lua reads as the integer 0, was never given one. Each prints in Lua what it prints
  /// on .NET.
  /// </summary>
  [TestClass]
  public class NegativeZeroParseTests {
    private const string Show = @"
static class Show {
  public static string Sign(double x) => x + "" "" + (1 / x < 0 ? ""negative"" : ""positive"") + "" "" + (x == 0.0) + "" "" + x.Equals(0.0) + "" "" + x.CompareTo(0.0);
}
";

    [TestMethod]
    public void TestANegativeZeroParsed() {
      SameAsNet.Prints(@"
Console.WriteLine(Show.Sign(float.Parse(""-0.0"")));
Console.WriteLine(Show.Sign(float.Parse(""-0"")));
Console.WriteLine(Show.Sign(double.Parse(""-0.0"")));
Console.WriteLine(Show.Sign(double.Parse("" -0 "")));
Console.WriteLine(Show.Sign(double.Parse(""0"")));
Console.WriteLine(float.TryParse(""-0.0"", out var f) + "" "" + Show.Sign(f));
Console.WriteLine(double.TryParse(""-0"", out var d) + "" "" + Show.Sign(d));
Console.WriteLine(Show.Sign(Convert.ToSingle(""-0.0"")) + "" "" + Show.Sign(Convert.ToDouble(""-0"")));
Console.WriteLine(Show.Sign(-0.0) + "" "" + (-0.0).ToString() + "" "" + double.Parse(""-2.5""));", Show);
    }
  }
}
