using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The core keeps keys of its own in a type's table (Core.lua): class while a static constructor waits, default for
  /// default(T), base, static and interface while the type is defined, __assembly__ and others. A field, method or
  /// property of one of these names took the key's place: default(Thing) called the field default, a static constructor
  /// read @class as the type's kind, and a member @base stopped the script while it loaded. Such a member is now given
  /// another name in Lua, as one named __index already was. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class MemberNamedLikeRuntimeKeyTests {
    private const string Members = @"
sealed class WithClass {
  public static int @class = 4;
  public static int Made;
  static WithClass() { Made = @class + 1; }
}

sealed class WithDefault {
  public int @default = 4;
}

struct DefaultInStruct {
  public int @default;
  public int Other;
  public DefaultInStruct(int other) { @default = 3; Other = other; }
}

class Keys {
  public int @base = 1;
  public static int @static = 2;
  public int @interface() => 3;
  public int __assembly__ { get; set; } = 4;
  public int __metatable = 5;
  public string Text() => @base + "" "" + @static + "" "" + @interface() + "" "" + __assembly__ + "" "" + __metatable;
}

struct Pairs {
  public int __pairs;
  public Pairs(int n) { __pairs = n; }
}

static class Make {
  public static T Default<T>() => default!;
}
";

    [TestMethod]
    public void TestAMemberNamedLikeARuntimeKey() {
      SameAsNet.Prints(@"
Console.WriteLine(WithClass.@class + "" "" + WithClass.Made);
var thing = new WithDefault();
Console.WriteLine(thing.@default + "" "" + (Make.Default<WithDefault>() == null) + "" "" + Make.Default<int>());
var s = new DefaultInStruct(4);
Console.WriteLine(s.@default + "" "" + s.Other + "" "" + Make.Default<DefaultInStruct>().Other);
Console.WriteLine(new Keys().Text());
var p = new Pairs(6);
Console.WriteLine(p.__pairs + "" "" + p.Equals(new Pairs(6)) + "" "" + p.Equals(new Pairs(7)));", Members);
    }
  }
}
