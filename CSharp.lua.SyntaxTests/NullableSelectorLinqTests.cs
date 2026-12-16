using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Max and Min with a selector to a nullable (xs.Max(x => (int?)x.Level)) of an empty sequence of numbers or structs threw
  /// "NoElements" where .NET gives null; with nulls among the values they leave them out. Sum and Average of a nullable
  /// selector, or of a sequence of nullables, stopped on the first null; MinBy and MaxBy took a null key for the least.
  /// </summary>
  [TestClass]
  public class NullableSelectorLinqTests {
    private const string Helpers = """
struct V { public int Level; public int? NL; public long? LL; public double? DL; public string Name; }
static class H {
  public static void T(string n, Func<object> f) { try { var r = f(); Console.WriteLine(n + ": " + (r == null ? "null" : r.ToString())); } catch (Exception e) { Console.WriteLine(n + ": EX " + e.GetType().Name); } }
  public static IEnumerable<V> Gen(bool any) { if (any) { yield return new V { Level = 2, NL = 2, LL = 5L, DL = 1.5, Name = "b" }; yield return new V { Level = 7 }; yield return new V { Level = 9, NL = 9, LL = 1L, DL = 0.5, Name = "a" }; } }
}
""";

    [TestMethod]
    public void TestMaxAndMinOfNullables() {
      SameAsNet.Prints("""
var none = H.Gen(false);
var some = H.Gen(true);
var ints = new List<int>();
H.T("none max", () => none.Max(x => (int?)x.Level));
H.T("none min", () => none.Min(x => (int?)x.Level));
H.T("none max NL", () => none.Max(x => x.NL));
H.T("none min LL", () => none.Min(x => x.LL));
H.T("none max DL", () => none.Max(x => x.DL));
H.T("none max name", () => none.Max(x => x.Name));
H.T("ints max", () => ints.Max(x => (int?)x));
H.T("ints min", () => ints.Min(x => (long?)x));
H.T("select max", () => some.Where(x => x.Level > 100).Select(x => x.Level).Max(x => (int?)x));
H.T("array max", () => new V[0].Max(x => x.NL));
H.T("some max NL", () => some.Max(x => x.NL));
H.T("some min NL", () => some.Min(x => x.NL));
H.T("some max LL", () => some.Max(x => x.LL));
H.T("some min DL", () => some.Min(x => x.DL));
H.T("some max name", () => some.Max(x => x.Name));
H.T("all null", () => new[] { new V(), new V() }.Max(x => x.NL));
H.T("all null min", () => new[] { new V(), new V() }.Min(x => x.NL));
H.T("negatives", () => new[] { new V { NL = -3 }, new V { NL = -1 } }.Max(x => x.NL));
H.T("zero", () => new[] { new V { NL = 0 }, new V() }.Min(x => x.NL));
H.T("cond", () => some.Max(x => x.Level > 3 ? x.Level : (int?)null));
H.T("direct empty", () => new List<int?>().Max());
H.T("direct", () => new List<int?> { null, 3, 9, null }.Min());
H.T("int empty", () => none.Max(x => x.Level));
H.T("int empty min", () => none.Min(x => x.Level));
H.T("named max", () => none.Max(selector: x => x.NL));
H.T("named min", () => some.Min(selector: x => x.NL));
H.T("named select", () => string.Join(",", some.Select(selector: x => x.Level)));
H.T("named where", () => some.Where(predicate: x => x.Level > 2).Count());
H.T("named sum", () => some.Sum(selector: x => x.Level));
""", Helpers);
    }

    [TestMethod]
    public void TestSumAverageAndMinMaxByOfNullables() {
      SameAsNet.Prints("""
var none = H.Gen(false);
var some = H.Gen(true);
var nulls = new[] { new V(), new V { Level = 2 } };
H.T("avg NL", () => some.Average(x => x.NL));
H.T("avg LL", () => some.Average(x => x.LL));
H.T("avg DL", () => some.Average(x => x.DL));
H.T("avg empty NL", () => none.Average(x => x.NL));
H.T("avg empty DL", () => none.Average(x => x.DL));
H.T("avg nulls", () => nulls.Average(x => x.NL));
H.T("avg int empty", () => none.Average(x => x.Level));
H.T("avg int", () => some.Average(x => x.Level));
H.T("sum NL", () => some.Sum(x => x.NL));
H.T("sum LL", () => some.Sum(x => x.LL));
H.T("sum DL", () => some.Sum(x => x.DL));
H.T("sum empty NL", () => none.Sum(x => x.NL));
H.T("sum nulls", () => nulls.Sum(x => x.NL));
H.T("sum int empty", () => none.Sum(x => x.Level));
H.T("sum int", () => some.Sum(x => x.Level));
H.T("maxby", () => some.MaxBy(x => x.NL).Level);
H.T("minby", () => some.MinBy(x => x.NL).Level);
H.T("maxby nulls", () => nulls.MaxBy(x => x.NL).Level);
H.T("minby nulls", () => nulls.MinBy(x => x.NL).Level);
H.T("maxby name", () => some.MaxBy(x => x.Name).Level);
H.T("minby name", () => some.MinBy(x => x.Name).Level);
H.T("minby Level", () => some.MinBy(x => x.Level).Level);
""", Helpers);
    }
  }
}
