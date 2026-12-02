using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Spans the core got wrong: new ReadOnlySpan&lt;char&gt;(array, start, length) was the whole array; default(Span&lt;T&gt;)
  /// held one item (null); Span&lt;T&gt;.Empty and ReadOnlySpan&lt;T&gt;.Empty were missing; and a slice, or a span made, that
  /// starts at the end (empty, as Trim of a span of white space gives) was refused, and a slice with a length set a global.
  /// Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class SpanFormsTests {
    private const string Helpers = @"
static class Spans {
  public static string Trimmed(ReadOnlySpan<char> span) => new string(span.Trim().ToArray()) + ""/"" + span.Trim().Length;
}
";

    [TestMethod]
    public void TestSpanFormsOfTheCore() {
      SameAsNet.Prints(@"
var chars = new[] { 'x', 'a', ',', 'b', 'x' };
var part = new ReadOnlySpan<char>(chars, 1, 3);
var whole = new Span<char>(chars, 0, 5);
ReadOnlySpan<char> none = default;
Span<int> noInts = default;
Console.WriteLine(part.Length + "" "" + new string(part.ToArray()) + "" "" + whole.Length + "" "" + whole[4] + "" "" + new ReadOnlySpan<char>(chars, 5, 0).IsEmpty);
Console.WriteLine(none.Length + "" "" + none.IsEmpty + "" "" + noInts.Length + "" "" + ReadOnlySpan<char>.Empty.Length + "" "" + Span<int>.Empty.IsEmpty + "" "" + default(ReadOnlySpan<char>).Length);
Console.WriteLine(part.Slice(3).Length + "" "" + part.Slice(1, 2).Length + "" "" + part.Slice(3, 0).IsEmpty + "" "" + new string(part.Slice(2).ToArray()));
Console.WriteLine(Spans.Trimmed(new[] { ' ', 'q', ' ' }) + "" "" + Spans.Trimmed(new[] { ' ', ' ' }) + "" "" + Spans.Trimmed(new char[0]));
foreach (var c in part) { Console.Write(c); }
Console.WriteLine();", Helpers);
    }
  }
}
