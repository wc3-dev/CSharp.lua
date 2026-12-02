using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A StringComparison that is none of the six was taken as one (by whether it is odd) where .NET throws
  /// ArgumentException: after a null argument's ArgumentNullException and before an index out of range. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class BadStringComparisonTests {
    private const string Show = @"
static class Show {
  public static string Of<T>(Func<T> f) {
    try { return f()?.ToString() ?? ""null""; }
    catch (Exception e) { return e.GetType().Name; }
  }
}
";

    [TestMethod]
    public void TestAStringComparisonThatIsNoneOfTheSix() {
      SameAsNet.Prints(@"
foreach (var c in new[] { (StringComparison)9, (StringComparison)(-1), StringComparison.OrdinalIgnoreCase }) {
  Console.WriteLine(string.Join("","", new[] {
    Show.Of(() => ""abc"".Contains(""B"", c)), Show.Of(() => ""abc"".Contains('b', c)), Show.Of(() => ""abc"".Contains((string)null, c)),
    Show.Of(() => ""abc"".IndexOf(""B"", c)), Show.Of(() => ""abc"".IndexOf(""b"", 9, c)), Show.Of(() => ""abc"".IndexOf((string)null, 0, 1, c)),
    Show.Of(() => ""abc"".IndexOf('B', c)), Show.Of(() => ""abc"".LastIndexOf(""B"", c)), Show.Of(() => """".LastIndexOf(""a"", 0, 0, c)),
    Show.Of(() => ""abc"".StartsWith(""A"", c)), Show.Of(() => ""abc"".EndsWith(""C"", c)), Show.Of(() => ""abc"".Replace(""B"", ""x"", c)),
    Show.Of(() => string.Equals(""a"", ""A"", c)), Show.Of(() => ""a"".Equals(""A"", c)), Show.Of(() => string.Compare(""a"", ""A"", c)) }));
}", Show);
    }
  }
}
