using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A for loop bounded by a collection's Count was written as a numeric Lua for, which reads the bound once, unless the body called Add,
  /// Remove and the like straight on that collection; a body that changed the collection through an alias (var l = list; l.Add(x)), through
  /// another method (Grow(list), a method of the class that adds to the field), through a lambda or by ?. left the loop reading a bound that
  /// was out of date: an added element was never visited, a removal read past the end. Such a loop is a while that reads the count on every
  /// pass, as .NET does. A collection that is a local made in the method and never given away can be changed only by the calls on it, so
  /// its loops stay numeric; any other collection is changed by what the body calls, which is followed through the code (methods, constructors,
  /// properties, operators, every override and interface implementation, method groups and lambdas), as far as the collections of the same
  /// type arguments, except those made in a method and never given away. A call of a delegate is not known. The expected lines are what the
  /// samples print on .NET.
  /// </summary>
  [TestClass]
  public class CountLoopBoundTests {
    [TestMethod]
    public void TestABodyThatChangesTheCollectionIsReadOnEveryPass() {
      var output = GameScript.Run("CountLoopResize", "Prog2", "Program", "Adder");
      Assert.AreEqual("6 6 6 5 2 4 8 8 6 8 6 6 5 4 8 8 8 8 7 8 1 8 3 8 8 8\n", output);
    }

    [TestMethod]
    public void TestALoopThatCannotChangeTheCollectionStaysNumeric() {
      var output = GameScript.Run("CountLoopKinds", "IThing", "A1", "A2", "Killer", "Base2", "Step1", "Step2", "Other", "Prog2", "Program");
      Assert.AreEqual("6 1 2 2 2 3 2 1 1 2 18 0 2 3 3 6 1 1\n", output);

      var lua = GameLuaOutput.Compile("CountLoopKinds");
      var forms = Regex.Split(lua, @"\n\s+(?=F\d+ = function)")
        .Skip(1)
        .Select(i => Regex.Match(i, @"^(F\d+)").Value + " " + (Regex.IsMatch(i, @"\n\s+for \w+ = ") ? "numeric" : Regex.IsMatch(i, @"\n\s+while \w+ < #") ? "while" : "none"))
        .ToArray();
      var expected = new[] {
        "F1 numeric", "F2 numeric", "F3 numeric", "F4 while", "F5 while", "F6 numeric", "F7 numeric", "F8 numeric", "F9 numeric", "F10 numeric",
        "F11 numeric", "F12 numeric", "F13 numeric", "F14 numeric", "F15 numeric", "F16 while", "F17 while", "F18 while",
      };
      CollectionAssert.AreEqual(expected, forms);
    }

    /// <summary>
    /// A collection that nothing else reaches (a local made in the method, a field or an auto-property only set to a new one) is changed only by calls on
    /// that local, field or property, whatever the body calls; a call of a delegate runs the lambdas and method groups of that delegate type.
    /// </summary>
    [TestMethod]
    public void TestACollectionNothingElseReachesKeepsItsNumericLoop() {
      var output = GameScript.Run("CountLoopHeld", "Holder", "Prog2", "Program");
      Assert.AreEqual("2 2 23 24 5 2 2 5 4 4 6\n", output);

      var lua = GameLuaOutput.Compile("CountLoopHeld");
      var forms = Regex.Split(lua, @"\n\s+(?=(?:Replace|G\d+) = function)")
        .Skip(1)
        .Select(i => Regex.Match(i, @"^\w+").Value + " " + (Regex.IsMatch(i, @"\n\s+for \w+ = ") ? "numeric" : Regex.IsMatch(i, @"\n\s+while \w+ < #") ? "while" : "none"))
        .ToArray();
      var expected = new[] {
        "Replace numeric", "G1 numeric", "G2 none", "G3 numeric", "G4 numeric", "G5 while", "G6 numeric", "G7 while", "G8 while", "G9 while", "G10 while", "G11 while",
      };
      CollectionAssert.AreEqual(expected, forms);
    }  }
}


