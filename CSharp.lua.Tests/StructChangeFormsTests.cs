using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// The ways to change a struct in place that make it one the copies are made for (StructCopyTests): a struct in a struct (Outer.In.X, at every
  /// level, and a tuple held by a struct), this = new S() in a method, a field given by ref or out or kept by a ref local, a deconstruction to
  /// members (also inside a method of the struct), a method that sets another field through a property, the elements of a ValueTuple (Item1 and
  /// the names the code gives), and a method that changes a field of a struct it holds or gives it by ref. Each sample prints what .NET prints.
  /// </summary>
  [TestClass]
  public class StructChangeFormsTests {
    [TestMethod]
    public void TestEveryWayToChangeAStructInPlaceMakesItOneThatIsCopied() {
      Assert.AreEqual("1 9\n1 0\n1 101\n1 7\n1 9\n1 7 8\n1 5 6\n1 11\n1 9\n1 9\n1 9\n5 7\n", GameScript.Run("StructChangeForms", "Inner", "Outer", "Whole", "Refd", "Pt", "Pr", "Mv", "Prog2", "Program"));
    }

    [TestMethod]
    public void TestAStructHoldingAStructThatIsChangedIsCopiedAtEveryLevel() {
      Assert.AreEqual("1 9\n1 5\n1\n1 101\n1\n1 9\n2 2\n", GameScript.Run("StructChangeNested", "Inner", "Outer", "L1", "G", "T1", "Plain", "Holder", "Prog2", "Program"));
    }
  }
}
