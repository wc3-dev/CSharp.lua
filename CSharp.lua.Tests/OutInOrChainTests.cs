using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// An out variable declared after the first test of a || chain and read by a later test of it (if (a == null || !map.TryGetValue(k, out var v) || v > 3))
  /// was declared inside the else block written for the earlier tests, so the later test read nil. It is declared where the whole chain sees it
  /// (see OutInConditionalTests); these cases keep the forms of the chain and what surrounds it: an if, an else if, a switch guard, a while, a do,
  /// a for, a return, a lambda, a local function, a field initializer, nested and negated chains, two out variables, an out variable read
  /// in a pattern, a lambda or a conversion. The expected lines are what the samples print on .NET.
  /// </summary>
  [TestClass]
  public class OutInOrChainTests {
    [TestMethod]
    public void TestAChainOfTestsReadsItsOutVariable() {
      var output = GameScript.Run("OutInOrChain", "Program", "Prog2");
      Assert.AreEqual("no5 no no5 False z n5,y,y yes no5 no no6 2 True no5 yes no5 no5 no5 no5 False\nyes yes yes True z y,y,y yes yes yes yes 1 False yes yes yes yes no5 yes False\nyes yes yes True z n5,y,y yes yes yes yes 1 False yes yes yes yes yes yes False\nyes yes yes True yes n5,y,y yes yes yes yes 1 False yes yes yes yes yes yes False\nseven yes yes True yes y,y,y yes yes yes yes 1 False yes yes yes yes yes yes False\n", output);
    }

    [TestMethod]
    public void TestAChainInEveryStatementReadsItsOutVariable() {
      var output = GameScript.Run("OutInOrChainContexts", "Program", "Prog2");
      Assert.AreEqual("no5no 1 1 1 yes no False no no no False False hit5 no5 no5 no5 yes no5 no6  no no5 no no5 no5\nyesyes 2 4 3 yes yes True yes yes yes True True end yes no5 no5 no5 no5 yes  yes yes yes yes yes\nyesyes 1 1 3 yes yes True yes yes yes True True end yes yes yes yes yes yes  yes yes yes no5 yes\nyesyes 1 1 3 yes yes True yes yes yes True True end yes yes yes yes yes yes  yes yes yes yes yes\n", output);
    }
  }
}

