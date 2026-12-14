using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// System.ValueTuple is one generic of every arity, which keeps its constructed types in one cache keyed by the argument
  /// list. A tuple of three registered before one of two left the shorter list's slot holding the longer one's node, so
  /// List&lt;(int, int)&gt; was handed a plain table in place of a class and the load died in the name of the type.
  /// <para>
  /// Within one file CSharp.lua writes the generic types it imports shortest name first (ValueTupleInt32Int32 before
  /// ValueTupleInt32Int32String), so the two have to be in two files, written in the order of their names: what the first
  /// file imports is made before what the second does. Each prints in Lua what it prints on .NET.
  /// </para>
  /// </summary>
  [TestClass]
  public class ValueTupleArityTests {
    private const string Longer = @"
using System;

class Runner {
  public static (int, int, string) RunAll() => (1, 2, ""a"");
}
";

    private const string Shorter = @"
using System;
using System.Collections.Generic;

class Program {
  static List<(int, int)> pairs = new List<(int, int)>();
  public static void Main() {
    pairs.Add((3, 4));
    var r = Runner.RunAll();
    var d = new Dictionary<int, (int, int)>();
    d[1] = (5, 6);
    Console.WriteLine(r.Item3 + "" "" + pairs.Count + "" "" + pairs[0].Item2 + "" "" + d[1].Item1 + "" "" + r.Item2);
  }
}
";

    [TestMethod]
    public void TestATupleOfThreeMadeBeforeATupleOfTwo() {
      SameAsNet.PrintsInFiles(Longer, Shorter);
    }

    [TestMethod]
    public void TestATupleOfTwoMadeBeforeATupleOfThree() {
      SameAsNet.PrintsInFiles(Shorter, Longer);
    }
  }
}
