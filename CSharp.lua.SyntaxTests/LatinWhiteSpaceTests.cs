using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Trim(), Split() with no separator, TrimEntries and string.IsNullOrWhiteSpace took only the six ASCII white space
  /// chars, where .NET takes char.IsWhiteSpace's: below 256 these and U+0085 and U+00A0, which a string literal writes as
  /// their UTF-8. Each prints in Lua what it prints on .NET (the lengths are left out: a string is UTF-8 bytes in Lua).
  /// </summary>
  [TestClass]
  public class LatinWhiteSpaceTests {
    [TestMethod]
    public void TestTheWhiteSpaceBelow256() {
      SameAsNet.Prints(@"
var text = "" \u0085 a b\u0085c  "";
Console.WriteLine(""["" + text.Trim() + ""]["" + text.TrimStart() + ""]["" + text.TrimEnd() + ""]"");
Console.WriteLine(string.Join(""|"", text.Split()) + "" "" + string.Join(""|"", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)));
Console.WriteLine(string.Join(""|"", ""x, y\u0085,z"".Split(',', StringSplitOptions.TrimEntries)));
Console.WriteLine(string.IsNullOrWhiteSpace(""  \u0085\t"") + "" "" + string.IsNullOrWhiteSpace("" x"") + "" "" + string.IsNullOrWhiteSpace(""à"")
  + "" "" + char.IsWhiteSpace(' ') + "" "" + char.IsWhiteSpace('\u0085') + "" ["" + ""voilà"".Trim() + ""]"");");
    }
  }
}
