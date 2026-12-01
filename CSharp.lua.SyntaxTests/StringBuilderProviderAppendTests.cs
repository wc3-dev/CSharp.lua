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
  }
}
