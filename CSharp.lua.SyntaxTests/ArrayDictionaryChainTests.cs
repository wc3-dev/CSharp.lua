using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The core's ArrayDictionary (a Dictionary or HashSet with a comparer, or with keys of their own GetHashCode) lost the keys
  /// that share a hash code with a key that was removed: they could not be found, removed, or were added twice. Each prints in
  /// Lua what it prints on .NET, with the codes colliding (Id % 3, and one code for all).
  /// </summary>
  [TestClass]
  public class ArrayDictionaryChainTests {
    private const string Helpers = @"
class Mod3 {
  public int Id;
  public Mod3(int id) { Id = id; }
  public override bool Equals(object other) => other is Mod3 k && k.Id == Id;
  public override int GetHashCode() => Id % 3;
  public override string ToString() => ""M"" + Id;
}
class Same {
  public int Id;
  public Same(int id) { Id = id; }
  public override bool Equals(object other) => other is Same k && k.Id == Id;
  public override int GetHashCode() => 7;
  public override string ToString() => ""S"" + Id;
}
static class L {
  public static string Show<T>(Dictionary<T, string> d) => d.Count + "":"" + string.Join("","", d.Select(p => p.Key + ""="" + p.Value));
  public static string Show<T>(HashSet<T> s) => s.Count + "":"" + string.Join("","", s);
}
";

    [TestMethod]
    public void TestRemovesFromTheFrontMiddleAndEndOfAChain() {
      SameAsNet.Prints(@"
var d = new Dictionary<Mod3, string>();
for (var i = 1; i <= 9; i++) { d[new Mod3(i)] = ""v"" + i; }
Console.WriteLine(L.Show(d));
Console.WriteLine(d.Remove(new Mod3(1)) + "" "" + d.Remove(new Mod3(4)) + "" "" + d.Remove(new Mod3(7)) + "" "" + d.Remove(new Mod3(7)));
Console.WriteLine(L.Show(d) + "" "" + d.ContainsKey(new Mod3(1)) + d.ContainsKey(new Mod3(4)) + d.ContainsKey(new Mod3(10)));
Console.WriteLine(d.Remove(new Mod3(5)) + "" "" + d.Remove(new Mod3(2)) + "" "" + d.Remove(new Mod3(8)) + "" "" + L.Show(d));
Console.WriteLine(d.TryGetValue(new Mod3(3), out var v3) + "" "" + v3 + "" "" + d.TryGetValue(new Mod3(6), out var v6) + "" "" + v6 + "" "" + d.TryGetValue(new Mod3(2), out var v2) + "" "" + (v2 ?? ""null""));
d[new Mod3(4)] = ""again"";
d[new Mod3(10)] = ""ten"";
d[new Mod3(1)] = ""one"";
try { d.Add(new Mod3(3), ""dup""); } catch (ArgumentException) { Console.WriteLine(""dup refused""); }
Console.WriteLine(L.Show(d) + "" "" + d[new Mod3(10)] + "" "" + d[new Mod3(3)]);
var same = new Dictionary<Same, string>();
for (var i = 1; i <= 6; i++) { same[new Same(i)] = ""s"" + i; }
same.Remove(new Same(3));
same.Remove(new Same(1));
same.Remove(new Same(6));
Console.WriteLine(L.Show(same) + "" "" + same.ContainsKey(new Same(2)) + same.ContainsKey(new Same(4)) + same.ContainsKey(new Same(5)) + same.ContainsKey(new Same(3)));
same[new Same(3)] = ""x"";
same[new Same(9)] = ""y"";
same[new Same(2)] = ""z"";
Console.WriteLine(L.Show(same));", Helpers);
    }

    [TestMethod]
    public void TestRemovesWhileGoingThroughAndRemoveWhere() {
      SameAsNet.Prints(@"
var d = new Dictionary<Mod3, string>();
for (var i = 1; i <= 12; i++) { d[new Mod3(i)] = ""v"" + i; }
foreach (var pair in d.ToList()) { if (pair.Key.Id % 2 == 0) { d.Remove(pair.Key); } }
Console.WriteLine(L.Show(d));
foreach (var key in d.Keys.ToList()) { if (key.Id % 3 == 1) { d.Remove(key); } }
Console.WriteLine(L.Show(d) + "" "" + d.ContainsKey(new Mod3(9)) + d.ContainsKey(new Mod3(5)));
var set = new HashSet<Same>();
for (var i = 1; i <= 10; i++) { set.Add(new Same(i)); }
Console.WriteLine(set.RemoveWhere(s => s.Id % 3 == 0) + "" "" + L.Show(set));
Console.WriteLine(set.Contains(new Same(4)) + "" "" + set.Contains(new Same(6)) + "" "" + set.Add(new Same(6)) + "" "" + set.Add(new Same(4)) + "" "" + L.Show(set));
var third = new HashSet<Mod3>();
for (var i = 1; i <= 10; i++) { third.Add(new Mod3(i)); }
Console.WriteLine(third.RemoveWhere(s => s.Id % 3 == 1) + "" "" + L.Show(third) + "" "" + third.Contains(new Mod3(5)));", Helpers);
    }

    [TestMethod]
    public void TestClearBetweenAndAddAgain() {
      SameAsNet.Prints(@"
var d = new Dictionary<Mod3, string>();
for (var i = 1; i <= 6; i++) { d[new Mod3(i)] = ""a"" + i; }
d.Remove(new Mod3(3));
d.Remove(new Mod3(1));
d.Clear();
Console.WriteLine(L.Show(d) + "" "" + d.ContainsKey(new Mod3(4)));
for (var i = 6; i >= 1; i--) { d[new Mod3(i)] = ""b"" + i; }
d.Remove(new Mod3(4));
Console.WriteLine(L.Show(d) + "" "" + d.ContainsKey(new Mod3(1)) + d.ContainsKey(new Mod3(4)));
d.Clear();
d.Clear();
d[new Mod3(2)] = ""c"";
d[new Mod3(5)] = ""d"";
d.Remove(new Mod3(2));
Console.WriteLine(L.Show(d) + "" "" + d.ContainsKey(new Mod3(5)));
var set = new HashSet<Same>(new[] { new Same(1), new Same(2), new Same(3) });
set.Remove(new Same(2));
set.Clear();
set.Add(new Same(5));
set.Add(new Same(6));
set.Remove(new Same(5));
set.Add(new Same(7));
Console.WriteLine(L.Show(set) + "" "" + set.Contains(new Same(6)) + set.Contains(new Same(7)) + set.Contains(new Same(5)));", Helpers);
    }

    [TestMethod]
    public void TestALongRandomRunOfAddsAndRemoves() {
      SameAsNet.Prints(@"
var seed = 12345;
int Next(int n) { seed = (seed * 75 + 74) % 65537; return seed % n; }
var a = new Dictionary<Mod3, string>();
var b = new Dictionary<Same, string>();
var c = new HashSet<Mod3>();
var lines = new List<string>();
for (var step = 0; step < 400; step++) {
  var id = Next(14);
  var op = Next(3);
  string result;
  if (op == 0) {
    a[new Mod3(id)] = ""v"" + step; b[new Same(id)] = ""v"" + step; result = c.Add(new Mod3(id)).ToString();
  } else if (op == 1) {
    result = a.Remove(new Mod3(id)) + "","" + b.Remove(new Same(id)) + "","" + c.Remove(new Mod3(id));
  } else {
    result = a.ContainsKey(new Mod3(id)) + "","" + b.ContainsKey(new Same(id)) + "","" + c.Contains(new Mod3(id));
  }
  if (step % 97 == 96) { a.Clear(); b.Clear(); c.Clear(); }
  if (step % 53 == 0) { c.RemoveWhere(m => m.Id % 5 == 0); }
  lines.Add(step + "" "" + op + "" "" + id + "" "" + result + "" "" + L.Show(a) + "" "" + L.Show(b) + "" "" + L.Show(c));
}
Console.WriteLine(string.Join(""\n"", lines));", Helpers);
    }
  }
}
