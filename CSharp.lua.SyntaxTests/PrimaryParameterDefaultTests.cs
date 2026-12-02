using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A primary constructor's parameter whose default is no literal (default(T) of a type parameter, a struct's) was set to
  /// that default in the constructor after the parameter was kept, so it read 0, nil or an empty struct. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class PrimaryParameterDefaultTests {
    [TestMethod]
    public void TestAPrimaryConstructorParameterOfATypeParameterOrStruct() {
      SameAsNet.Prints(@"
Console.WriteLine(new Holder<int>(5).Get() + "" "" + new Holder<string>(""s"").Get() + "" "" + new At(new Spot(3), 1).Pos.X + "" "" + new At(new Spot(3), 1));", @"
class Holder<T>(T value) { public T Get() => value; }
struct Spot { public int X; public Spot(int x) { X = x; } public override string ToString() => ""Spot"" + X; }
record At(Spot Pos, int N);
");
    }
  }
}
