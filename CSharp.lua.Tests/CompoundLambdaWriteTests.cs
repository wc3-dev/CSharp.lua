using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A write inside a lambda in the right side of a compound assignment does not run with it, so the object of the target is
  /// not put in a local for it: fading.Finished += () => { fading = null; } stays one call on the field.
  /// </summary>
  [TestClass]
  public class CompoundLambdaWriteTests {
    private const string Code = @"
using System;
class Tween { public event Action Finished; public int N; }
class Bar {
  Tween fading = new Tween();
  int[] items = new int[3];
  int i;
  double cost;
  void Run() {
    fading.Finished += () => { fading = null; };
    items[i] += Add(() => i++);
    cost += 1.0 * Reach(out _);
    cost += 2.0 * Reach(out int made);
    fading.N += Add(() => { fading = null; return 1; });
  }
  static int Reach(out int n) { n = 1; return 1; }
  static int Add(Action a) { return 1; }
  static int Add(Func<int> a) { return 1; }
}
class Program { public static void Main() { } }
";

    [TestMethod]
    public void TestALambdaWriteDoesNotMakeALocal() {
      var lua = Compiler.CompileSingleCodeForGame(Code);
      Assert.IsTrue(lua.Contains("this.fading.Finished = System.DelegateCombine(this.fading.Finished, "), lua);
      Assert.IsTrue(lua.Contains("this.fading.N = this.fading.N + "), lua);
      Assert.IsFalse(lua.Contains("local default = this.cost"), lua);
      Assert.IsTrue(lua.Contains("this.items:set(this.i, this.items:get(this.i) + "), lua);
    }
  }
}
