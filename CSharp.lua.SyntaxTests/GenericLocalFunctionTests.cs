using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A generic local function called with its type arguments written (Pick&lt;int&gt;(1, 2)) stopped the compiler, which
  /// looked for it among the members of the type; and a static one, whose name is made unique in its type, was called by a
  /// second name whenever its type arguments were given or inferred. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GenericLocalFunctionTests {
    [TestMethod]
    public void TestAGenericLocalFunctionCalledWithItsTypeArguments() {
      SameAsNet.Prints(@"
T Pick<T>(T a, T b) => a;
Console.WriteLine(Pick<int>(1, 2));
Func<string> f = () => Pick<string>(""x"", ""y"");
Console.WriteLine(f());
T Def<T>() => default;
Console.WriteLine(Def<int>() + "" "" + (Def<string>() == null) + "" "" + Def<bool>());
string Name<T>() => typeof(T).Name;
Console.WriteLine(Name<int>() + "" "" + Name<List<string>>());
Func<int, int, int> g = Pick<int>;
Console.WriteLine(g(7, 8));
Func<int> h = () => Def<int>() + Pick<int>(3, 4);
Console.WriteLine(h());
new Inner().Run();", @"
class Inner {
  int k = 5;
  public void Run() {
    T Own<T>(T a) => a;
    Console.WriteLine(Own<int>(k) + "" "" + Own<string>(""i""));
  }
}
");
    }

    [TestMethod]
    public void TestAStaticGenericLocalFunctionIsCalledByItsName() {
      SameAsNet.Prints(@"
static T SPick<T>(T a, T b) => b;
static int Plain(int a) => a;
Console.WriteLine(SPick<int>(1, 2) + "" "" + SPick(3, 4) + "" "" + Plain(5));
Func<int> sh = () => SPick<int>(5, 6);
Console.WriteLine(sh());");
    }
  }
}
