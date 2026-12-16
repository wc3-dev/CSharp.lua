using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The ToString() of a span of char is its text (an empty one is ""), where an empty ReadOnlySpan, a default one and a
  /// Span gave the type's name and one made from an array "System.Char[]"; a span of another type is System.Span&lt;Int32&gt;[3].
  /// </summary>
  [TestClass]
  public class SpanToStringTests {
    [TestMethod]
    public void TestSpanOfCharAsText() {
      SameAsNet.Prints("""
ReadOnlySpan<char> r = "hello".AsSpan();
Console.WriteLine(H.Show(r));
Console.WriteLine(H.Show(r.Slice(1, 3)));
Console.WriteLine(H.Show(r.Slice(5)));
Console.WriteLine(H.Show(new ReadOnlySpan<char>(new[] { 'a', 'b', 'c' })));
Console.WriteLine(H.Show(new ReadOnlySpan<char>(new[] { 'a', 'b', 'c' }, 1, 1)));
Console.WriteLine(H.Show(new ReadOnlySpan<char>(new char[0])));
Console.WriteLine(H.Show(default));
Console.WriteLine(H.Show(ReadOnlySpan<char>.Empty));
Console.WriteLine(H.Show("".AsSpan()));
Console.WriteLine(H.Show("  x ".AsSpan().Trim()));
Console.WriteLine(H.Show("   ".AsSpan().Trim()));
Console.WriteLine("[" + ReadOnlySpan<char>.Empty.ToString() + "]");
ReadOnlySpan<char> d = default;
Console.WriteLine($"[{d.ToString()}]");
Span<char> s = new char[] { 'x', 'y', 'z' };
Console.WriteLine("[" + s.ToString() + "]");
Console.WriteLine("[" + s.Slice(1).ToString() + "]");
Console.WriteLine("[" + s.Slice(3).ToString() + "]");
Console.WriteLine("[" + Span<char>.Empty.ToString() + "]");
Console.WriteLine(new ReadOnlySpan<int>(new[] { 1, 2 }).ToString());
Console.WriteLine(ReadOnlySpan<int>.Empty.ToString());
Console.WriteLine(new Span<int>(new[] { 1, 2, 3 }).ToString());
Console.WriteLine(new ReadOnlySpan<byte>(new byte[] { 1 }).ToString());
""", "static class H { public static string Show(ReadOnlySpan<char> r) => \"[\" + r.ToString() + \"]\"; }\n");
    }
  }
}
