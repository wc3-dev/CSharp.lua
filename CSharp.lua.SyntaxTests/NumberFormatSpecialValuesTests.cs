using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The sign of zero and the numbers that are not finite in the number formats: $"{-0.0f:F1}" stopped the code with
  /// "attempt to concatenate a nil value (local 'frac')", because -0.0 &lt; 0 is false in Lua and string.format wrote it
  /// as "-0.0", which the pattern for the digits did not match; NaN and the infinities were written as nan and inf (or
  /// -nan). Each value prints in every format, one line to a pair, in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class NumberFormatSpecialValuesTests {
    private const string Members = @"
class Show {
  static readonly string[] Formats = { ""F0"", ""F1"", ""F2"", ""F"", ""N0"", ""N2"", ""N"", ""P0"", ""P1"", ""P"", ""0"", ""0.0"", ""#.##"",
    ""#,##0.00"", ""0%"", ""E2"", ""G"", ""G3"", ""R"", ""D"", """" };

  static string Of(Func<string> write) {
    try {
      return write();
    } catch (Exception e) {
      return ""EXCEPTION "" + e.GetType().Name;
    }
  }

  public static void Row(string name, Func<string, string> write) {
    foreach (var format in Formats) {
      Console.WriteLine(name + "" "" + format + "" => "" + Of(() => write(format)));
    }
  }
}
";

    [TestMethod]
    public void TestFloatsOfZeroAndSmall() {
      SameAsNet.Prints(@"
var names = new[] { ""-0.0f"", ""0f"", ""-0.04f"", ""0.04f"", ""-1.25f"" };
var values = new[] { -0.0f, 0f, -0.04f, 0.04f, -1.25f };
for (var i = 0; i < values.Length; i++) {
  var x = values[i];
  Show.Row(names[i], format => x.ToString(format));
}", Members);
    }

    [TestMethod]
    public void TestDoublesOfZeroAndSmall() {
      SameAsNet.Prints(@"
var names = new[] { ""-0.0"", ""0.0"", ""-0.04"", ""0.04"", ""-1.25"" };
var values = new[] { -0.0, 0.0, -0.04, 0.04, -1.25 };
for (var i = 0; i < values.Length; i++) {
  var x = values[i];
  Show.Row(names[i], format => x.ToString(format));
}", Members);
    }

    [TestMethod]
    public void TestFloatsNotFinite() {
      SameAsNet.Prints(@"
var names = new[] { ""NaN"", ""+Infinity"", ""-Infinity"" };
var values = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
for (var i = 0; i < values.Length; i++) {
  var x = values[i];
  Show.Row(names[i], format => x.ToString(format));
}", Members);
    }

    [TestMethod]
    public void TestDoublesNotFinite() {
      SameAsNet.Prints(@"
var names = new[] { ""NaN"", ""+Infinity"", ""-Infinity"" };
var values = new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity };
for (var i = 0; i < values.Length; i++) {
  var x = values[i];
  Show.Row(names[i], format => x.ToString(format));
}", Members);
    }

    [TestMethod]
    public void TestInterpolatedAndComposite() {
      SameAsNet.Prints(@"
var zero = -0.0f;
Console.WriteLine($""{zero:F1}|{zero:N0}|{zero:P0}|{zero}|"" + string.Format(""{0:F2}"", zero));
Console.WriteLine($""{float.NaN:F1}|{float.PositiveInfinity:N0}|{float.NegativeInfinity:P0}|{float.NaN}|"" + string.Format(""{0:F2}"", float.NaN));");
    }
  }
}
