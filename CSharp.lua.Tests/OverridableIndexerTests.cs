using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// An abstract, virtual or overriding indexer in a base type stopped the compiler ("Compiler has a bug"): the test for a field that starts
  /// with a value took every property of the type for a property with a body of its own and cast an indexer's declaration to one. The sample
  /// prints what .NET prints: an abstract and a virtual indexer, an override of each, a base indexer called through base, an interface's.
  /// </summary>
  [TestClass]
  public class OverridableIndexerTests {
    [TestMethod]
    public void TestAnOverridableIndexerIsBuiltAndAsked() {
      Assert.AreEqual("30sqx|3basex|203basex|-3|-4\n", GameScript.Run("OverridableIndexer", "Shape", "Sq", "Mid", "Leaf", "IBox", "Box", "Prog2", "Program"));
    }
  }
}
