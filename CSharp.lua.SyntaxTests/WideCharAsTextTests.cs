using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A char from 256 up made at run time ((char)n) and joined with +, put in an interpolation hole, given to string.Join
  /// or string.Concat, written as a char? or in a tuple, or given as a char to Contains, IndexOf or PadLeft was made text by
  /// string.char, which stopped ("value out of range"); its ToString wrote it as its UTF-8 already. A constant control char
  /// joined to text was written as C# writes it ('\u0085'), which Lua cannot read. Each prints in Lua what it prints on .NET:
  /// lengths are left out, as a string is UTF-8 bytes in Lua.
  /// </summary>
  [TestClass]
  public class WideCharAsTextTests {
    [TestMethod]
    public void TestAWideCharMadeAtRunTimeAsText() {
      SameAsNet.Prints(@"
int n = 0x2028 + 0x10;
char c = (char)n;
char? maybe = c;
var chars = new[] { 'a', c, (char)(n + 1) };
Console.WriteLine(""["" + c + ""]"" + $""<{c}>"" + string.Join(""|"", chars) + string.Join(c, ""x"", ""y"") + string.Concat(""a"", c));
char low = (char)(n - 0x2000);
Console.WriteLine(maybe + ""|"" + (char)(n + 2) + low + $""{(char)(n + 3)}"" + ""|"" + (c, 'b') + ""|"" + ""x"".PadLeft(3, c) + ""|"" + ""a"" + c + ""b"");
Console.WriteLine((""q"" + c).Contains(c) + "" "" + (""q"" + c).IndexOf(c) + "" "" + (""a"" + (char)0x0085 + ""b"" == ""a\u0085b""));");
    }
  }
}
