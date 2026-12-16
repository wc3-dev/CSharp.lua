using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// Two values in one using (using (Res a = new Res(), b = Fail()), or using Res a = ..., b = ...;), or two using declarations next to each other,
  /// were written as one call, System.usingX(body, first, second), whose arguments are all made before it runs: a later value that threw
  /// while it was made left the first undisposed. Each value is now made in the using of the one before it, as C# does. The expected lines are
  /// what the sample prints on .NET: a later value that throws, a return, a break and a continue in the body of two and three values,
  /// a using declaration with a continue in a loop, a lambda, a null value, a using inside a using of two values.
  /// </summary>
  [TestClass]
  public class UsingLaterValueThrowsTests {
    [TestMethod]
    public void TestAValueThatThrowsWhileItIsMadeLeavesTheEarlierOnesDisposed() {
      var output = GameScript.Run("UsingLaterValueThrows", "Res", "Prog2", "Program");
      Assert.AreEqual("make a,fail,dispose a\nmake a,fail,dispose a\nmake a,make b,fail,dispose b,dispose a\nmake a,fail,dispose a\nmake a,throw,dispose a\nmake a,make b,fail,dispose b,dispose a\n7 make a,make b,body,dispose b,dispose a\n2 make a0,make b0,dispose b0,dispose a0,make a1,make b1,dispose b1,dispose a1,make a2,make b2,dispose b2,dispose a2,make a3,make b3,dispose b3,dispose a3\nr make a,make b,body,dispose b,dispose a\n10 make a0,make b0,dispose b0,dispose a0,make a1,make b1,dispose b1,dispose a1,make a2,make b2,dispose b2,dispose a2\n3 make a,make b,dispose b,dispose a\nmake a,make b,dispose b,dispose a,caught x\nmake b,q,dispose b\nmake a,make b,make c,body,dispose c,dispose b,dispose a\n4 make a,make b,make c,dispose c,dispose b,dispose a,make a,make b,make c,dispose c,dispose b,dispose a,make a,make b,make c,dispose c,dispose b,dispose a\n3 make a,make b,dispose b,dispose a,make a,make b,dispose b,dispose a,make a,make b,dispose b,dispose a\n", output);
    }
  }
}
