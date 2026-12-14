using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// The sets the transform fills as it goes (the private members made public because a nested type of a generic one uses them,
  /// the methods and properties written inline) must not make the Lua depend on the order the files are given in, nor on the
  /// order they are transformed in.
  /// </summary>
  [TestClass]
  public class SymbolSetOrderTests {
    private static IEnumerable<int[]> AllOrders(int count) {
      if (count == 1) {
        yield return new[] { 0 };
        yield break;
      }
      foreach (var rest in AllOrders(count - 1)) {
        for (int at = 0; at < count; ++at) {
          var order = rest.ToList();
          order.Insert(at, count - 1);
          yield return order.ToArray();
        }
      }
    }

    // Every order of the files as given, and every order of transforming them.
    private static void AssertSameInEveryOrder(string name, (string Text, string Path)[] files) {
      var expected = NamingOrder.Compile(files);
      var failures = new List<string>();
      foreach (var order in AllOrders(files.Length)) {
        var difference = NamingOrder.FirstDifference(expected, NamingOrder.Compile(order.Select(i => files[i]).ToArray()));
        if (difference != null) {
          failures.Add($"files given as {string.Join(",", order.Select(i => files[i].Path))}: {difference}");
        }
        difference = NamingOrder.FirstDifference(expected, NamingOrder.Compile(files, order));
        if (difference != null) {
          failures.Add($"files transformed as {string.Join(",", order)}: {difference}");
        }
      }
      Assert.AreEqual(0, failures.Count, $"{name} differs with the order of the files:\n" + string.Join("\n", failures));
    }

    // A private member of a generic type, named by a type nested in it, in a file of its own, by one that uses it in another
    // and by the type itself in a third.
    private static (string, string)[] PrivateOfGenericUsedByNested() => new[] {
      (@"namespace N {
  public partial class Pool<T> {
    private static int count;
    private static T last;
    private int own;
    private static int SProp { get; set; }
    private int Prop { get; set; }
    private static int SMake() { return 1; }
    private int Make() { return 2; }
    private static event System.Action SEv;
    private event System.Action Ev;
    public int Take() { SEv?.Invoke(); Ev?.Invoke(); return count + own + SProp + Prop + SMake() + Make(); }
  }
}", "PoolDecl.cs"),
      (@"namespace N {
  public partial class Pool<T> {
    public class Inner {
      public int Get(Pool<T> p) { p.Ev += () => { }; SEv += () => { }; return count + p.own + SProp + p.Prop + SMake() + p.Make(); }
      public T Last() { return last; }
    }
  }
}", "PoolNested.cs"),
      (@"namespace N {
  public partial class Pool<T> {
    public class Second { public int Get(Pool<T> p) { return p.own + count + p.Prop + p.Make(); } }
    public int Again() { return count + own + SProp + Prop + SMake() + Make(); }
  }
}", "PoolUse.cs"),
      (@"namespace N { public class User { public int Go(Pool<int> p) { return p.Take() + p.Again() + new Pool<int>.Inner().Get(p) + new Pool<int>.Second().Get(p); } } }", "User.cs"),
    };

    // A private static named through other type arguments than the type's own, from two files.
    private static (string, string)[] PrivateNamedThroughOtherArguments() => new[] {
      (@"namespace N {
  public partial class Pair<A, B> {
    private static int count;
    private static int Next() { return 1; }
    private static int Prop { get; set; }
    public int One() { return count + Pair<B, A>.count + Pair<int, string>.Next() + Pair<B, A>.Prop; }
  }
}", "PairA.cs"),
      (@"namespace N {
  public partial class Pair<A, B> {
    public int Two() { return Pair<A, A>.count + Pair<B, B>.Next() + Pair<A[], B>.Prop; }
    public class Child { public int Get() { return count + Next() + Prop + Pair<B, A>.count; } }
  }
}", "PairB.cs"),
      (@"namespace N { public class PairUser { public int Go(Pair<int, string> p) { return p.One() + p.Two() + new Pair<int, string>.Child().Get(); } } }", "PairUser.cs"),
    };

    // A generic type nested in a non-generic one with its own nested types, and one nested twice in generic types.
    private static (string, string)[] PrivateOfNestedGenerics() => new[] {
      (@"namespace N {
  public partial class Outer {
    private static int hidden;
    public partial class Box<T> {
      private static int count;
      private T value;
      public int Get() { return count + hidden; }
    }
  }
}", "OuterA.cs"),
      (@"namespace N {
  public partial class Outer {
    public partial class Box<T> {
      public class Lid { public int Get(Box<T> b) { return count + hidden + (b.value == null ? 0 : 1); } public class Seal { public int Get(Box<T> b) { return count + hidden; } } }
    }
  }
}", "OuterB.cs"),
      (@"namespace N { public class OuterUser { public int Go(Outer.Box<int> b) { return b.Get() + new Outer.Box<int>.Lid().Get(b) + new Outer.Box<int>.Lid.Seal().Get(b); } } }", "OuterUser.cs"),
    };

    // A method and a property written inline where they are called with ?. and with a dot, from files that are given in any order.
    private static (string, string)[] InlineCalledFromSeveralFiles() => new[] {
      (@"namespace N {
  public class Holder {
    public int Field = 3;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public int Twice(int x) { return x * 2; }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public int Plain() { return Field + 1; }
    public int Prop { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] get { return Field * 5; } }
    public int Other => Field + 2;
    public Holder Next;
  }
}", "Holder.cs"),
      (@"namespace N { public class UseA { public int Go(Holder h) { return (h?.Plain() ?? 0) + (h?.Twice(2) ?? 0) + (h?.Prop ?? 0) + h.Plain() + h.Prop + (h?.Other ?? 0); } } }", "UseA.cs"),
      (@"namespace N { public class UseB { public int Go(Holder h) { return h.Next?.Plain() ?? h?.Twice(3) ?? (h?.Prop ?? 0) + h.Twice(1); } } }", "UseB.cs"),
      (@"namespace N { public class UseC { public int Go(Holder h) { var x = h?.Plain(); var y = h?.Prop; return (x ?? 0) + (y ?? 0) + h.Next?.Next?.Plain() ?? 0; } } }", "UseC.cs"),
    };

    // Enums that the Lua names (typeof, ToString, a format) from files other than the one that declares them, which is how exportEnums_
    // is filled.
    private static (string, string)[] EnumsNamedFromOtherFiles() => new[] {
      (@"namespace N { public enum Color { Red, Green } public enum Size { Small, Large } public enum Mode { On, Off } public enum Unused { A, B } }", "Enums.cs"),
      (@"namespace N { public class TypeOfUser { public object Go() { return typeof(Color); } } }", "TypeOfUser.cs"),
      (@"namespace N { public class ToStringUser { public string Go(Size s) { return s.ToString(); } } }", "ToStringUser.cs"),
      (@"namespace N { public class FormatUser { public string Go(Mode m, Color c) { return $""{m} {c}""; } } }", "FormatUser.cs"),
    };

    [TestMethod]
    public void TestPrivateOfGenericUsedByNestedInAnyOrder() => AssertSameInEveryOrder("PrivateOfGenericUsedByNested", PrivateOfGenericUsedByNested());

    [TestMethod]
    public void TestPrivateNamedThroughOtherArgumentsInAnyOrder() => AssertSameInEveryOrder("PrivateNamedThroughOtherArguments", PrivateNamedThroughOtherArguments());

    [TestMethod]
    public void TestPrivateOfNestedGenericsInAnyOrder() => AssertSameInEveryOrder("PrivateOfNestedGenerics", PrivateOfNestedGenerics());

    [TestMethod]
    public void TestInlineCalledFromSeveralFilesInAnyOrder() => AssertSameInEveryOrder("InlineCalledFromSeveralFiles", InlineCalledFromSeveralFiles());

    [TestMethod]
    public void TestEnumsNamedFromOtherFilesInAnyOrder() => AssertSameInEveryOrder("EnumsNamedFromOtherFiles", EnumsNamedFromOtherFiles());
  }
}
