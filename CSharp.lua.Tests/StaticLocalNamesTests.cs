using System.Linq;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>Static local functions of one name in a type are each given a name of their own, as members of it are.</summary>
  [TestClass]
  public class StaticLocalNamesTests {
    private static string[] DefinedFunctions(string code, string pattern) {
      var lua = Compiler.CompileSingleCode(code);
      return Regex.Matches(lua, @"^\s*(" + pattern + @") = function", RegexOptions.Multiline).Select(i => i.Groups[1].Value).ToArray();
    }

    [TestMethod]
    public void TestThreeFunctionsOfOneNameAreNamedApart() {
      var names = DefinedFunctions(@"
public class C {
  public int A(int a) { static int Local(int v) => v + 1; return Local(a); }
  public int B(int a) { static int Local(int v) => v + 2; return Local(a); }
  public int D(int a) { static int Local(int v) => v + 3; return Local(a); }
  public int E(int a) { static int Local(int v) => v + 4; return Local(a); }
}", "Local[0-9]*");
      CollectionAssert.AreEquivalent(new[] { "Local", "Local1", "Local2", "Local3" }, names);
    }

    [TestMethod]
    public void TestAFunctionNamedLikeANumberedOneIsNamedApart() {
      var names = DefinedFunctions(@"
public class C {
  public int A(int a) { static int Local(int v) => v + 1; return Local(a); }
  public int B(int a) { static int Local(int v) => v + 2; static int Local1(int v) => v + 3; return Local(a) + Local1(a); }
}", "Local[0-9]*");
      Assert.AreEqual(3, names.Length);
      Assert.AreEqual(3, names.Distinct().Count(), string.Join(",", names));
    }
  }
}
