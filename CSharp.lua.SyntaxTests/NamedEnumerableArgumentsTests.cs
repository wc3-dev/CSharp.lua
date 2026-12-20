using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Each Enumerable method the compiler writes from a code template (System.xml), called with every argument named in an
  /// order other than the declared one: the extension form (the receiver first, the rest named) and the static form (all named,
  /// the source among them). The templates take their arguments by position, so each must be put in its place. Each prints in
  /// Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class NamedEnumerableArgumentsTests {
    private const string Helpers = @"
class Parity : IEqualityComparer<int> {
  public bool Equals(int a, int b) => a % 2 == b % 2;
  public int GetHashCode(int x) => x % 2;
}
class Down : IComparer<int> {
  public int Compare(int a, int b) => b.CompareTo(a);
}
static class D {
  public static List<int> Xs = new List<int> { 3, 1, 4, 1, 5, 9, 2, 6 };
  public static List<int> Ys = new List<int> { 1, 2, 7, 2 };
  public static List<string> Words = new List<string> { ""pear"", ""fig"", ""apple"", ""kiwi"", ""plum"" };
  public static IEnumerable<int> Gen() { yield return 5; yield return 2; yield return 8; }
  public static string J<T>(IEnumerable<T> e) => string.Join("","", e);
  public static void T(string n, Func<object> f) {
    try {
      var r = f();
      Console.WriteLine(n + "": "" + (r is string s ? s : r is System.Collections.IEnumerable e ? string.Join("","", e.Cast<object>()) : r == null ? ""null"" : r.ToString()));
    } catch (Exception e) { Console.WriteLine(n + "": EX "" + e.GetType().Name); }
  }
}
";

    [TestMethod]
    public void TestFiltersAndProjectionsWithNamedArguments() {
      SameAsNet.Prints(@"
var xs = D.Xs; var ys = D.Ys; var words = D.Words;
D.T(""where"", () => xs.Where(predicate: x => x > 2));
D.T(""where static"", () => Enumerable.Where(predicate: x => x > 2, source: xs));
D.T(""where index"", () => xs.Where(predicate: (x, i) => i % 2 == 0));
D.T(""select"", () => xs.Select(selector: x => x * 2));
D.T(""select static"", () => Enumerable.Select(selector: x => x * 2, source: xs));
D.T(""select index"", () => xs.Select(selector: (x, i) => x * i));
D.T(""select many"", () => words.SelectMany(selector: w => new[] { w.Length, w.Length * 2 }));
D.T(""select many static"", () => Enumerable.SelectMany(selector: (string w) => new[] { w.Length, w.Length * 2 }, source: words));
D.T(""select many index"", () => words.SelectMany(selector: (w, i) => new[] { i, w.Length }));
D.T(""select many result"", () => words.SelectMany(resultSelector: (w, c) => w.Length + """" + c, collectionSelector: w => new[] { w.Substring(0, 1), w.Substring(1, 1) }));
D.T(""select many result static"", () => Enumerable.SelectMany(resultSelector: (string w, string c) => w.Length + """" + c, collectionSelector: (string w) => new[] { w.Substring(0, 1), w.Substring(1, 1) }, source: words));
D.T(""take"", () => xs.Take(count: 3));
D.T(""take static"", () => Enumerable.Take(count: 3, source: xs));
D.T(""take while"", () => xs.TakeWhile(predicate: x => x < 5));
D.T(""take while static"", () => Enumerable.TakeWhile(predicate: x => x < 5, source: xs));
D.T(""take while index"", () => xs.TakeWhile(predicate: (x, i) => i < 3));
D.T(""skip"", () => xs.Skip(count: 5));
D.T(""skip static"", () => Enumerable.Skip(count: 5, source: xs));
D.T(""skip while"", () => xs.SkipWhile(predicate: x => x < 5));
D.T(""skip while static"", () => Enumerable.SkipWhile(predicate: x => x < 5, source: xs));
D.T(""skip while index"", () => xs.SkipWhile(predicate: (x, i) => i < 3));
D.T(""of type"", () => new object[] { 1, ""a"", 2 }.OfType<int>());
D.T(""cast"", () => new object[] { 1, 2 }.Cast<int>());
D.T(""cast static"", () => Enumerable.Cast<int>(source: new object[] { 1, 2 }));
D.T(""of type static"", () => Enumerable.OfType<int>(source: new object[] { 1, ""a"", 2 }));
D.T(""as enumerable"", () => Enumerable.AsEnumerable(source: xs).Count());
D.T(""to array"", () => Enumerable.ToArray(source: xs).Length);
D.T(""to list"", () => Enumerable.ToList(source: xs).Count);
D.T(""reverse"", () => Enumerable.Reverse(source: xs));", Helpers);
    }

    [TestMethod]
    public void TestJoinsAndGroupsWithNamedArguments() {
      SameAsNet.Prints(@"
var xs = D.Xs; var ys = D.Ys; var words = D.Words;
D.T(""join"", () => xs.Join(inner: ys, resultSelector: (a, b) => a + ""-"" + b, innerKeySelector: y => y, outerKeySelector: x => x));
D.T(""join static"", () => Enumerable.Join(resultSelector: (int a, int b) => a + ""-"" + b, innerKeySelector: (int y) => y, outerKeySelector: (int x) => x, inner: ys, outer: xs));
D.T(""join comparer"", () => xs.Join(comparer: new Parity(), resultSelector: (a, b) => a + ""-"" + b, innerKeySelector: y => y, outerKeySelector: x => x, inner: ys));
D.T(""group join"", () => xs.GroupJoin(inner: ys, resultSelector: (a, bs) => a + "":"" + D.J(bs), innerKeySelector: y => y, outerKeySelector: x => x));
D.T(""group join static"", () => Enumerable.GroupJoin(resultSelector: (int a, IEnumerable<int> bs) => a + "":"" + D.J(bs), innerKeySelector: (int y) => y, outerKeySelector: (int x) => x, inner: ys, outer: xs));
D.T(""group join comparer"", () => xs.GroupJoin(comparer: new Parity(), resultSelector: (a, bs) => a + "":"" + D.J(bs), innerKeySelector: y => y, outerKeySelector: x => x, inner: ys));
D.T(""group by"", () => words.GroupBy(keySelector: w => w.Length).Select(g => g.Key + ""="" + D.J(g)));
D.T(""group by static"", () => Enumerable.GroupBy(keySelector: (string w) => w.Length, source: words).Select(g => g.Key + ""="" + D.J(g)));
D.T(""group by comparer"", () => xs.GroupBy(comparer: new Parity(), keySelector: x => x).Select(g => g.Key + ""="" + D.J(g)));
D.T(""group by element"", () => words.GroupBy(elementSelector: w => w.Substring(0, 1), keySelector: w => w.Length).Select(g => g.Key + ""="" + D.J(g)));
D.T(""group by element comparer"", () => xs.GroupBy(comparer: new Parity(), elementSelector: x => x * 10, keySelector: x => x).Select(g => g.Key + ""="" + D.J(g)));
D.T(""group by result"", () => words.GroupBy(resultSelector: (k, g) => k + ""#"" + g.Count(), keySelector: w => w.Length));
D.T(""group by result comparer"", () => xs.GroupBy(comparer: new Parity(), resultSelector: (k, g) => k + ""#"" + g.Count(), keySelector: x => x));
D.T(""group by element result"", () => words.GroupBy(resultSelector: (k, g) => k + ""#"" + D.J(g), elementSelector: w => w.Substring(0, 1), keySelector: w => w.Length));
D.T(""group by element result comparer"", () => xs.GroupBy(comparer: new Parity(), resultSelector: (k, g) => k + ""#"" + D.J(g), elementSelector: x => x * 10, keySelector: x => x));
D.T(""group by element result static"", () => Enumerable.GroupBy(comparer: new Parity(), resultSelector: (int k, IEnumerable<int> g) => k + ""#"" + D.J(g), elementSelector: (int x) => x * 10, keySelector: (int x) => x, source: xs));
D.T(""to dictionary"", () => xs.Distinct().ToDictionary(keySelector: x => x * 2).OrderBy(p => p.Key).Select(p => p.Key + ""="" + p.Value));
D.T(""to dictionary static"", () => Enumerable.ToDictionary(keySelector: (int x) => x * 2, source: xs.Distinct()).OrderBy(p => p.Key).Select(p => p.Key + ""="" + p.Value));
D.T(""to dictionary element"", () => xs.Distinct().ToDictionary(elementSelector: x => ""v"" + x, keySelector: x => x * 2).OrderBy(p => p.Key).Select(p => p.Key + ""="" + p.Value));
D.T(""to dictionary comparer"", () => xs.Skip(1).Take(2).ToDictionary(comparer: new Parity(), keySelector: x => x).OrderBy(p => p.Key).Select(p => p.Key + ""="" + p.Value));
D.T(""to dictionary element comparer"", () => xs.Skip(1).Take(2).ToDictionary(comparer: new Parity(), elementSelector: x => ""v"" + x, keySelector: x => x).OrderBy(p => p.Key).Select(p => p.Key + ""="" + p.Value));
D.T(""to lookup"", () => words.ToLookup(keySelector: w => w.Length).OrderBy(g => g.Key).Select(g => g.Key + ""="" + D.J(g)));
D.T(""to lookup static"", () => Enumerable.ToLookup(keySelector: (string w) => w.Length, source: words).OrderBy(g => g.Key).Select(g => g.Key + ""="" + D.J(g)));
D.T(""to lookup element"", () => words.ToLookup(elementSelector: w => w.Substring(0, 1), keySelector: w => w.Length).OrderBy(g => g.Key).Select(g => g.Key + ""="" + D.J(g)));
D.T(""to lookup comparer"", () => xs.ToLookup(comparer: new Parity(), keySelector: x => x).OrderBy(g => g.Key).Select(g => g.Key + ""="" + D.J(g)));
D.T(""to lookup element comparer"", () => xs.ToLookup(comparer: new Parity(), elementSelector: x => x * 10, keySelector: x => x).OrderBy(g => g.Key).Select(g => g.Key + ""="" + D.J(g)));", Helpers);
    }

    [TestMethod]
    public void TestSetsAndCombinationsWithNamedArguments() {
      SameAsNet.Prints(@"
var xs = D.Xs; var ys = D.Ys; var words = D.Words;
D.T(""concat"", () => xs.Concat(second: ys));
D.T(""concat static"", () => Enumerable.Concat(second: ys, first: xs));
D.T(""zip"", () => xs.Zip(second: ys).Select(p => p.First + ""/"" + p.Second));
D.T(""zip static"", () => Enumerable.Zip(second: ys, first: xs).Select(p => p.First + ""/"" + p.Second));
D.T(""zip result"", () => xs.Zip(resultSelector: (a, b) => a * b, second: ys));
D.T(""zip result static"", () => Enumerable.Zip(resultSelector: (int a, int b) => a * b, second: ys, first: xs));
D.T(""zip three"", () => xs.Zip(third: words, second: ys).Select(t => t.First + t.Second + t.Third));
D.T(""zip three static"", () => Enumerable.Zip(third: words, second: ys, first: xs).Select(t => t.First + t.Second + t.Third));
D.T(""distinct"", () => Enumerable.Distinct(source: xs));
D.T(""distinct comparer"", () => xs.Distinct(comparer: new Parity()));
D.T(""distinct comparer static"", () => Enumerable.Distinct(comparer: new Parity(), source: xs));
D.T(""union"", () => xs.Union(second: ys));
D.T(""union static"", () => Enumerable.Union(second: ys, first: xs));
D.T(""union comparer"", () => xs.Union(comparer: new Parity(), second: ys));
D.T(""intersect"", () => xs.Intersect(second: ys));
D.T(""intersect static"", () => Enumerable.Intersect(second: ys, first: xs));
D.T(""intersect comparer"", () => xs.Intersect(comparer: new Parity(), second: ys));
D.T(""except"", () => xs.Except(second: ys));
D.T(""except static"", () => Enumerable.Except(second: ys, first: xs));
D.T(""except comparer"", () => xs.Except(comparer: new Parity(), second: ys));
D.T(""sequence equal"", () => xs.SequenceEqual(second: xs.ToList()));
D.T(""sequence equal static"", () => Enumerable.SequenceEqual(second: ys, first: xs));
D.T(""sequence equal comparer"", () => new[] { 1, 2 }.SequenceEqual(comparer: new Parity(), second: new[] { 3, 4 }));
D.T(""default if empty"", () => new int[0].DefaultIfEmpty(defaultValue: 7));
D.T(""default if empty static"", () => Enumerable.DefaultIfEmpty(defaultValue: 7, source: xs.Take(1)));
D.T(""default if empty plain"", () => Enumerable.DefaultIfEmpty(source: new int[0]));", Helpers);
    }

    [TestMethod]
    public void TestElementsAndTestsWithNamedArguments() {
      SameAsNet.Prints(@"
var xs = D.Xs; var ys = D.Ys; var words = D.Words;
D.T(""first"", () => Enumerable.First(source: xs));
D.T(""first predicate"", () => xs.First(predicate: x => x > 3));
D.T(""first predicate static"", () => Enumerable.First(predicate: x => x > 3, source: xs));
D.T(""first or default"", () => Enumerable.FirstOrDefault(source: xs));
D.T(""first or default predicate"", () => xs.FirstOrDefault(predicate: x => x > 100));
D.T(""first or default value"", () => xs.FirstOrDefault(defaultValue: -1));
D.T(""first or default value empty"", () => new int[0].FirstOrDefault(defaultValue: -1));
D.T(""first or default predicate value"", () => xs.FirstOrDefault(defaultValue: -1, predicate: x => x > 100));
D.T(""first or default predicate value static"", () => Enumerable.FirstOrDefault(defaultValue: -1, predicate: x => x > 100, source: xs));
D.T(""last"", () => Enumerable.Last(source: xs));
D.T(""last predicate"", () => xs.Last(predicate: x => x < 3));
D.T(""last or default predicate"", () => xs.LastOrDefault(predicate: x => x > 100));
D.T(""last or default value"", () => new int[0].LastOrDefault(defaultValue: -2));
D.T(""last or default predicate value"", () => xs.LastOrDefault(defaultValue: -2, predicate: x => x > 100));
D.T(""single"", () => Enumerable.Single(source: new[] { 4 }));
D.T(""single predicate"", () => xs.Single(predicate: x => x == 9));
D.T(""single or default predicate"", () => xs.SingleOrDefault(predicate: x => x == 100));
D.T(""single or default value"", () => new int[0].SingleOrDefault(defaultValue: -3));
D.T(""single or default two matches"", () => xs.SingleOrDefault(predicate: x => x == 1));
D.T(""single or default two matches value"", () => xs.SingleOrDefault(defaultValue: -3, predicate: x => x == 1));
D.T(""single or default predicate value"", () => xs.SingleOrDefault(defaultValue: -3, predicate: x => x == 100));
D.T(""element at"", () => xs.ElementAt(index: 2));
D.T(""element at static"", () => Enumerable.ElementAt(index: 2, source: xs));
D.T(""element at or default"", () => xs.ElementAtOrDefault(index: 99));
D.T(""element at or default static"", () => Enumerable.ElementAtOrDefault(index: 1, source: xs));
D.T(""any"", () => Enumerable.Any(source: xs));
D.T(""any predicate"", () => xs.Any(predicate: x => x > 8));
D.T(""any predicate static"", () => Enumerable.Any(predicate: x => x > 80, source: xs));
D.T(""all"", () => xs.All(predicate: x => x > 0));
D.T(""all static"", () => Enumerable.All(predicate: x => x > 5, source: xs));
D.T(""count"", () => Enumerable.Count(source: xs));
D.T(""count predicate"", () => xs.Count(predicate: x => x == 1));
D.T(""count predicate static"", () => Enumerable.Count(predicate: x => x > 3, source: xs));
D.T(""contains"", () => xs.Contains(value: 9));
D.T(""contains static"", () => Enumerable.Contains(value: 10, source: xs));
D.T(""contains comparer"", () => xs.Contains(comparer: new Parity(), value: 100));
D.T(""contains comparer static"", () => Enumerable.Contains(comparer: new Parity(), value: 101, source: ys));", Helpers);
    }

    [TestMethod]
    public void TestAggregatesWithNamedArguments() {
      SameAsNet.Prints(@"
var xs = D.Xs; var ys = D.Ys; var words = D.Words;
D.T(""aggregate"", () => xs.Aggregate(func: (a, b) => a * 10 + b % 10));
D.T(""aggregate static"", () => Enumerable.Aggregate(func: (int a, int b) => a - b, source: xs));
D.T(""aggregate seed"", () => xs.Aggregate(func: (a, b) => a + b, seed: 100));
D.T(""aggregate seed static"", () => Enumerable.Aggregate(func: (string a, int b) => a + b, seed: ""s"", source: xs));
D.T(""aggregate result"", () => xs.Aggregate(resultSelector: a => ""r"" + a, func: (a, b) => a + b, seed: 100));
D.T(""aggregate result static"", () => Enumerable.Aggregate(resultSelector: (int a) => ""r"" + a, func: (int a, int b) => a + b, seed: 100, source: xs));
D.T(""sum"", () => xs.Sum(selector: x => x * 2));
D.T(""sum static"", () => Enumerable.Sum(selector: (int x) => x + 0.5, source: xs));
D.T(""sum plain"", () => Enumerable.Sum(source: xs));
D.T(""average"", () => xs.Average(selector: x => x));
D.T(""average static"", () => Enumerable.Average(selector: (int x) => x * 2.0, source: xs));
D.T(""average plain"", () => Enumerable.Average(source: xs));
D.T(""average nullable"", () => xs.Average(selector: x => (int?)x));
D.T(""min"", () => Enumerable.Min(source: xs));
D.T(""min selector"", () => xs.Min(selector: x => x * 3));
D.T(""min selector static"", () => Enumerable.Min(selector: (int x) => x * 0.5, source: xs));
D.T(""min selector string"", () => words.Min(selector: w => w.Length));
D.T(""min selector text"", () => words.Min(selector: w => w));
D.T(""min selector long"", () => xs.Min(selector: x => (long)x * 2));
D.T(""min comparer"", () => xs.Min(comparer: new Down()));
D.T(""max"", () => Enumerable.Max(source: xs));
D.T(""max selector"", () => xs.Max(selector: x => x * 3));
D.T(""max selector static"", () => Enumerable.Max(selector: (int x) => x * 0.5, source: xs));
D.T(""max selector text"", () => words.Max(selector: w => w));
D.T(""max selector nullable"", () => xs.Max(selector: x => (int?)x));
D.T(""max comparer"", () => xs.Max(comparer: new Down()));
D.T(""min by"", () => words.MinBy(keySelector: w => w.Length));
D.T(""min by static"", () => Enumerable.MinBy(keySelector: (string w) => w.Length, source: words));
D.T(""min by comparer"", () => words.MinBy(comparer: new Down(), keySelector: w => w.Length));
D.T(""max by"", () => words.MaxBy(keySelector: w => w.Length));
D.T(""max by static"", () => Enumerable.MaxBy(keySelector: (string w) => w.Length, source: words));
D.T(""max by comparer"", () => words.MaxBy(comparer: new Down(), keySelector: w => w.Length));", Helpers);
    }

    [TestMethod]
    public void TestOrderingWithNamedArguments() {
      SameAsNet.Prints(@"
var xs = D.Xs; var ys = D.Ys; var words = D.Words;
D.T(""order by"", () => words.OrderBy(keySelector: w => w.Length));
D.T(""order by static"", () => Enumerable.OrderBy(keySelector: (string w) => w.Length, source: words));
D.T(""order by comparer"", () => xs.OrderBy(comparer: new Down(), keySelector: x => x));
D.T(""order by comparer static"", () => Enumerable.OrderBy(comparer: new Down(), keySelector: (int x) => x, source: xs));
D.T(""order by descending"", () => words.OrderByDescending(keySelector: w => w.Length));
D.T(""order by descending comparer"", () => xs.OrderByDescending(comparer: new Down(), keySelector: x => x));
D.T(""order"", () => Enumerable.Order(source: xs));
D.T(""order comparer"", () => xs.Order(comparer: new Down()));
D.T(""order comparer static"", () => Enumerable.Order(comparer: new Down(), source: xs));
D.T(""order descending"", () => Enumerable.OrderDescending(source: xs));
D.T(""order descending comparer"", () => xs.OrderDescending(comparer: new Down()));
D.T(""then by"", () => words.OrderBy(w => w.Length).ThenBy(keySelector: w => w));
D.T(""then by static"", () => Enumerable.ThenBy(keySelector: (string w) => w, source: words.OrderBy(w => w.Length)));
D.T(""then by comparer"", () => words.OrderBy(w => w.Length).ThenBy(comparer: StringComparer.Ordinal, keySelector: w => w));
D.T(""then by descending"", () => words.OrderBy(w => w.Length).ThenByDescending(keySelector: w => w));
D.T(""then by descending comparer"", () => words.OrderBy(w => w.Length).ThenByDescending(comparer: StringComparer.Ordinal, keySelector: w => w));", Helpers);
    }
  }
}
