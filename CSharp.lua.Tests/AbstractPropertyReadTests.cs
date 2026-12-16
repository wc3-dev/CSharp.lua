using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// An abstract property, or a virtual auto-property, read or set by its bare name or through <c>this.</c> in the class
  /// that declares it was compiled as its field (<c>this.Kind</c>), so an override was never asked and an abstract one
  /// read nil. It is now read and set through its accessors, as a read through another receiver always was.
  /// </summary>
  [TestClass]
  public class AbstractPropertyReadTests {
    [TestMethod]
    public void TestAnOverriddenPropertyIsReadThroughItsAccessors() {
      var output = GameScript.Run("AbstractPropertyReads", "Program", "Shape", "Square", "Plain");
      Assert.AreEqual("square square 4 4 red 50\nplain plain 0 0 grey 5\n", output);
    }
    /// <summary>The relatives: a get/set pair and a protected setter, an abstract property through a lambda, a local function, a switch, ?., a property pattern, a compound assignment, an abstract property of a base class reached through an intermediate abstract class and an interface.</summary>
    [TestMethod]
    public void TestAbstractPropertiesInEveryFormOfRead() {
      var output = GameScript.Run("AbstractPropertyForms", "Program", "IHas", "Base", "Impl", "Mid", "Leaf");
      Assert.AreEqual("6 6 4 1 11 N True l!m! null 1 Truebig 2\n18 18 10 2 3 9MID False lm  1 Falsebig 2\n3 36\n9mid9\n", output);
    }
  }
}

