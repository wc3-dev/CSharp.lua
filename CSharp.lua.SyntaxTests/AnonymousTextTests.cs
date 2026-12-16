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

    // Two enums give two shapes, so a name is the right enum's and the objects are of two types; members named like a Lua word or a key
    // the compiler renames, taken over from a member (row.end) or with other letters than ASCII, are written under the key a read uses.
    [TestMethod]
    public void TestShapesOfEnumsAndOfRenamedMembers() {
      SameAsNet.Prints("""
var a = new { Col = Color.Green };
var b = new { Col = Suit.Spades };
Console.WriteLine(a);
Console.WriteLine(b);
Console.WriteLine(a.Equals(b));
Console.WriteLine(a.Equals(new { Col = Color.Green }));
Console.WriteLine(a.GetType() == new { Col = Color.Red }.GetType());
Console.WriteLine(a.GetType() == b.GetType());
Console.WriteLine(new { Col = (Suit?)Suit.Hearts, Other = Color.Red });
Console.WriteLine(new { Col = (Color?)null });
var row = new Row();
var d = new { row.end, row.local, row.@class, row.Ö, row.Name, Name2 = "x" };
Console.WriteLine(d);
Console.WriteLine(d.end + d.local + d.@class + d.Ö);
var e = new { @end = 1, @nil = 2, ToString = 3, @default = 4, __index = 5, @base = 6, GetHashCode = 8 };
Console.WriteLine(e);
Console.WriteLine(e.end + e.nil + e.ToString + e.@default + e.__index + e.@base + e.GetHashCode);
var s = "abc";
var f = new { s.Length, Ö = 'x', Ä = Color.Red, Ü = Suit.Hearts };
Console.WriteLine(f);
Console.WriteLine(f with { Length = 9 });
Console.WriteLine(e.Equals(new { @end = 1, @nil = 2, ToString = 3, @default = 4, __index = 5, @base = 6, GetHashCode = 8 }));
""", """
enum Color { Red, Green }
enum Suit { Hearts, Spades }
class Row { public int end = 3; public int local = 4; public int @class = 5; public int Ö = 6; public string Name = "n"; }
""");
    }
  }
}
