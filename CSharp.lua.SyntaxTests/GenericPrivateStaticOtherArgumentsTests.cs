using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A private static of a generic type named through the type with other type arguments than its own (Pair&lt;B, A&gt;.count
  /// in Pair&lt;A, B&gt;, Pool&lt;int&gt;.count in Pool&lt;T&gt;) is a member of another constructed type, which a local of the type's
  /// chunk does not reach. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GenericPrivateStaticOtherArgumentsTests {
    private const string Types = @"
class Pair<A, B> {
  static int count = 1;
  static int Hidden() => 5;
  static int Size { get; set; } = 3;
  public static string Go() {
    Pair<B, A>.count += 10;
    Pair<A, B>.count += 1;
    Pair<B, A>.Size += 2;
    return Pair<A, B>.count + "" "" + Pair<B, A>.count + "" "" + Pair<B, A>.Hidden() + "" "" + Pair<int, int>.count + "" "" + Pair<A, B>.Size + "" "" + Pair<B, A>.Size;
  }
  public class Inner {
    public static string Go() => Pair<B, A>.count + "" "" + Pair<A, B>.count;
  }
}
class Pool<T> {
  static int count = 100;
  public static string Go() {
    Pool<int>.count += 5;
    Pool<T>.count++;
    return Pool<T>.count + "" "" + Pool<int>.count + "" "" + Pool<string>.count;
  }
}
";

    [TestMethod]
    public void TestAPrivateStaticNamedThroughSwappedTypeArguments() {
      SameAsNet.Prints(@"
Console.WriteLine(Pair<int, string>.Go());
Console.WriteLine(Pair<string, int>.Go());
Console.WriteLine(Pair<int, string>.Inner.Go());", Types);
    }

    [TestMethod]
    public void TestAPrivateStaticNamedThroughOtherConcreteTypeArguments() {
      SameAsNet.Prints(@"
Console.WriteLine(Pool<int>.Go());
Console.WriteLine(Pool<string>.Go());", Types);
    }
  }
}
