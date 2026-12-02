using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Making an instance of a generic type (Box&lt;int&gt;) ended in a stack overflow when the type named that instance back
  /// while it was made: in its base list (Money&lt;T&gt; : IEquatable&lt;Money&lt;T&gt;&gt;, and every generic record, which is
  /// IEquatable of itself), or in the generic types it names with its type parameters (Pool&lt;T&gt; names its nested Slot,
  /// which names Pool&lt;T&gt;; Ping&lt;T&gt; and Pong&lt;T&gt; name each other, which the compiler could not even order). The core
  /// now keeps the instance before reading its base list, and sets those names once it is kept. Each prints in Lua what it
  /// prints on .NET.
  /// </summary>
  [TestClass]
  public class GenericTypeNamingItselfTests {
    private const string Records = @"
record Box<T>(T Value);
record Pair<A, B>(A First, B Second);
record struct Cell<T>(T Value, int Count);
record Bag<T> { public T Item { get; init; } public int Size { get; init; } }
record Base<T>(T Value);
record Derived<T>(T Value, int Extra) : Base<T>(Value);
class Outer<T> { public record Inner(T Value, int N); }
";

    [TestMethod]
    public void TestAGenericRecord() {
      SameAsNet.Prints(@"
var b = new Box<int>(3);
b.Deconstruct(out var v);
Console.WriteLine(b + "" "" + (b == new Box<int>(3)) + "" "" + (b with { Value = 4 }) + "" "" + v + "" "" + new Box<string>(""s""));
var p = new Pair<int, string>(1, ""x"");
var (f, s) = p;
Console.WriteLine(p + "" "" + f + s + "" "" + p.Equals(new Pair<int, string>(1, ""x"")) + "" "" + (p != new Pair<int, string>(2, ""x"")));
var c = new Cell<string>(""a"", 2);
Console.WriteLine(c + "" "" + (c with { Count = 3 }) + "" "" + (c == new Cell<string>(""a"", 2)));
Console.WriteLine(new Bag<int> { Item = 5, Size = 2 } + "" "" + (new Bag<int> { Item = 5 } == new Bag<int> { Item = 5 }));
Base<int> d = new Derived<int>(1, 2);
var (dv, de) = (Derived<int>)d;
Console.WriteLine(d + "" "" + dv + de + "" "" + (d is Derived<int>) + "" "" + new Outer<string>.Inner(""q"", 1));", Records);
    }

    private const string SelfNaming = @"
class Money<T> : IEquatable<Money<T>> {
  public T Amount;
  public Money(T amount) { Amount = amount; }
  public bool Equals(Money<T> other) => other != null && Equals(Amount, other.Amount);
  public override bool Equals(object other) => Equals(other as Money<T>);
  public override int GetHashCode() => Amount.GetHashCode();
}
class Rank<T> : IComparable<Rank<T>> {
  public int N; public T Tag;
  public Rank(int n, T tag) { N = n; Tag = tag; }
  public int CompareTo(Rank<T> other) => N.CompareTo(other.N);
}
struct Id<T> : IEquatable<Id<T>>, IComparable<Id<T>> {
  public int V;
  public Id(int v) { V = v; }
  public bool Equals(Id<T> other) => V == other.V;
  public int CompareTo(Id<T> other) => V - other.V;
  public override int GetHashCode() => V;
}
interface INode<TSelf> { TSelf Next { get; } }
class Link<T> : INode<Link<T>> { public T Value; public Link<T> Next { get; set; } public Link(T value) { Value = value; } }
abstract class Shape<TSelf> where TSelf : Shape<TSelf> { public TSelf Self() => (TSelf)this; }
class Tagged<T> : Shape<Tagged<T>> { public T Tag; }
class Circle : Shape<Circle> { public string Name => ""circle""; }
class Tree<TNode> { public List<TNode> Children = new(); }
class Node<T> : Tree<Node<T>> { public T Value; public Node(T value) { Value = value; } }
";

    [TestMethod]
    public void TestAGenericTypeNamingItselfInItsBaseList() {
      SameAsNet.Prints(@"
var a = new Money<int>(3);
IEquatable<Money<int>> e = a;
var byMoney = new Dictionary<Money<int>, string> { [a] = ""x"" };
var list = new List<Money<int>> { new Money<int>(4) };
Console.WriteLine(a.Equals(new Money<int>(3)) + "" "" + e.Equals(new Money<int>(4)) + "" "" + byMoney[new Money<int>(3)] + "" "" + list.Contains(new Money<int>(4))
  + "" "" + (a is IEquatable<Money<int>>) + "" "" + new Money<string>(""s"").Amount + "" "" + (typeof(Money<int>) == a.GetType()) + "" "" + ((object)a is Money<string>));
var ranks = new List<Rank<string>> { new Rank<string>(3, ""c""), new Rank<string>(1, ""a""), new Rank<string>(2, ""b"") };
ranks.Sort();
var ids = new List<Id<int>> { new Id<int>(5), new Id<int>(2) };
ids.Sort();
Console.WriteLine(string.Join("","", ranks.Select(r => r.Tag)) + "" "" + ids[0].V + "" "" + ids.Contains(new Id<int>(5)) + "" "" + (ranks[0] is IComparable<Rank<string>>));
INode<Link<int>> n = new Link<int>(1) { Next = new Link<int>(2) };
var t = new Tagged<int> { Tag = 4 };
var node = new Node<int>(1);
node.Children.Add(new Node<int>(2));
Console.WriteLine(n.Next.Value + "" "" + t.Self().Tag + "" "" + (t is Shape<Tagged<int>>) + "" "" + new Circle().Self().Name + "" "" + node.Children[0].Value + "" "" + (node is Tree<Node<int>>));", SelfNaming);
    }

    private const string Nested = @"
class Pool<T> {
  static int count = 2;
  const int Max = 9;
  static int Twice(int n) => n * 2;
  public class Slot { public int Read() => count + Max + Twice(1); }
  public struct Handle { public int N; public int Read() => count + N; }
  public static int Make() => new Slot().Read() + new Handle { N = 1 }.Read();
  public static void Bump() => count++;
}
class Store<T> {
  static int made;
  public class Item { public Item() { made++; } }
  public static int Count() => made;
  public static Item New() => new Item();
}
class Ping<T> { public static int Hits; public static int Go(int n) => n <= 0 ? Hits : Pong<T>.Go(n - 1); }
class Pong<T> { public static int Go(int n) { Ping<T>.Hits++; return Ping<T>.Go(n - 1); } }
class A<T> { public B<T> MakeB() => new B<T>(); public string Name => ""A"" + typeof(T).Name; }
class B<T> { public A<T> MakeA() => new A<T>(); }
";

    [TestMethod]
    public void TestGenericTypesNamingEachOther() {
      SameAsNet.Prints(@"
Pool<string>.Bump();
Store<int>.New();
Store<int>.New();
new Store<string>.Item();
Console.WriteLine(Pool<int>.Make() + "" "" + Pool<string>.Make() + "" "" + new Pool<int>.Slot().Read() + "" "" + Store<int>.Count() + "" "" + Store<string>.Count());
Console.WriteLine(Ping<int>.Go(4) + "" "" + Ping<string>.Go(2) + "" "" + Ping<int>.Hits + "" "" + new A<int>().MakeB().MakeA().Name + "" "" + (new B<string>().MakeA() is A<string>));", Nested);
    }
  }
}
