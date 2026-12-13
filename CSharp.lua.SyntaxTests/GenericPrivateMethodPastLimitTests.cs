using System.Linq;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A private generic method of a class with more members than Lua has locals is written on the class's table, and was
  /// called by its bare name from a sibling method (a call names a constructed method, which was not found among the
  /// members of the class and so counted as the first of them, a local), which the game failed on as a nil global.
  /// </summary>
  [TestClass]
  public class GenericPrivateMethodPastLimitTests {
    private static string Class(string members) {
      var text = new StringBuilder("partial class Many {\n");
      for (var i = 0; i < 190; i++) {
        text.Append("  public int F" + i + "() => " + i + ";\n");
      }
      return text.Append(members).Append("}\n").ToString();
    }

    [TestMethod]
    public void TestAPrivateGenericMethodCalledFromAGenericSibling() {
      var members = @"
  string Own<T>(string label, T value) => label + value;
  string Own2<T>(string label) where T : Base, new() => label + new T().Id;
  public string At<T>(T value) => Own<T>(""a"", value);
  public string At2<T>() where T : Base, new() => Own2<T>(""b"") + Own<T>(""c"", new T().Id);
  public string Plain() => Own<int>(""d"", 4) + Own(""e"", ""f"");
";
      SameAsNet.Prints(@"
var m = new Many();
Console.WriteLine(m.At(5) + "" "" + m.At2<Base>() + "" "" + m.Plain() + "" "" + m.F189());", @"
class Base { public virtual string Id => ""base""; }
" + Class(members));
    }
  }
}
