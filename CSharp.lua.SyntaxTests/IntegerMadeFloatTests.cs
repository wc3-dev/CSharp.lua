using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Lua keeps an integer value as an integer, and does integer arithmetic on it: past the integer's range it wraps where
  /// a float grows. Four ways an integer became a float in C# kept it an integer in Lua: an enum cast to float or double,
  /// an integer given to a user-defined conversion that takes a float, the Parse and TryParse of float and double given a
  /// whole number, and an integer element of a collection expression of floats. Each is now a float. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class IntegerMadeFloatTests {
    private const string Members = @"
enum Level { Low = 3, High = 50000 }

sealed class Metres {
  public float Value;
  public Metres(float value) { Value = value; }
  public static implicit operator Metres(float value) => new Metres(value);
  public static explicit operator Metres(double value) => new Metres((float)value);
}

static class Show {
  // Grows past an integer's range, and takes a remainder by zero: both differ between an integer and a float.
  public static string Of(float f) {
    var big = f * f * f * f * f;
    return (big > 0) + "" "" + float.IsNaN(f % 0f);
  }
  public static string Of(double d) {
    var big = d * d * d * d * d;
    return (big > 0) + "" "" + double.IsNaN(d % 0d);
  }
}
";

    [TestMethod]
    public void TestAnIntegerMadeAFloatIsAFloat() {
      SameAsNet.Prints(@"
var level = Level.High;
Console.WriteLine(Show.Of((float)level) + "" "" + Show.Of((double)level));
Metres m = 50000;
int n = 50000;
Metres k = n;
var e = (Metres)n;
Console.WriteLine(Show.Of(m.Value) + "" "" + Show.Of(k.Value) + "" "" + Show.Of(e.Value));
Console.WriteLine(Show.Of(float.Parse(""50000"")) + "" "" + Show.Of(double.Parse(""50000"")));
float.TryParse(""50000"", out var parsed);
double.TryParse(""50000"", out var parsedD);
Console.WriteLine(Show.Of(parsed) + "" "" + Show.Of(parsedD));
List<float> listed = [50000, 2];
float[] array = [50000];
Console.WriteLine(Show.Of(listed[0]) + "" "" + Show.Of(listed.Sum() - 2) + "" "" + Show.Of(array[0]));", Members);
    }
  }
}
