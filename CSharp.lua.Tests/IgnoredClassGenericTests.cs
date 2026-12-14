using System.Linq;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A class marked @CSharpLua.Ignore is written by someone else, in a Warcraft III map by the build, and defined when
  /// System.init runs, not when the script loads. A generic type over such a class (List&lt;Stub&gt;) was made in a local at the
  /// top of the file's chunk, from a class that did not exist yet, and the script stopped as it loaded. It is made inside the
  /// import callback, after the classes are defined, as a generic type over a class of the code is.
  /// </summary>
  [TestClass]
  public class IgnoredClassGenericTests {
    private const string Source = @"
using System.Collections.Generic;
namespace Units {
  /// @CSharpLua.Ignore
  public class Stub { }
}
namespace App {
  public class Program {
    public static object Make() => new List<Units.Stub>();
    public static object Nested() => new Dictionary<string, List<Units.Stub>>();
    public static object Plain() => new List<int>();
    public static object Made() => new Units.Stub[3];
    public static Units.Stub[] Held = new Units.Stub[2];
    public static readonly List<Units.Stub> All = new List<Units.Stub>();
  }
  public class Box<T> {
    public object M() => new Dictionary<T, Units.Stub>();
    public object N() => new List<Units.Stub>();
  }
}";

    // The statements of the chunk outside any function, as the generator writes them: not indented.
    private static string ChunkLevel(string lua) {
      return string.Join("\n", Regex.Matches(lua, @"^local [A-Za-z0-9_]+ = .*$", RegexOptions.Multiline).Select(i => i.Value));
    }

    [TestMethod]
    public void TestAGenericTypeOverAnIgnoredClassIsNotMadeWhenTheScriptLoads() {
      var lua = Compiler.CompileSingleCode(Source);
      var chunk = ChunkLevel(lua);
      Assert.IsFalse(Regex.IsMatch(chunk, @"= System\.\w+\(.*Stub"), lua);
      Assert.IsTrue(Regex.IsMatch(lua, @"^\s+ListStub = System\.List\(Units\.Stub\)", RegexOptions.Multiline), lua);
      Assert.IsTrue(Regex.IsMatch(lua, @"^\s+DictStringListStub = System\.Dictionary\(System\.String, ListStub\)", RegexOptions.Multiline), lua);
    }

    [TestMethod]
    public void TestAnArrayOfAnIgnoredClassIsNotMadeWhenTheScriptLoads() {
      var lua = Compiler.CompileSingleCode(Source);
      Assert.IsTrue(Regex.IsMatch(lua, @"^\s+ArrayStub = System\.Array\(Units\.Stub\)", RegexOptions.Multiline), lua);
      Assert.IsTrue(lua.Contains("this.Held = ArrayStub(2)") && lua.Contains("All = ListStub()"), lua);
    }

    [TestMethod]
    public void TestAGenericClassMakesItsTypeOverAnIgnoredClassWhenItIsMade() {
      var lua = Compiler.CompileSingleCode(Source);
      Assert.IsTrue(Regex.IsMatch(lua, @"^\s+local DictTStub = System\.Dictionary\(T, Units\.Stub\)", RegexOptions.Multiline), lua);
    }

    [TestMethod]
    public void TestAGenericTypeOverNoClassOfTheCodeStaysWhereItWas() {
      var lua = Compiler.CompileSingleCode(Source);
      Assert.IsTrue(Regex.IsMatch(ChunkLevel(lua), @"System\.List\(System\.Int32\)"), lua);
    }
  }
}
