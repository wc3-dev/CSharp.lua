using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The compiler keeps a type's methods, its static fields, static auto-properties and the accessors of its other
  /// properties and events in locals of the chunk it writes the type in, which the types nested in it see as well. A C#
  /// local, parameter, lambda parameter, local function or pattern variable of the same name hid that local in Lua: a
  /// parameter count left the static field count unchanged, a local function Abs ran for Case.Abs(-5), and a local named
  /// set hid an indexer's setter. Such a local is now given another name in Lua. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class LocalNamedLikeMemberTests {
    private const string Members = @"
static class Statics {
  static int count;
  static readonly int limit = 5;
  public static readonly int Shown = 7;
  static int Size { get; set; } = 3;
  static int Half => 21;
  static int Abs(int n) => n < 0 ? -n : n;
  static int Twice(int n) => n * 2;
  static int Twice(int a, int b) => a + b;
  static T Same<T>(T value) => value;

  public static string Set(int count) { Statics.count = count; return Statics.count + "" "" + count; }
  public static string Parameters(int limit, int Shown, int Size) => Statics.limit + "" "" + limit + "" "" + Statics.Shown + "" "" + Shown + "" "" + Statics.Size + "" "" + Size;
  public static string LocalFunctions() {
    int Abs(int n) => n + 1000;
    int Twice(int n) => n + 2000;
    int Same(int value) => value + 3000;
    int getHalf() => 4000;
    return Abs(-5) + "" "" + Statics.Abs(-5) + "" "" + Twice(3) + "" "" + Statics.Twice(3) + "" "" + Statics.Twice(1, 2) + "" "" + Same(1) + "" "" + Statics.Same(""a"") + "" "" + getHalf() + "" "" + Half;
  }
  public static string Locals() {
    var count = 9;
    Func<int, int> limit = Size => Size + Statics.Size;
    var text = count + "" "" + Statics.count + "" "" + limit(1);
    if ((object)4 is int Abs) {
      text += "" "" + Abs + "" "" + Statics.Abs(-4);
    }
    foreach (var Twice in new[] { 6 }) {
      text += "" "" + Twice + "" "" + Statics.Twice(6);
    }
    try {
      throw new InvalidOperationException(""x"");
    } catch (Exception Same) {
      text += "" "" + Same.Message + "" "" + Statics.Same(8);
    }
    return text;
  }

  public static class Inner {
    public static string Run() {
      int Abs(int n) => n + 1000;
      return Abs(-5) + "" "" + Statics.Abs(-5);
    }
  }
}

class Grid {
  int[] cells = new int[4];
  public int this[int i] { get => cells[i]; set => cells[i] = value; }
  int Twice(int n) => n * 2;
  public string Run() {
    var set = 5;
    this[1] = set;
    int Twice(int n) => n + 1000;
    return this[1] + "" "" + set + "" "" + Twice(3) + "" "" + this.Twice(3);
  }
}

class Events {
  static Action handlers;
  static event Action Changed { add { handlers += value; } remove { handlers -= value; } }
  public static string Run() {
    int addChanged() => 1000;
    var count = 0;
    Changed += () => count++;
    handlers?.Invoke();
    return addChanged() + "" "" + count;
  }
}
";

    [TestMethod]
    public void TestAParameterNamedLikeAStaticField() {
      SameAsNet.Prints(@"
Console.WriteLine(Statics.Set(4));
Console.WriteLine(Statics.Parameters(1, 2, 3));", Members);
    }

    [TestMethod]
    public void TestALocalFunctionNamedLikeAMethod() {
      SameAsNet.Prints(@"
Console.WriteLine(Statics.LocalFunctions());
Console.WriteLine(Statics.Inner.Run());", Members);
    }

    [TestMethod]
    public void TestALocalNamedLikeAMember() {
      SameAsNet.Prints(@"
Console.WriteLine(Statics.Locals());
Console.WriteLine(new Grid().Run());
Console.WriteLine(Events.Run());", Members);
    }
  }
}
