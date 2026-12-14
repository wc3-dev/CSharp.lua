using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A private static of a partial generic type that a type nested in another part reads is written as a member of the class
  /// table (the nested type reads it through the type), whichever part is written first; it used to stay a local of the type's
  /// closure when its part was written before the part that holds the nested type, and the nested read found nil.
  /// </summary>
  [TestClass]
  public class PartialNestedPrivateTests {
    private const string Field = "private static int count = 5;";
    private const string Method = "private static int Make() { return 7; }";
    private const string Property = "private static int Prop { get; set; } = 9;";

    private static string Part(string members) => "namespace N { public partial class Pool<T> {\n" + members + "\n} }";

    private static string Nested(string read) =>
      Part("class Inner { public int Read() { return " + read + "; } }\npublic int Go() { return new Inner().Read(); }");

    // The Lua of the file, as the generator names it by the first of the parts, run, and what Go returned.
    private static string Compile(string declaringPath, string declaring, string nestedPath, string nested) =>
      NamingOrder.Compile(new[] { (declaring, declaringPath), (nested, nestedPath) });

    private static string TypesFile(string lua) {
      var start = lua.IndexOf("-- A.lua\n", System.StringComparison.Ordinal);
      var end = lua.IndexOf("-- manifest.lua", System.StringComparison.Ordinal);
      return lua.Substring(start, end - start);
    }

    private static string Run(string lua) =>
      CoreSystemLua.Run(TypesFile(lua) + "\nSystem.init({ types = { \"N.Pool_1\", \"N.Pool_1.Inner\" } })\nprint(N.Pool_1(System.Int)():Go())\n");

    private static void AssertDeclarationAndReadAgree(string declaringPath, string nestedPath, string members, string read, string name, string expected) {
      var lua = Compile(declaringPath, Part(members), nestedPath, Nested(read));
      // The nested type reads it through the type, so the type's table must hold it: its entry in the returned table.
      Assert.IsTrue(Regex.IsMatch(lua, @"Pool_1T\." + name + @"\b"), lua);
      Assert.IsTrue(Regex.IsMatch(lua, @"^\s+" + name + @" = [^\r\n]*,\r?$", RegexOptions.Multiline), lua);
      Assert.AreEqual(expected + "\n", Run(lua), lua);
    }

    [TestMethod]
    public void TestFieldReadByANestedTypeOfALaterPart() => AssertDeclarationAndReadAgree("A.cs", "B.cs", Field, "count", "count", "5");

    [TestMethod]
    public void TestMethodCalledByANestedTypeOfALaterPart() => AssertDeclarationAndReadAgree("A.cs", "B.cs", Method, "Make()", "Make", "7");

    [TestMethod]
    public void TestPropertyReadByANestedTypeOfALaterPart() => AssertDeclarationAndReadAgree("A.cs", "B.cs", Property, "Prop", "Prop", "9");

    [TestMethod]
    public void TestFieldReadByANestedTypeOfAnEarlierPart() => AssertDeclarationAndReadAgree("B.cs", "A.cs", Field, "count", "count", "5");

    [TestMethod]
    public void TestMethodCalledByANestedTypeOfAnEarlierPart() => AssertDeclarationAndReadAgree("B.cs", "A.cs", Method, "Make()", "Make", "7");

    [TestMethod]
    public void TestPropertyReadByANestedTypeOfAnEarlierPart() => AssertDeclarationAndReadAgree("B.cs", "A.cs", Property, "Prop", "Prop", "9");

    [TestMethod]
    public void TestTheTwoOrdersOfPartsWriteTheSameLua() {
      var members = Field + "\n" + Method + "\n" + Property;
      var read = "count + Make() + Prop";
      var later = Compile("A.cs", Part(members), "B.cs", Nested(read));
      var earlier = Compile("B.cs", Part(members), "A.cs", Nested(read));
      Assert.AreEqual("21\n", Run(later), later);
      Assert.AreEqual("21\n", Run(earlier), earlier);
    }

    [TestMethod]
    public void TestInstanceMembersReadByANestedTypeOfALaterPart() {
      var declaring = Part("private int own = 3;\nprivate int Twice() { return own * 2; }\nprivate int Prop { get; set; } = 4;");
      var nested = Part("class Inner { public int Read(Pool<T> p) { return p.own + p.Twice() + p.Prop; } }\npublic int Go() { return new Inner().Read(this); }");
      var lua = Compile("A.cs", declaring, "B.cs", nested);
      Assert.AreEqual("13\n", Run(lua), lua);
    }

    [TestMethod]
    public void TestMembersUsedOnlyInTheirOwnPartStayLocal() {
      var members = Field + "\n" + Method + "\n" + Property + "\npublic int Own() { return count + Make() + Prop; }";
      var lua = Compile("A.cs", Part(members), "B.cs", Part("class Inner { public int Read() { return 1; } }\npublic int Go() { return Own() + new Inner().Read(); }"));
      StringAssert.Matches(lua, new Regex(@"local count, Make, Prop"), lua);
      Assert.IsFalse(Regex.IsMatch(lua, @"\bcount = 5,|Prop = 9,|Pool_1T\."), lua);
    }
  }
}
