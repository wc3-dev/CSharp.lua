using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Inside a generic type, or a type nested in it, a static member named through the type with its own type parameters
  /// (Pool&lt;T&gt;.Take(), Pool&lt;T&gt;.count) was read from the type's table, which does not hold what the type keeps only
  /// in a local: a static method was given the type as its first argument, and a private static field, auto-property or
  /// event read nil or lost a write. It is now written as the bare name is. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GenericOwnStaticTests {
    private const string Pools = @"
namespace Kept {
  public class Pool<T> {
    static int count = 7;
    static readonly List<T> items = new();
    static int Size { get; set; } = 4;
    static int Q => 8;
    static event Action Moved;
    public static int Shared = 2;
    static int Twice(int n) => n * 2;
    public static int Take(int n) => n + 1;

    public static string Go(int count) {
      Pool<T>.count += count;
      Pool<T>.count++;
      Pool<T>.Size = Pool<T>.Size + 1;
      var moves = 0;
      Pool<T>.Moved += () => moves++;
      Moved?.Invoke();
      Pool<T>.items.Add(default!);
      Func<int, int> twice = Pool<T>.Twice;
      return Pool<T>.count + "" "" + Pool<T>.Size + "" "" + Pool<T>.Q + "" "" + moves + "" "" + Pool<T>.items.Count + "" ""
        + Pool<T>.Take(3) + "" "" + Pool<T>.Twice(5) + "" "" + twice(6) + "" "" + Kept.Pool<T>.Twice(1) + "" "" + Pool<T>.Shared
        + "" "" + Pool<int>.Shared;
    }

    static Action handlers;
    static event Action Changed { add { handlers += value; } remove { handlers -= value; } }
    static int P { get => 5; set { } }
    public static void Fire() => handlers();

    public static class Inner {
      public static string Go() {
        var changes = 0;
        Pool<T>.Changed += () => changes++;
        Pool<T>.Fire();
        Pool<T>.P = 3;
        Pool<T>.Size += 10;
        return Pool<T>.count + "" "" + Pool<T>.Twice(2) + "" "" + Pool<T>.Q + "" "" + Pool<T>.P + "" "" + changes + "" "" + Pool<T>.Size;
      }
      public class Deeper {
        public string Go() => Pool<T>.Take(1) + "" "" + Pool<T>.count;
      }
    }
  }

  public struct Slot<A, B> {
    static int made = 1;
    public static string Make() { Slot<A, B>.made *= 3; return Slot<A, B>.made + typeof(B).Name; }
  }
}
";

    [TestMethod]
    public void TestAGenericTypesStaticMemberNamedThroughItself() {
      SameAsNet.Prints(@"
Console.WriteLine(Kept.Pool<int>.Go(2));
Console.WriteLine(Kept.Pool<int>.Inner.Go() + "" "" + new Kept.Pool<int>.Inner.Deeper().Go());
Console.WriteLine(Kept.Pool<string>.Inner.Go());
Console.WriteLine(Kept.Slot<int, string>.Make() + "" "" + Kept.Slot<int, string>.Make() + "" "" + Kept.Slot<int, bool>.Make());", Pools);
    }
  }
}
