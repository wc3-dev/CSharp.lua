using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A text given where a ReadOnlySpan&lt;char&gt; is wanted (the implicit conversion) was left a bare text, which the core's span
  /// members did not know: an assignment, an argument and a return. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class TextToSpanConversionTests {
    private const string Helpers = @"
static class Spans {
  public static string Describe(ReadOnlySpan<char> span) => span.Length + "":"" + span.ToString() + "":"" + (span.IsEmpty ? ""empty"" : span[0].ToString());
  public static ReadOnlySpan<char> Make() => ""returned"";
  public static ReadOnlySpan<char> Pick(bool first, string a, string b) { if (first) { return a; } return b; }
  public static ReadOnlySpan<char> Arrow(string a) => a;
  public static int Count(ReadOnlySpan<char> span, char c) { var n = 0; foreach (var x in span) { if (x == c) { n++; } } return n; }
}
";

    [TestMethod]
    public void TestATextAssignedToASpan() {
      SameAsNet.Prints(@"
ReadOnlySpan<char> r = ""hello"";
Console.WriteLine(r.Length + "" "" + r.ToString() + "" "" + r[1] + "" "" + r.IsEmpty);
string text = ""world"";
ReadOnlySpan<char> s = text;
Console.WriteLine(s.Length + "" "" + s.Slice(1, 3).ToString() + "" "" + s.Slice(2).Length);
r = text;
Console.WriteLine(r.ToString() + "" "" + r.Trim().Length);
r = ""  padded  "";
Console.WriteLine(r.Trim().ToString() + ""/"" + r.Length);
var n = 0;
foreach (var c in s) { n += c; }
Console.WriteLine(n);
ReadOnlySpan<char> none = """";
Console.WriteLine(none.Length + "" "" + none.IsEmpty + "" "" + none.ToString().Length);
string missing = null;
ReadOnlySpan<char> nothing = missing;
Console.WriteLine(nothing.Length + "" "" + nothing.IsEmpty);
Span<char> own = new[] { 'a', 'b', 'c' };
ReadOnlySpan<char> view = own;
Console.WriteLine(view.Length + "" "" + view.ToString() + "" "" + Spans.Describe(own));", Helpers);
    }

    [TestMethod]
    public void TestATextGivenToASpanParameter() {
      SameAsNet.Prints(@"
Console.WriteLine(Spans.Describe(""abc""));
string text = ""xyz"";
Console.WriteLine(Spans.Describe(text));
Console.WriteLine(Spans.Describe(""""));
Console.WriteLine(Spans.Count(""banana"", 'a') + "" "" + Spans.Count(text, 'y'));
Console.WriteLine(Spans.Describe(text.AsSpan()) + "" "" + Spans.Describe(text.AsSpan(1)));", Helpers);
    }

    [TestMethod]
    public void TestATextReturnedAsASpan() {
      SameAsNet.Prints(@"
Console.WriteLine(Spans.Describe(Spans.Make()));
Console.WriteLine(Spans.Pick(true, ""one"", ""two"").ToString() + "" "" + Spans.Pick(false, ""one"", ""two"").Length);
Console.WriteLine(Spans.Arrow(""arrow"").Slice(1, 2).ToString());
ReadOnlySpan<char> kept = Spans.Make();
Console.WriteLine(kept.Length + "" "" + kept[0]);", Helpers);
    }
  }
}
