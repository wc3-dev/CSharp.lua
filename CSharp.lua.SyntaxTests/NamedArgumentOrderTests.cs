using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// C# runs a call's arguments in the order they are written, a named one too; the Lua ran them in the order of the
  /// parameters, so F(b: Next("b"), a: Next("a")) printed 0,1 and ran a first. Arguments written out of order, two or more
  /// of which can do something (a call, an assignment, a field read), are now run in the order written. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class NamedArgumentOrderTests {
    private const string Members = @"
static class Log {
  public static string Text = """";
  public static int N;
  public static int Next(string tag) { Text += tag; return N++; }
  public static string Take() { var text = Text; Text = """"; N = 0; return text; }
}

static class Calls {
  public static string F(int a, int b) => a + "","" + b;
  public static string F3(int a, int b, int c) => a + "","" + b + "","" + c;
  public static string Opt(int a, int b = 7, int c = 9) => a + "","" + b + "","" + c;
  public static void V(int a, int b) { Console.Write(""v"" + a + "","" + b + "" ""); }
  public static string G<T>(T a, T b) => a + "","" + b;
  public static int Out(int a, out int o, int b) { o = a * 10 + b; return a + b; }
  public static void Outs(out int o1, out int o2) { o1 = 1; o2 = 2; }
  public static void Ref(int a, ref int r, int b) { r = r * 100 + a * 10 + b; }
  public static string Rest(int a, params int[] rest) => a + "":"" + string.Join("","", rest);
  public static string Ext(this int self, int a, int b) => self + "":"" + a + "","" + b;
}

class Box {
  public int Id;
  public Box(int id) { Id = id; }
  public string M(int a, int b) => Id + "":"" + a + "","" + b;
  public static Box Get(string tag) { Log.Next(tag); return new Box(9); }
}

class Pair {
  public string Text;
  public Pair(int a, int b) { Text = a + "","" + b; }
  public Pair(string s, int a, int b) : this(b: Log.Next(""B""), a: Log.Next(""A"")) { Text = s + Text; }
}

class Derived : Pair {
  public Derived() : base(b: Log.Next(""y""), a: Log.Next(""x"")) {}
}

class Fields {
  public string Value = Calls.F(b: Log.Next(""b""), a: Log.Next(""a""));
}
";

    [TestMethod]
    public void TestNamedArgumentsRunInTheOrderWritten() {
      SameAsNet.Prints(@"
Console.WriteLine(Calls.F(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
Console.WriteLine(Calls.F3(c: Log.Next(""c""), a: Log.Next(""a""), b: Log.Next(""b"")) + "" "" + Log.Take());
Console.WriteLine(Calls.F3(b: Log.Next(""b""), c: 5, a: Log.Next(""a"")) + "" "" + Log.Take());
Console.WriteLine(Calls.G<int>(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
Console.WriteLine(Calls.Opt(c: Log.Next(""c""), a: Log.Next(""a"")) + "" "" + Log.Take());
Calls.V(b: Log.Next(""b""), a: Log.Next(""a""));
Console.WriteLine(Log.Take());
int L(int a, int b) => a * 10 + b;
Console.WriteLine(L(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
Console.WriteLine(Calls.Rest(rest: Log.Next(""r""), a: Log.Next(""a"")) + "" "" + Log.Take());", Members);
    }

    [TestMethod]
    public void TestAReceiverRunsBeforeTheArguments() {
      SameAsNet.Prints(@"
Console.WriteLine(Box.Get(""r"").M(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
var box = new Box(3);
Console.WriteLine(box.M(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
Box none = null;
Console.WriteLine(none?.M(b: Log.Next(""b""), a: Log.Next(""a"")) + ""|"" + box?.M(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
Console.WriteLine(Log.Next(""s"").Ext(b: Log.Next(""b""), a: Log.Next(""a"")) + "" "" + Log.Take());
Func<int, int, string> d = Calls.F;
Console.WriteLine(d(arg2: Log.Next(""b""), arg1: Log.Next(""a"")) + "" "" + Log.Take());", Members);
    }

    [TestMethod]
    public void TestNamedArgumentsOfLibraryMethodsRunInTheOrderWritten() {
      SameAsNet.Prints(@"
Console.WriteLine(Math.Max(val2: Log.Next(""b""), val1: Log.Next(""a"") + 10) + "" "" + Log.Take());
Console.WriteLine(Math.Clamp(max: Log.Next(""x"") + 20, min: Log.Next(""n""), value: Log.Next(""v"") + 5) + "" "" + Log.Take());
var list = new List<int> { 7, 8 };
list.Insert(item: Log.Next(""i"") + 50, index: Log.Next(""n""));
Console.WriteLine(string.Join("","", list) + "" "" + Log.Take());", Members);
    }

    [TestMethod]
    public void TestNamedArgumentsOfConstructorsRunInTheOrderWritten() {
      SameAsNet.Prints(@"
Console.WriteLine(new Pair(b: Log.Next(""b""), a: Log.Next(""a"")).Text + "" "" + Log.Take());
Console.WriteLine(new Pair(""s"", 0, 0).Text + "" "" + Log.Take());
Console.WriteLine(new Derived().Text + "" "" + Log.Take());
Console.WriteLine(new Fields().Value + "" "" + Log.Take());", Members);
    }

    [TestMethod]
    public void TestNamedRefAndOutArgumentsRunInTheOrderWritten() {
      SameAsNet.Prints(@"
int sum = Calls.Out(b: Log.Next(""b""), o: out var o, a: Log.Next(""a""));
Console.WriteLine(sum + "" "" + o + "" "" + Log.Take());
Calls.Outs(o2: out var second, o1: out var first);
Console.WriteLine(first + "" "" + second);
int r = 5;
Calls.Ref(b: Log.Next(""b""), r: ref r, a: Log.Next(""a""));
Console.WriteLine(r + "" "" + Log.Take());", Members);
    }

    [TestMethod]
    public void TestNamedArgumentsInsideAnExpression() {
      SameAsNet.Prints(@"
if (Calls.F(b: Log.Next(""b""), a: Log.Next(""a"")) == ""1,0"") Console.WriteLine(""if "" + Log.Take());
int turns = 0;
while (Calls.F(b: Log.Next(""b""), a: Log.Next(""a"")) != ""5,4"" && turns < 5) turns++;
Console.WriteLine(""while "" + turns + "" "" + Log.Take());
bool no = false;
Console.WriteLine((no && Calls.F(b: Log.Next(""b""), a: Log.Next(""a"")) == """") + "" "" + Log.Take());
Console.WriteLine((no ? """" : Calls.F(b: Log.Next(""b""), a: Log.Next(""a""))) + "" "" + Log.Take());
Func<string> f = () => Calls.F(b: Log.Next(""b""), a: Log.Next(""a""));
Console.WriteLine(f() + "" "" + Log.Take());
Console.WriteLine($""{Calls.F(b: Log.Next(""b""), a: Log.Next(""a""))}"" + "" "" + Log.Take());", Members);
    }

    [TestMethod]
    public void TestNamedArgumentsThatCannotDisagreeAreWrittenAsBefore() {
      SameAsNet.Prints(@"
int x = 3, y = 4;
Console.WriteLine(Calls.F(b: x, a: Log.Next(""a"")) + "" "" + Calls.F(b: Log.Next(""b""), a: y) + "" "" + Calls.F(b: 1, a: 2) + "" "" + Log.Take());
Console.WriteLine(Calls.F(a: Log.Next(""a""), b: Log.Next(""b"")) + "" "" + Log.Take());
Console.WriteLine(Calls.F(b: x++, a: x) + "" "" + x);", Members);
    }
  }
}
