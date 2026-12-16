using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A null written beside text in a + chain that is not a constant (str + null, "a" + true + null, "a" + x + null, null + str, str += b + null)
  /// stopped the build at its line, as the null has no type for the text to be made from; it is the empty text, as C# makes it. The expected
  /// lines are what the sample prints on .NET: after a number, a char, a bool, a double, a long, a nullable, a text and an object, first,
  /// in the middle and last, twice in a row, in a hole and in a compound assignment.
  /// </summary>
  [TestClass]
  public class NullInTextChainTests {
    [TestMethod]
    public void TestANullInAChainOfTextIsTheEmptyText() {
      var output = GameScript.Run("NullInTextChain", "Prog2", "Program");
      Assert.AreEqual("aTrue\na5\nacz\n1.51.5\ns7c\ns3\n12\na6\naTrueTrue\nq\nq55\n\nq\nTrue\nqFalse\nz\na55\na5\n[a2.5]\nta5\na5\n", output);
    }
  }
}
