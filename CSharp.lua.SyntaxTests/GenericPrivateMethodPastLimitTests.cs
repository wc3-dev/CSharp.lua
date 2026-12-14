using System.Linq;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A private generic method of a class with more members than Lua has locals is written on the class's table, and was
  /// called by its bare name from a sibling method (a call names a constructed method, which was not found among the
  /// members of the class and so counted as the first of them, a local), which the game failed on as a nil global.
  /// A member is on the table when its index among the methods plus the constructors (one, implicit) exceeds 195 (200 locals
  /// less 5). Many has 200 fillers F0 to F199 at indexes 0 to 199, so Own is index 200, Own2 201, At 202, At2 203 and Plain
  /// 204: 200 + 1 > 195 and so on, each on the table (as are F194 to F199), the 195 fillers before them locals.
  /// </summary>
  [TestClass]
  public class GenericPrivateMethodPastLimitTests {
    private static string Class(string members) {
      var text = new StringBuilder("partial class Many {\n");
      for (var i = 0; i < 200; i++) {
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
  public string At2<T>() where T : Base, new() => Own2<T>(""b"") + Own<T>(""c"", new T());
  public string Plain() => Own<int>(""d"", 4) + Own(""e"", ""f"");
";
      SameAsNet.Prints(@"
var m = new Many();
Console.WriteLine(m.At(5) + "" "" + m.At2<Base>() + "" "" + m.Plain() + "" "" + m.F199());", @"
class Base { public virtual string Id => ""base""; public override string ToString() => Id; }
" + Class(members));
    }
  }
}
