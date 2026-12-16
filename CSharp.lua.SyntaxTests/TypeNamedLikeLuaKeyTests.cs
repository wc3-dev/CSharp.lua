using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A type named like a key of the Lua (class __index, class @base, class __call) is written under another name there
  /// (__index_), which its Type.Name, GetType().Name and FullName showed. They show the name of the code, also for a type
  /// nested in one, a struct, an interface, a record and a type in a namespace.
  /// </summary>
  [TestClass]
  public class TypeNamedLikeLuaKeyTests {
    private const string Types = """
namespace Maps.Deep {
  class __index { }
  struct __newindex { }
  interface __gc { }
  record __call(int X);
  class @base { public class __tostring { } public struct @end { } }
}
""";

    [TestMethod]
    public void TestNamesOfTypesNamedLikeKeysOfTheLua() {
      SameAsNet.Prints("""
Console.WriteLine(typeof(Maps.Deep.__index).Name);
Console.WriteLine(typeof(Maps.Deep.__index).FullName);
Console.WriteLine(new Maps.Deep.__index().GetType().Name);
Console.WriteLine(new Maps.Deep.__index().GetType().FullName);
Console.WriteLine(new Maps.Deep.__index());
Console.WriteLine(typeof(Maps.Deep.__newindex).FullName);
Console.WriteLine(typeof(Maps.Deep.__gc).Name);
Console.WriteLine(typeof(Maps.Deep.__call).FullName);
Console.WriteLine(new Maps.Deep.__call(3));
Console.WriteLine(typeof(Maps.Deep.@base).Name);
Console.WriteLine(typeof(Maps.Deep.@base).FullName);
Console.WriteLine(typeof(Maps.Deep.@base.__tostring).Name);
Console.WriteLine(typeof(Maps.Deep.@base.__tostring).FullName);
Console.WriteLine(typeof(Maps.Deep.@base.@end).FullName);
Console.WriteLine(new Maps.Deep.@base.__tostring().GetType().FullName);
Console.WriteLine(typeof(Maps.Deep.__index).Namespace);
Console.WriteLine(new Maps.Deep.@base() is Maps.Deep.@base);
Console.WriteLine(typeof(Maps.Deep.__index) == new Maps.Deep.__index().GetType());
""", Types);
    }
  }
}
