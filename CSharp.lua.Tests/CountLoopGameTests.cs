using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A call to something the game marks with an attribute named ChangesState (KillUnit, UnitDamageTarget, ...) runs the map's own handlers (a
  /// death reaction that removes the unit from the list) before it returns, so a for bounded by that list's Count, whose body reaches such a call
  /// straight, through a method or through two, reads the bound on every pass. A call of something that only reads, and a list that nothing
  /// but the loop's method holds, keep the numeric for. The compiler reads the attribute by its name and holds no list of the game's functions.
  /// </summary>
  [TestClass]
  public class CountLoopGameTests {
    private const string Prelude = "local handler, cond\nfunction OnDeath(h) handler = h end\nfunction KillUnit(u) if handler then handler(u) end if cond then cond() end end\nfunction GetName(u) return u.Name end\nfunction Condition(f) return f end\nfunction TriggerAddCondition(c) cond = c end\n";

    [TestMethod]
    public void TestALoopThatReachesTheGameReadsTheBoundOnEveryPass() {
      var output = GameScript.RunAfter(Prelude, "CountLoopGame", "ChangesStateAttribute", "Unit", "Natives", "Wrapper", "Prog2", "Prog3", "Program");
      Assert.AreEqual("2 2 2 2 abcd 4 2\n", output);

      var lua = GameLuaOutput.Compile("CountLoopGame");
      var forms = Regex.Split(lua, @"\n\s+(?=G\d = function)")
        .Skip(1)
        .Select(i => Regex.Match(i, @"^\w+").Value + " " + (Regex.IsMatch(i, @"\n\s+for \w+ = ") ? "numeric" : Regex.IsMatch(i, @"\n\s+while \w+ < #") ? "while" : "none"))
        .ToArray();
      CollectionAssert.AreEqual(new[] { "G1 while", "G2 while", "G3 while", "G4 while", "G5 numeric", "G6 numeric" }, forms);
    }
  }
}
