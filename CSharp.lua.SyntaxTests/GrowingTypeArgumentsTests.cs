using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A generic type naming itself with a growing argument (Pool&lt;T&gt; naming Pool&lt;List&lt;T&gt;&gt;) has endlessly many
  /// instances; loading made them all. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GrowingTypeArgumentsTests {
    private const string Types = @"
class Pool<T> {
  static int count = 100;
  public static int Count() => Pool<List<T>>.count;
  public static string Go() {
    Pool<List<T>>.count += 5;
    return Pool<T>.count + "" "" + Pool<List<T>>.count;
  }
}
class Chain<T> {
  public int Depth;
  public Chain<List<T>> Next() => new Chain<List<T>> { Depth = Depth + 1 };
}
";

    private const string Cycles = @"
class Ping<T> { public static int Hits; public static int Go(int n) => n <= 0 ? Hits : Pong<List<T>>.Go(n - 1); public Pong<T[]> Make() => new Pong<T[]>(); }
class Pong<T> { public static int Go(int n) { Ping<T[]>.Hits += 2; return Ping<T[]>.Go(n); } public int Value = 7; }
class Tree<T> {
  public T Item; public List<Tree<List<T>>> Children = new List<Tree<List<T>>>();
  public Tree<List<T>> Add(List<T> item) { var t = new Tree<List<T>> { Item = item }; Children.Add(t); return t; }
  public class Visitor { public int Count(Tree<T> t) => t.Children.Count + (t.Children.Count > 0 ? new Tree<List<T>>.Visitor().Count(t.Children[0]) : 0); }
}
";

    [TestMethod]
    public void TestGrowingCyclesAndNestedForms() {
      SameAsNet.Prints(@"
Console.WriteLine(Ping<int>.Go(2) + "" "" + new Ping<string>().Make().Value + "" "" + Ping<int>.Hits);
var root = new Tree<int> { Item = 1 };
var child = root.Add(new List<int> { 2 });
child.Add(new List<List<int>> { new List<int> { 3 } });
Console.WriteLine(root.Children.Count + "" "" + child.Item[0] + "" "" + new Tree<int>.Visitor().Count(root));", Cycles);
    }

    [TestMethod]
    public void TestATypeNamingItselfWithAGrowingArgument() {
      SameAsNet.Prints(@"
Console.WriteLine(Pool<int>.Count() + "" "" + Pool<string>.Go());
var c = new Chain<int>().Next().Next();
Console.WriteLine(c.Depth + "" "" + c.GetType().Name.Length);", Types);
    }
  }
}
