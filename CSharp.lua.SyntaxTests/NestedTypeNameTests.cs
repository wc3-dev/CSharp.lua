using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The Name of a type declared in another is its own name (Inner); its FullName joins it to the outer one with a +. The
  /// Lua gave Outer+Inner for the Name. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class NestedTypeNameTests {
    private const string Members = @"
namespace Shapes {
  public static class Outer {
    public sealed class Inner {
      public sealed class Deeper { }
    }
  }
}

static class Plain {
  public sealed class Inside { }
}
";

    [TestMethod]
    public void TestTheNameOfANestedType() {
      SameAsNet.Prints(@"
Console.WriteLine(typeof(Shapes.Outer.Inner).Name + "" "" + new Shapes.Outer.Inner().GetType().Name + "" "" + typeof(Shapes.Outer.Inner.Deeper).Name);
Console.WriteLine(typeof(Plain.Inside).Name + "" "" + typeof(Shapes.Outer).Name + "" "" + typeof(Program).Name);
Console.WriteLine(typeof(Shapes.Outer.Inner).FullName + "" "" + typeof(Shapes.Outer.Inner).Namespace);", Members);
    }
  }
}
