using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A nested type is kept in its outer type's table, and an enum's members in the enum's, where the core keeps keys of its
  /// own (Core.lua): one named __index, __call, __name__, base or class took the key's place, and the script stopped as it
  /// loaded, or the enum was taken for no enum. Such a nested type or member is now given another name in Lua, as a class's
  /// member is, and an enum lists its members' C# names for the core, which names, parses and lists them by these. Each
  /// prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class TypeAndEnumMemberNamedLikeRuntimeKeyTests {
    private const string Types = @"
class Outer {
  public class __index { public int V = 1; }
  public struct __name__ { public int V; }
  public class __call { public static int Two() => 2; }
  public class @base { public int V = 4; }
  public interface @default { int Three(); }
  public class Third : @default { public int Three() => 3; }
  public int W = 5;
}

enum Keyed { A, @class, __name__, __metadata__, __assembly__, __ctor__, @default, B, Level2 }

[Flags]
enum KeyedFlags { None = 0, @base = 1, __index = 2, C = 4 }
";

    [TestMethod]
    public void TestANestedTypeNamedLikeARuntimeKey() {
      SameAsNet.Prints(@"
var n = new Outer.__name__ { V = 3 };
Outer.@default d = new Outer.Third();
Console.WriteLine(new Outer.__index().V + "" "" + n.V + "" "" + Outer.__call.Two() + "" "" + new Outer.@base().V + "" "" + d.Three() + "" "" + new Outer().W);", Types);
    }

    [TestMethod]
    public void TestAnEnumMemberNamedLikeARuntimeKey() {
      SameAsNet.Prints(@"
foreach (Keyed k in Enum.GetValues(typeof(Keyed))) {
  Console.Write(k + "" "" + (int)k + "", "");
}
Console.WriteLine();
Console.WriteLine(string.Join("","", Enum.GetNames(typeof(Keyed))) + "" "" + Keyed.@class + "" "" + Keyed.__metadata__.ToString());
Console.WriteLine((Keyed)Enum.Parse(typeof(Keyed), ""class"") + "" "" + (Keyed)Enum.Parse(typeof(Keyed), ""__NAME__"", true) + "" "" + Enum.IsDefined(typeof(Keyed), ""__ctor__"") + "" "" + (Keyed)Enum.Parse(typeof(Keyed), "" Level2 ""));
Console.WriteLine(Enum.IsDefined(typeof(Keyed), ""interface"") + "" "" + Enum.IsDefined(typeof(Keyed), ""B"") + "" "" + Enum.GetName(typeof(Keyed), 6));
Console.WriteLine((KeyedFlags.@base | KeyedFlags.__index) + "" "" + (KeyedFlags.__index | KeyedFlags.C) + "" "" + (KeyedFlags)Enum.Parse(typeof(KeyedFlags), ""base, C""));", Types);
    }
  }
}
