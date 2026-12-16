using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A struct is a table in Lua, so a copy of it that was not made was the same struct under two names. C# copies where Lua did not: the
  /// elements of a collection that is copied (ToArray, ToList, Clone, GetRange, new List&lt;S&gt;(list), new Stack&lt;S&gt;(list), [.. list], a[..],
  /// Concat(..).ToArray()), and the value that an indexer which is no array's, a property, a call or a foreach variable gives, which a method that
  /// changes the struct changes only the copy of; and a named method given as a delegate (ForEach(Move)) is given copies. These are made only
  /// for a struct that the code changes in place (an assignment to its members outside its constructors, or a method that sets them): a readonly
  /// struct, or one nothing changes, is left shared, as it was. StructCopyForms prints what .NET prints; StructCopyKept does too, for the
  /// forms that must stay as they are: an array's element and a field changed in place, a copy in a local, a struct nothing changes.
  /// </summary>
  [TestClass]
  public class StructCopyTests {
    [TestMethod]
    public void TestAStructTheCodeChangesIsCopiedWhereCSharpCopiesIt() {
      Assert.AreEqual("1 9\n1 1\n1 1\n1 9\n1 2\n1\n1\n1 2\n1 1\n1 11\n1 1\n1\n1 9\n1 9\n1 1\n1 9\n2 2\n1\n1\n1\n2 2\n11 21\n1\n1\n", GameScript.Run("StructCopyForms", "P", "Holder", "Prog2", "Program"));
    }

    [TestMethod]
    public void TestAStructNothingChangesAndTheFormsThatAreVariablesStayAsTheyAre() {
      Assert.AreEqual("11\n1\n11\n1 2\n1 2\n1 2\n1\n0 5\n0\n1 1\n2 2\n1 11\n11 2 12\n23 1\n1 11\n1\n1 5\n", GameScript.Run("StructCopyKept", "P", "Q", "R", "S", "Holder", "Prog2", "Program"));
    }
  }
}
