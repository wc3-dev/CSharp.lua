using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// System.ValueTuple is one generic of every arity, which keeps its constructed types in one cache keyed by the argument
  /// list. A tuple of three registered before one of two (or the other way round) left the shorter list's slot holding the
  /// longer one's node, so List&lt;(int, int)&gt; was handed a plain table in place of a class and the load died in the name
  /// of the type. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class ValueTupleArityTests {
    [TestMethod]
    public void TestATupleOfThreeBeforeATupleOfTwo() {
      SameAsNet.Prints(@"
var longer = new List<(int, int, string)>();
longer.Add((1, 2, ""a""));
var shorter = new List<(int, int)>();
shorter.Add((3, 4));
shorter.Add((5, 6));
Console.WriteLine(longer.Count + "" "" + shorter.Count + "" "" + longer[0].Item3 + "" "" + shorter[1].Item2);");
    }

    [TestMethod]
    public void TestATupleOfTwoBeforeATupleOfThree() {
      SameAsNet.Prints(@"
var shorter = new List<(int, int)>();
shorter.Add((3, 4));
var longer = new List<(int, int, string)>();
longer.Add((1, 2, ""a""));
longer.Add((7, 8, ""b""));
Console.WriteLine(shorter.Count + "" "" + longer.Count + "" "" + longer[1].Item3 + "" "" + shorter[0].Item1);");
    }

    [TestMethod]
    public void TestTuplesOfSeveralLengthsInOneProgram() {
      SameAsNet.Prints(@"
var d = new Dictionary<(int, int, int, int), string>();
d[(1, 2, 3, 4)] = ""four"";
var t = new List<(int, int, int)>();
t.Add((1, 2, 3));
var a = new List<(int, int)>();
a.Add((1, 2));
var s = new List<(int, string)>();
s.Add((1, ""x""));
Console.WriteLine(d.Count + "" "" + t.Count + "" "" + a.Count + "" "" + s.Count + "" "" + d[(1, 2, 3, 4)]);");
    }
  }
}
