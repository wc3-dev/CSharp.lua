using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A generic class that is an IEnumerable of a library generic type of its parameters (KeyValuePair&lt;K, V&gt;,
  /// List&lt;T&gt;) keeps that item type in its table (__genericT__), which LINQ reads. The import it was read from had come
  /// to be set only once the class was kept (so that generic types naming each other are made once), which left the item
  /// type nil and LINQ stopped ("assertion failed!"). An import that names no type of the code is set where it stands
  /// again, and an item type that names one is read once the class is kept. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GenericEnumerableOfAGenericItemTests {
    private const string Types = @"
class Ordered<K, V> : IEnumerable<KeyValuePair<K, V>> {
  readonly List<KeyValuePair<K, V>> items = new();
  public void Add(K k, V v) => items.Add(new KeyValuePair<K, V>(k, v));
  public IEnumerator<KeyValuePair<K, V>> GetEnumerator() => items.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Pairs<K, V> : IEnumerable<(K, V)> {
  readonly List<(K, V)> items = new();
  public void Add(K k, V v) => items.Add((k, v));
  public IEnumerator<(K, V)> GetEnumerator() => items.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Groups<T> : IEnumerable<List<T>> {
  readonly List<List<T>> groups = new();
  public void Add(params T[] a) => groups.Add(a.ToList());
  public IEnumerator<List<T>> GetEnumerator() => groups.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Row<K, V> : IReadOnlyList<KeyValuePair<K, V>> {
  readonly List<KeyValuePair<K, V>> items = new();
  public void Add(K k, V v) => items.Add(new(k, v));
  public KeyValuePair<K, V> this[int i] => items[i];
  public int Count => items.Count;
  public IEnumerator<KeyValuePair<K, V>> GetEnumerator() => items.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Multi<K, V> : IEnumerable<KeyValuePair<K, List<V>>> {
  readonly Dictionary<K, List<V>> lists = new();
  public void Add(K k, V v) { if (!lists.TryGetValue(k, out var l)) lists[k] = l = new List<V>(); l.Add(v); }
  public IEnumerator<KeyValuePair<K, List<V>>> GetEnumerator() => lists.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Holder<T> { public List<T> Items = new(); }
class PairHolder<K, V> : Holder<KeyValuePair<K, V>> { public void Add(K k, V v) => Items.Add(new(k, v)); }
class Bags<T> : ICollection<T[]> {
  readonly List<T[]> items = new();
  public int Count => items.Count;
  public bool IsReadOnly => false;
  public void Add(T[] a) => items.Add(a);
  public void Clear() => items.Clear();
  public bool Contains(T[] a) => items.Contains(a);
  public void CopyTo(T[][] a, int i) => items.CopyTo(a, i);
  public bool Remove(T[] a) => items.Remove(a);
  public IEnumerator<T[]> GetEnumerator() => items.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
record Table<K, V>(string Name) : IEnumerable<KeyValuePair<K, V>> {
  public List<KeyValuePair<K, V>> Items { get; } = new();
  public IEnumerator<KeyValuePair<K, V>> GetEnumerator() => Items.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Money<T> : IEquatable<Money<T>>, IEnumerable<KeyValuePair<string, T>> {
  public T Amount;
  public Money(T amount) { Amount = amount; }
  public bool Equals(Money<T> other) => other != null && Equals(Amount, other.Amount);
  public IEnumerator<KeyValuePair<string, T>> GetEnumerator() { yield return new(""amount"", Amount); }
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Node<T> : IEnumerable<List<Node<T>>> {
  public T V;
  public List<List<Node<T>>> Rows = new();
  public IEnumerator<List<Node<T>>> GetEnumerator() => Rows.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Registry<T> : IEnumerable<KeyValuePair<string, T>> {
  static readonly Dictionary<string, T> all = new();
  static Registry() { all[""seed""] = default; }
  public static int Size => all.Count;
  public IEnumerator<KeyValuePair<string, T>> GetEnumerator() => all.GetEnumerator();
  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
static class Use {
  public static int Total(IEnumerable<KeyValuePair<string, int>> e) => e.Sum(p => p.Value);
  public static string Second(IReadOnlyList<KeyValuePair<string, int>> r) => r[1].Key;
  public static int Size(ICollection<int[]> c) => c.Count;
}
";

    [TestMethod]
    public void TestAnEnumerableOfAPairOfItsParameters() {
      SameAsNet.Prints(@"
var m = new Ordered<string, int>();
m.Add(""b"", 2); m.Add(""a"", 1); m.Add(""c"", 3);
var keys = """";
foreach (var p in m) keys += p.Key;
Console.WriteLine(keys + "" "" + string.Join("","", m.Where(p => p.Value > 1).Select(p => p.Key)) + "" "" + m.Count() + "" "" + m.Sum(p => p.Value) + "" "" + m.ToList().Count
  + "" "" + m.ToDictionary(p => p.Key, p => p.Value)[""c""] + "" "" + string.Join("""", m.OrderBy(p => p.Key).Select(p => p.Key)) + "" "" + m.First().Key + "" "" + m.Any(p => p.Value == 3)
  + "" "" + (m is IEnumerable<KeyValuePair<string, int>>) + "" "" + ((object)m as IEnumerable<KeyValuePair<string, int>> != null) + "" "" + Use.Total(m));
var pairs = new Pairs<string, int> { { ""a"", 1 }, { ""b"", 2 } };
var r = new Row<string, int>();
r.Add(""a"", 1); r.Add(""b"", 2);
Console.WriteLine(pairs.Count() + "" "" + pairs.Sum(p => p.Item2) + "" "" + pairs.Where(p => p.Item2 > 1).Select(p => p.Item1).First() + "" "" + r[0].Key + "" "" + Use.Second(r) + "" "" + r.Select(p => p.Value).Sum());
var multi = new Multi<string, int>();
multi.Add(""a"", 1); multi.Add(""a"", 2); multi.Add(""b"", 3);
var holder = new PairHolder<string, int>();
holder.Add(""h"", 5);
Console.WriteLine(multi.Count() + "" "" + multi.Sum(p => p.Value.Count) + "" "" + multi.ToDictionary(p => p.Key, p => p.Value.Sum())[""a""] + "" "" + holder.Items[0].Key + "" "" + (holder is Holder<KeyValuePair<string, int>>));", Types);
    }

    [TestMethod]
    public void TestAnEnumerableOfAListOrArrayOfItsParameter() {
      SameAsNet.Prints(@"
var g = new Groups<int> { new[] { 1, 2 } };
g.Add(3);
var b = new Bags<int> { new[] { 1, 2 }, new[] { 3 } };
var n = new Node<int> { V = 1 };
n.Rows.Add(new List<Node<int>> { new Node<int> { V = 5 } });
Console.WriteLine(g.Count() + "" "" + g.Sum(l => l.Count) + "" "" + g.Select(l => l.Sum()).Max() + "" "" + g.OrderBy(l => l.Count).First()[0] + "" "" + (g is IEnumerable<List<int>>)
  + "" "" + b.Count + "" "" + Use.Size(b) + "" "" + b.Sum(a => a.Length) + "" "" + n.Count() + "" "" + n.First()[0].V);", Types);
    }

    [TestMethod]
    public void TestAnEnumerableOfAPairThatAlsoNamesItself() {
      SameAsNet.Prints(@"
var t = new Table<string, int>(""t"");
t.Items.Add(new(""a"", 2));
var money = new Money<int>(3);
Console.WriteLine(t.Name + "" "" + t.Count() + "" "" + t.Sum(p => p.Value) + "" "" + (t == t with { }) + "" "" + money.Equals(new Money<int>(3)) + "" "" + money.First().Key + "" "" + money.Sum(p => p.Value)
  + "" "" + Registry<int>.Size + "" "" + new Registry<int>().Count() + "" "" + new Registry<string>().First().Key);", Types);
    }
  }
}
