using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// StringBuilder.Append(provider, $"...") takes the interpolated string through a handler of the library. The Lua gave
  /// the provider to Append as the text and stopped (ArgumentNullException). The string is now appended. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class StringBuilderProviderAppendTests {
    [TestMethod]
    public void TestAppendWithAProviderAndAnInterpolatedString() {
      SameAsNet.Prints(@"
var n = 5;
var sb = new StringBuilder(""x"");
sb.Append(System.Globalization.CultureInfo.InvariantCulture, $""a{n}"").Append(System.Globalization.CultureInfo.InvariantCulture, $""{n * 2}b"");
Console.WriteLine(sb.ToString());");
    }

    // The provider is run, once and before the holes, as C# runs it.
    [TestMethod]
    public void TestTheProviderIsRunBeforeTheHoles() {
      SameAsNet.Prints(@"
var sb = new StringBuilder();
sb.Append(Seen.Provider(""p""), $""[{Seen.Value(""h"")}]"");
Console.WriteLine(sb + "" "" + Seen.Log);", @"
static class Seen {
  public static string Log = """";
  public static IFormatProvider Provider(string tag) { Log += tag; return System.Globalization.CultureInfo.InvariantCulture; }
  public static int Value(string tag) { Log += tag; return 7; }
}
");
    }
  }
}
