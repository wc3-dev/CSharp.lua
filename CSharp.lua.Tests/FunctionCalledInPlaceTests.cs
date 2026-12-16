using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A delegate made and called in place (new Func&lt;int&gt;(() => v)()) was written as function() ... end() ~= ..., which Lua does not read: a
  /// function literal is a value only in brackets. The sample prints what .NET prints: a Func, one with a parameter, a variable, brackets,
  /// a cast, an Action that changes a captured variable, and an anonymous method.
  /// </summary>
  [TestClass]
  public class FunctionCalledInPlaceTests {
    [TestMethod]
    public void TestAFunctionMadeAndCalledInPlaceIsInBrackets() {
      Assert.AreEqual("4745468d\n", GameScript.Run("FunctionCalledInPlace", "Prog2", "Program"));
    }
  }
}
