using System.Linq;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// Lua allows 200 locals in a function, so the members of a class past about 195 are kept in a table instead. A property
  /// written with =>, an indexer, an event's accessors and the static local functions a class hoists were always locals, so
  /// a class with enough of them after its first 190 members stopped the whole script loading.
  /// </summary>
  [TestClass]
  public class ManyLocalsMembersTests {
    private static string Class(int fillers, string members, string name = "Many") {
      var text = new StringBuilder("class " + name + " {\n  public static string Log = \"\";\n");
      for (var i = 0; i < fillers; i++) {
        text.Append("  public int F" + i + "() => " + i + ";\n");
      }
      return text.Append(members).Append("}\n").ToString();
    }

    private static string Each(int count, System.Func<int, string> member) =>
      string.Concat(Enumerable.Range(0, count).Select(member));

    [TestMethod]
    public void TestPropertiesWrittenWithAnArrowPastTheLimit() {
      var members = Each(30, i => "  public int P" + i + " => " + (i + 1) + ";\n")
        + "  private int Hidden => 7;\n  public int ReadHidden => Hidden + 1;\n  public static int Shared => 40;\n";
      SameAsNet.Prints(@"
var m = new Many();
Console.WriteLine(m.P0 + "" "" + m.P15 + "" "" + m.P29 + "" "" + m.ReadHidden + "" "" + Many.Shared + "" "" + m.F189());", Class(190, members));
    }

    [TestMethod]
    public void TestIndexersPastTheLimit() {
      var members = @"
  public string this[int i] => ""int"" + i;
  public string this[long i] => ""long"" + i;
  public string this[string i] => ""string"" + i;
  public string this[char i] => ""char"" + i;
  public string this[byte i] => ""byte"" + i;
  public string this[short i] => ""short"" + i;
  public string this[uint i] => ""uint"" + i;
  public string this[double i] => ""double"" + i;
  private string stored = ""s"";
  public string this[bool i] { get => stored + i; set => stored = value; }
  public string this[float i] { get { return stored + i; } set { stored = value + ""!""; } }
";
      SameAsNet.Prints(@"
var m = new Many();
Console.WriteLine(m[1] + "" "" + m[2L] + "" "" + m[""x""] + "" "" + m['c'] + "" "" + m[(byte)5] + "" "" + m[(short)6] + "" "" + m[7u] + "" "" + m[8.5]);
m[true] = ""t"";
Console.WriteLine(m[true] + "" "" + m[false]);
m[1.5f] = ""u"";
Console.WriteLine(m[2.5f]);", Class(190, members));
    }

    [TestMethod]
    public void TestEventAccessorsPastTheLimit() {
      var members = Each(12, i => "  public event Action E" + i + " { add { Log += \"a" + i + "\"; } remove { Log += \"r" + i + "\"; } }\n");
      SameAsNet.Prints(@"
var m = new Many();
Action f = () => { };
m.E0 += f;
m.E7 += f;
m.E7 -= f;
m.E11 += f;
Console.WriteLine(Many.Log + "" "" + m.F0());", Class(190, members));
    }

    [TestMethod]
    public void TestAccessorsOperatorsAndMethodsPastTheLimit() {
      var members = Each(8, i => "  public int G" + i + " { get => " + i + "; }\n  public int H" + i + " { get { return " + i + "; } }\n")
        + "  public int V { get; set; }\n"
        + "  public static Many operator +(Many a, Many b) => new Many { V = a.V + b.V };\n"
        + "  public static Many operator -(Many a, Many b) => new Many { V = a.V - b.V };\n"
        + "  public static implicit operator int(Many a) => a.V;\n";
      SameAsNet.Prints(@"
var m = new Many { V = 5 } + new Many { V = 4 } - new Many { V = 2 };
int n = m;
Console.WriteLine(n + "" "" + m.G7 + "" "" + m.H7 + "" "" + m.F100());", Class(190, members));
    }

    [TestMethod]
    public void TestStaticLocalFunctionsHoistedPastTheLimit() {
      var members = "  public int Total(int x) {\n"
        + Each(80, i => "    static int L" + i + "(int y) => y + " + i + ";\n")
        + "    return " + string.Join(" + ", Enumerable.Range(0, 80).Select(i => "L" + i + "(x)")) + ";\n  }\n";
      SameAsNet.Prints(@"Console.WriteLine(new Many().Total(1) + "" "" + new Many().F100());", Class(130, members));
    }
  }
}
