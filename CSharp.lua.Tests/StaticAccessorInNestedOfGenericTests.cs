using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A static property or an event with its own add and remove of a generic type, named by its bare name from a type nested in it
  /// (Went += cb, P += 2, P++), was written as the accessor call with the assignment around it (H_1T.addWent() = ...), a script that does not
  /// load. It is written as the call that sets, adds or removes. The expected lines are what the sample prints on .NET: a property with
  /// +=, ++ and =, an event with add and remove, a field-like event, the same event named with its own type, named in the type itself,
  /// and the same in a type that is not generic.
  /// </summary>
  [TestClass]
  public class StaticAccessorInNestedOfGenericTests {
    [TestMethod]
    public void TestAStaticAccessorOfAGenericTypeIsSetFromATypeNestedInIt() {
      var output = GameScript.Run("StaticAccessorInNestedOfGeneric", "H_1", "H_1.Inner", "Prog2", "Program");
      Assert.AreEqual("8\nws\nps\nqs\nss\n", output);
    }
  }
}

