using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A Dictionary or HashSet with a comparer, or with keys that have a GetHashCode of their own, is the core's ArrayDictionary: it
  /// listed an empty entry for each removed one, its Clear kept the freed places when no entry was left, and a HashSet of it could
  /// not hold null (the comparer was given the core's stand-in for it). Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class ArrayDictionaryTests {
    private const string Helpers = @"
class Key {
  public int Id;
  public Key(int id) { Id = id; }
  public override bool Equals(object other) => other is Key k && k.Id == Id;
  public override int GetHashCode() => Id;
  public override string ToString() => ""K"" + Id;
}
class NullSafe : IEqualityComparer<string> {
  public bool Equals(string x, string y) => (x ?? ""-"") == (y ?? ""-"");
  public int GetHashCode(string s) => s.Length;
}
";

    [TestMethod]
    public void TestRemovedEntriesAreNotListed() {
      SameAsNet.Prints(@"
var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [""a""] = 1, [""b""] = 2, [""c""] = 3, [""d""] = 4 };
d.Remove(""b"");
d.Remove(""d"");
var seen = new List<string>();
foreach (var pair in d) { seen.Add(pair.Key + pair.Value); }
Console.WriteLine(string.Join("","", seen) + "" "" + d.Count);
Console.WriteLine(string.Join("","", d.Keys) + "" "" + string.Join("","", d.Values));
Console.WriteLine(d.Count() + "" "" + d.ToList().Count + "" "" + d.ToArray().Length + "" "" + string.Join("","", d.Select(p => p.Key)));
Console.WriteLine(string.Join("","", d.OrderBy(p => p.Key).Select(p => p.Value)) + "" "" + d.Sum(p => p.Value) + "" "" + d.Any(p => p.Value == 4));
d[""e""] = 5;
Console.WriteLine(string.Join("","", d.Select(p => p.Key + p.Value)));
var copy = new Dictionary<string, int>(d, StringComparer.Ordinal);
Console.WriteLine(copy.Count + "" "" + string.Join("","", copy.Keys));
var pairs = new KeyValuePair<string, int>[d.Count];
((ICollection<KeyValuePair<string, int>>)d).CopyTo(pairs, 0);
Console.WriteLine(string.Join("","", pairs.Select(p => p.Key + p.Value)));
d.Clear();
Console.WriteLine(d.Count() + "" "" + d.ToList().Count);", Helpers);
    }

    [TestMethod]
    public void TestKeysWithTheirOwnHashCodeListNoEmptyEntry() {
      SameAsNet.Prints(@"
var d = new Dictionary<Key, string>();
for (var i = 1; i <= 6; i++) { d[new Key(i)] = ""v"" + i; }
d.Remove(new Key(2));
d.Remove(new Key(5));
Console.WriteLine(string.Join("","", d.Select(p => p.Key + ""="" + p.Value)));
Console.WriteLine(d.Count + "" "" + d.Keys.Count + "" "" + d.Values.Count);
var set = new HashSet<Key>(new[] { new Key(1), new Key(2), new Key(3), new Key(4) });
set.Remove(new Key(2));
Console.WriteLine(string.Join("","", set) + "" "" + set.Count + "" "" + set.Select(k => k.Id).Sum());
set.RemoveWhere(k => k.Id == 3);
Console.WriteLine(string.Join("","", set.Select(k => k.ToString())));", Helpers);
    }

    [TestMethod]
    public void TestClearForgetsTheFreedPlaces() {
      SameAsNet.Prints(@"
var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [""a""] = 1, [""b""] = 2, [""c""] = 3 };
d.Remove(""a"");
d.Remove(""c"");
d.Remove(""b"");
d.Clear();
d[""x""] = 1;
d[""y""] = 2;
d[""z""] = 3;
Console.WriteLine(string.Join("","", d.Select(p => p.Key)));
var set = new HashSet<string>(StringComparer.Ordinal) { ""p"", ""q"", ""r"" };
set.Remove(""p"");
set.Remove(""q"");
set.Remove(""r"");
set.Clear();
set.Add(""s"");
set.Add(""t"");
set.Add(""u"");
Console.WriteLine(string.Join("","", set));
var keys = new HashSet<Key> { new Key(1), new Key(2), new Key(3) };
keys.Remove(new Key(2));
keys.Remove(new Key(1));
keys.Remove(new Key(3));
keys.Clear();
keys.Add(new Key(7));
keys.Add(new Key(8));
keys.Add(new Key(9));
Console.WriteLine(string.Join("","", keys));", Helpers);
    }

    [TestMethod]
    public void TestAHashSetWithAComparerHoldsNull() {
      SameAsNet.Prints(@"
var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
Console.WriteLine(set.Add(null) + "" "" + set.Add(""A"") + "" "" + set.Add(null) + "" "" + set.Add(""a"") + "" "" + set.Count);
Console.WriteLine(set.Contains(null) + "" "" + set.Contains(""a"") + "" "" + set.Contains(""B""));
Console.WriteLine(string.Join("","", set.Select(s => s ?? ""null"")));
Console.WriteLine(set.Remove(null) + "" "" + set.Remove(null) + "" "" + set.Count + "" "" + set.Contains(null));
var own = new HashSet<string>(new NullSafe()) { null, ""ab"", ""cd"", null };
Console.WriteLine(own.Count + "" "" + own.Contains(null) + "" "" + own.Contains(""ef"") + "" "" + own.Contains(""e""));
var keys = new HashSet<Key> { null, new Key(1), new Key(4) };
Console.WriteLine(keys.Count + "" "" + keys.Contains(null) + "" "" + keys.Contains(new Key(4)) + "" "" + keys.Add(null));
keys.Remove(null);
Console.WriteLine(keys.Count + "" "" + keys.Contains(null) + "" "" + string.Join("","", keys));
var other = new HashSet<string>(StringComparer.Ordinal) { null, ""x"" };
other.UnionWith(new[] { ""y"", null });
other.ExceptWith(new string[] { ""x"" });
Console.WriteLine(other.Count + "" "" + string.Join("","", other.Select(s => s ?? ""null"")));", Helpers);
    }
  }
}
