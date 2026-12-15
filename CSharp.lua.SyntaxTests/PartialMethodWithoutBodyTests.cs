using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// C# removes a call to a partial method that nobody implements, and does not evaluate its arguments. The Lua kept the call
  /// of some (an instance one called in a constructor, with no implementing part) and called a global that does not exist, so
  /// the map stopped when its class was made, with no word at the build. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class PartialMethodWithoutBodyTests {
    [TestMethod]
    public void TestInstanceCallInAConstructor() {
      SameAsNet.Prints(@"
var m = new Map();
Console.WriteLine(m.Count);", @"
partial class Map {
  public int Count;
  partial void AddMonsters();
  public Map() { AddMonsters(); Count = 5; }
}");
    }

    [TestMethod]
    public void TestCallsWithArgumentsThatDoThings() {
      SameAsNet.Prints(@"
var m = new Worker();
m.Run();
Console.WriteLine(Worker.Calls + "" "" + m.Total);", @"
partial class Worker {
  public static int Calls;
  public int Total;
  static int Next() { Calls++; Console.WriteLine(""Next "" + Calls); return Calls; }
  partial void Hook();
  partial void HookWith(int x, string s);
  static partial void StaticHook(int x);
  static partial void StaticNone();
  public void Run() {
    Hook();
    this.Hook();
    HookWith(Next(), ""a"" + Next());
    this.HookWith(Next(), null);
    StaticHook(Next());
    Worker.StaticHook(Total++);
    StaticNone();
    Worker.StaticNone();
    HookWith(Total += Next(), new object().ToString());
    Console.WriteLine(""done"");
  }
}");
    }

    [TestMethod]
    public void TestCallsInLambdasAndLocalFunctions() {
      SameAsNet.Prints(@"
var m = new Lam();
m.Run();
Console.WriteLine(Lam.Calls);", @"
partial class Lam {
  public static int Calls;
  static int Next() { Calls++; return Calls; }
  partial void Hook(int x);
  static partial void StaticHook(int x);
  public void Run() {
    Action a = () => Hook(Next());
    Action<int> b = x => Hook(x + Next());
    Action c = () => { Hook(Next()); StaticHook(Next()); };
    Action d = () => StaticHook(Next());
    Action e = delegate { Hook(Next()); };
    void Local() => Hook(Next());
    void Local2() { StaticHook(Next()); }
    a(); b(1); c(); d(); e(); Local(); Local2();
    Console.WriteLine(""ran"");
  }
}");
    }

    [TestMethod]
    public void TestCallsAmongOthersAndWithAnImplementation() {
      SameAsNet.Prints(@"
var m = new Mixed();
m.Run(true);
m.Run(false);", @"
partial class Mixed {
  partial void Without(int x);
  partial void With(int x);
  partial void With(int x) { Console.WriteLine(""with "" + x); }
  static int n;
  static int Next() { n++; Console.WriteLine(""next "" + n); return n; }
  public void Run(bool b) {
    if (b) Without(Next());
    else With(Next());
    for (int i = 0; i < 2; i++) Without(Next());
    int k = 0;
    while (k++ < 2) Without(Next());
    Without(1); With(2);
    if (b) { Without(Next()); } else { With(Next()); }
    switch (n) { case 1: Without(Next()); break; default: With(Next()); break; }
    Console.WriteLine(""end"");
  }
}");
    }

    [TestMethod]
    public void TestInsideStructAndGenericAndNested() {
      SameAsNet.Prints(@"
var s = new Spot();
s.Run();
var g = new Gen<int>();
g.Run(4);
new Gen<int>.In().Run();
Console.WriteLine(""ok"");", @"
partial struct Spot {
  partial void Hook(int x);
  public void Run() { Hook(1); Console.WriteLine(""spot""); }
}
partial class Gen<T> {
  partial void Hook(T x);
  public void Run(T x) { Hook(x); Console.WriteLine(""gen""); }
  public partial class In { partial void Deep(); public void Run() { Deep(); Console.WriteLine(""in""); } }
}");
    }

    [TestMethod]
    public void TestPartsInSeveralFiles() {
      SameAsNet.PrintsInFiles(@"
using System;
partial class Split {
  partial void Hook(int x);
  partial void Other(int x);
  public void Run() { Hook(1); Other(2); Console.WriteLine(""split""); }
}
class Program {
  public static void Main() { new Split().Run(); }
}", @"
using System;
partial class Split {
  partial void Other(int x) { Console.WriteLine(""other "" + x); }
}");
    }

    [TestMethod]
    public void TestMethodGroupOfOneIsAnError() {
      var code = @"
using System;
partial class P {
  partial void Hook();
  public void Run() { Action a = Hook; a(); }
}
class Program { public static void Main() { new P().Run(); } }
";
      Assert.IsTrue(DotNetRun.Run(code).StartsWith("DOES NOT COMPILE"), "C# refuses a delegate of it");
      Assert.IsTrue(LuaRun.Run(code).StartsWith("REFUSED"), LuaRun.Run(code));
    }
  }
}
