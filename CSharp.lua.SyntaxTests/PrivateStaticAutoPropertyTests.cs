using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A private static auto-property or field-like event is kept, as a private static field is, only in a local of the
  /// chunk its type is written in. Named through its type (Case.Size) inside that type, it was read from and written to the
  /// type's table, where it is not: the read was nil. It is now the local, as Size alone is. Each prints in Lua what it
  /// prints on .NET.
  /// </summary>
  [TestClass]
  public class PrivateStaticAutoPropertyTests {
    private const string Members = @"
static class Holder {
  static int Size { get; set; } = 3;
  static string Name { get; } = ""n"";
  static event Action Changed;
  public static string Run() {
    var text = Holder.Size + "" "" + Size + "" "" + Holder.Name;
    Holder.Size = 8;
    Holder.Size += 1;
    text += "" "" + Size + "" "" + Holder.Size;
    var count = 0;
    Holder.Changed += () => count++;
    Holder.Changed?.Invoke();
    Changed?.Invoke();
    return text + "" "" + count;
  }
}
";

    [TestMethod]
    public void TestAPrivateStaticAutoPropertyNamedThroughItsType() {
      SameAsNet.Prints(@"
Console.WriteLine(Holder.Run());", Members);
    }
  }
}
