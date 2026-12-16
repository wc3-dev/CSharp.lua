using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// An anonymous object made into text (ToString, a hole, a join, string.Format, a LINQ result) was "System.AnonymousType".
  /// It is .NET's "{ X = 1, Name = bob }": the members in the order written, a char as its letter, an enum as its name,
  /// a null as nothing, and "{ }" for none.
  /// </summary>
  [TestClass]
  public class AnonymousTextTests {
    [TestMethod]
    public void TestAnonymousObjectAsText() {
      SameAsNet.Prints("""
var a = new { X = 1 };
Console.WriteLine(a.ToString());
Console.WriteLine($"{a}");
Console.WriteLine("v=" + a);
Console.WriteLine(string.Format("{0}", a));
var b = new { X = 1, Name = "bob", F = 1.5, C = 'c', B = true, N = (int?)null, Col = Color.Green, MC = (Color?)Color.Red, Z = (char?)'z' };
Console.WriteLine(b.ToString());
Console.WriteLine(string.Join(",", new object[] { a, new { X = 2 } }));
Console.WriteLine(string.Join(",", new[] { a, new { X = 2 } }.AsEnumerable()));
var d = new { Inner = new { Y = 2 }, L = new[] { 1 }.Length };
Console.WriteLine(d);
Console.WriteLine(new { }.ToString());
Console.WriteLine(a.Equals(new { X = 1 }));
object o = a;
Console.WriteLine(o.ToString());
var s = new { X = (string)null };
Console.WriteLine(s.ToString());
var s2 = new { X = (string)null, Y = 1 };
Console.WriteLine(s2.ToString());
foreach (var x in new[] { 1, 2 }.Select(i => new { I = i, Sq = i * i })) Console.WriteLine(x);
Console.WriteLine(new { A = 1, B = new { C = 3 } });
Console.WriteLine(new { Z = 2, A = 1 });
var w = new { P = 1, Q = 'q' };
Console.WriteLine(w with { P = 5 });
""", "enum Color { Red, Green }");
    }
  }
}
