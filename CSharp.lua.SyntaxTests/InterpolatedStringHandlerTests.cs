using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// An interpolated string given to a handler of the program's own ([InterpolatedStringHandler]) makes the handler and
  /// calls its AppendLiteral and AppendFormatted in the order written, each hole read when its turn comes. The Lua gave
  /// the method the string itself, so the handler's text was nil. It now makes the handler as C# does. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class InterpolatedStringHandlerTests {
    private const string Members = @"
using System.Runtime.CompilerServices;

[InterpolatedStringHandler]
public ref struct H {
  public string Text;
  public H(int literalLength, int formattedCount) { Text = ""("" + literalLength + "","" + formattedCount + "")""; }
  public void AppendLiteral(string s) => Text += s;
  public void AppendFormatted<T>(T value) => Text += ""["" + value + ""]"";
  public void AppendFormatted(int value, int alignment) => Text += ""<"" + value + "":"" + alignment + "">"";
  public void AppendFormatted(double value, string format) => Text += ""{"" + value.ToString(format) + ""}"";
}

[InterpolatedStringHandler]
public sealed class Log {
  public static string Seen = """";
  public System.Text.StringBuilder Builder = new System.Text.StringBuilder();
  public Log(int literalLength, int formattedCount) { }
  public void AppendLiteral(string s) { Seen += ""L""; Builder.Append(s); }
  public void AppendFormatted(object value) { Seen += ""F""; Builder.Append(value); }
}

static class Takes {
  public static string Take(H handler) => handler.Text;
  public static string TakeLog(Log log) => log.Builder.ToString();
  public static int Next(string tag) { Log.Seen += tag; return tag.Length; }
}
";

    [TestMethod]
    public void TestAHandlerOfTheProgramsOwnIsMade() {
      SameAsNet.Prints(@"
var n = 5;
Console.WriteLine(Takes.Take($""e{n}""));
Console.WriteLine(Takes.Take($""a{n,3}b{2.5:F2}c{""s""}""));
Console.WriteLine(Takes.Take($""line\u2028{n}"") == ""(5,1)line\u2028[5]"");
Console.WriteLine(Takes.Take($""{n}"") + "" "" + Takes.Take($""plain""));
Console.WriteLine(Takes.TakeLog($""x{Takes.Next(""aa"")}y{Takes.Next(""b"")}"") + "" "" + Log.Seen);
string text = $""s{n}"";
Console.WriteLine(text);", Members);
    }
  }
}
