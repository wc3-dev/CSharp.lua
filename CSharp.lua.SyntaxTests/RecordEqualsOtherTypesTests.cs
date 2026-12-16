using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A record that also implements IEquatable&lt;int&gt; (or string, bool) with an Equals of its own: that method took the
  /// name of the record's own Equals, so two equal records were unequal through IEquatable&lt;R&gt;, object.Equals, a
  /// HashSet and a comparer. Equals tells the two by the type of its argument. object.Equals on a record was false for
  /// equal records.
  /// </summary>
  [TestClass]
  public class RecordEqualsOtherTypesTests {
    private const string Records = """
record R(int X) : IEquatable<int> { public bool Equals(int other) => X == other; }
record R2(int X, string S) : IEquatable<int>, IEquatable<string> { public bool Equals(int other) => X == other; public bool Equals(string other) => S == other; }
record B(int Y) : IEquatable<bool> { public bool Equals(bool other) => other == (Y > 0); }
record D(int Y, int Z) : R(Y) { }
record struct RS(int X) : IEquatable<int> { public bool Equals(int other) => X == other; }
record P(int X);
class C : IEquatable<C>, IEquatable<int> { public int V; public bool Equals(C o) => o != null && V == o.V; public bool Equals(int o) => V == o; public override bool Equals(object o) => o is C c && Equals(c); public override int GetHashCode() => V; }
class C2 : IEquatable<int>, IEquatable<string> { public int V; public bool Equals(int o) => V == o; public bool Equals(string o) => V.ToString() == o; }
class C3 : IEquatable<int> { public int V; public bool Equals(int o) => V == o; }
""";

    [TestMethod]
    public void TestRecordWithEqualsOfAnotherType() {
      SameAsNet.Prints("""
var a = new R(1); var b = new R(1); var c = new R(2);
IEquatable<R> ea = a;
Console.WriteLine(ea.Equals(b));
Console.WriteLine(ea.Equals(c));
Console.WriteLine(a.Equals(b));
Console.WriteLine(a.Equals(c));
Console.WriteLine(a.Equals(1));
Console.WriteLine(a.Equals(2));
Console.WriteLine(a == b);
Console.WriteLine(a.Equals((object)b));
IEquatable<int> ei = a;
Console.WriteLine(ei.Equals(1));
Console.WriteLine(ei.Equals(5));
Console.WriteLine(object.Equals(a, b));
Console.WriteLine(a.GetHashCode() == b.GetHashCode());
Console.WriteLine(EqualityComparer<R>.Default.Equals(a, b));
Console.WriteLine(new HashSet<R> { a }.Contains(b));
Console.WriteLine(new List<R> { a }.Contains(b));
var r2 = new R2(1, "q"); var r3 = new R2(1, "q");
IEquatable<R2> e2 = r2;
Console.WriteLine(e2.Equals(r3));
Console.WriteLine(r2.Equals(1));
Console.WriteLine(r2.Equals("q"));
Console.WriteLine(r2.Equals("z"));
Console.WriteLine(r2.Equals(r3));
IEquatable<string> es = r2;
Console.WriteLine(es.Equals("q"));
Console.WriteLine(new B(1).Equals(true));
Console.WriteLine(new B(1).Equals(new B(1)));
Console.WriteLine(new D(1, 2).Equals(new D(1, 2)));
Console.WriteLine(new D(1, 2).Equals(new D(1, 3)));
Console.WriteLine(new D(1, 2).Equals(1));
Console.WriteLine(new RS(3).Equals(new RS(3)));
Console.WriteLine(new RS(3).Equals(3));
Console.WriteLine(new RS(3).Equals(4));
Console.WriteLine(object.Equals(new P(1), new P(1)));
object o = new P(1);
Console.WriteLine(o.Equals(new P(1)));
Console.WriteLine(o.Equals(new P(2)));
Console.WriteLine(o.Equals(5));
var c1 = new C { V = 1 }; var c2 = new C { V = 1 };
IEquatable<C> ec = c1;
Console.WriteLine(ec.Equals(c2));
Console.WriteLine(ec.Equals(new C { V = 2 }));
Console.WriteLine(ec.Equals(null));
IEquatable<int> eci = c1;
Console.WriteLine(eci.Equals(1));
Console.WriteLine(eci.Equals(2));
Console.WriteLine(c1.Equals(2));
Console.WriteLine(c1.Equals(c2));
Console.WriteLine(c1.Equals((object)c2));
Console.WriteLine(new HashSet<C> { c1 }.Contains(c2));
var d = new C2 { V = 3 };
Console.WriteLine(d.Equals(3));
Console.WriteLine(d.Equals("3"));
Console.WriteLine(((IEquatable<int>)d).Equals(3));
Console.WriteLine(((IEquatable<string>)d).Equals("4"));
Console.WriteLine(((IEquatable<int>)new C3 { V = 4 }).Equals(4));
""", Records);
    }
  }
}
