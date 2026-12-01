using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A loop body with a using declaration and then a local function, left with break or continue, stopped the compiler
  /// with an InvalidCastException: the local function's name and the continue flag are declared at the head of the body
  /// after the using declaration's place was noted, and the note then pointed at the statement above it. Each prints in
  /// Lua what it prints on .NET, and each resource is disposed once.
  /// </summary>
  [TestClass]
  public class UsingDeclarationLoopTests {
    private const string Members = @"
class Res : IDisposable {
  public static int Disposed;
  public int Id;
  public Res(int id) { Id = id; }
  public void Dispose() { Disposed++; Console.Write(""d"" + Id + "" ""); }
}
";

    [TestMethod]
    public void TestBreakAfterAUsingDeclarationAndALocalFunction() {
      SameAsNet.Prints(@"
for (int i = 0; i < 5; i++) {
  using var r = new Res(i);
  int Twice() => r.Id * 2;
  if (i == 3) break;
  Console.Write(""b"" + Twice() + "" "");
}
Console.WriteLine(""disposed "" + Res.Disposed);", Members);
    }

    [TestMethod]
    public void TestContinueAfterAUsingDeclarationAndALocalFunction() {
      SameAsNet.Prints(@"
for (int i = 0; i < 5; i++) {
  using var r = new Res(i);
  int Twice() => r.Id * 2;
  if (i % 2 == 1) continue;
  Console.Write(""b"" + Twice() + "" "");
}
Console.WriteLine(""disposed "" + Res.Disposed);", Members);
    }

    [TestMethod]
    public void TestBreakAndContinueInWhileAndForeach() {
      SameAsNet.Prints(@"
int i = 0;
while (true) {
  using var r = new Res(i);
  using var s = new Res(i + 10);
  int Sum() => r.Id + s.Id;
  i++;
  if (i == 2) continue;
  if (i == 4) break;
  Console.Write(""w"" + Sum() + "" "");
}
foreach (var n in new[] { 1, 2, 3, 4 }) {
  using var r = new Res(n * 100);
  int Id() => r.Id;
  string Name() => ""f"" + Id();
  if (n == 2) continue;
  if (n == 4) break;
  Console.Write(Name() + "" "");
}
Console.WriteLine(""disposed "" + Res.Disposed);", Members);
    }
  }
}
