using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A parameter left out at a call gets its default, which the Lua writes at the call. Five calls wrote none, so the
  /// parameter was nil: the base constructor a constructor calls without naming it, the one a class with no constructor
  /// calls, new Part { ... } with no brackets, an indexer read through ?[ and an indexer set in an object initializer.
  /// Each now gives the default. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class LeftOutDefaultArgumentTests {
    private const string Members = @"
class Part {
  public string Seen;
  public int Count;
  public Part(float scale = 1.5f, int size = 3) { Seen = scale + "":"" + size; }
}

class Several {
  public string Seen;
  public Several(string name, int n) { Seen = name + n; }
  public Several(int n = 7) { Seen = ""n"" + n; }
}

sealed class Wheel : Part {
  public Wheel() { }
}

sealed class Bare : Part {
}

sealed class FromSeveral : Several {
  public FromSeveral() { Seen += ""!""; }
}

sealed class Table {
  public string Seen = """";
  public string this[int index, int scale = 4] {
    get => index + "":"" + scale;
    set => Seen = value + index + "":"" + scale;
  }
}
";

    [TestMethod]
    public void TestALeftOutParameterGetsItsDefault() {
      SameAsNet.Prints(@"
Console.WriteLine(new Wheel().Seen);
Console.WriteLine(new Bare().Seen);
Console.WriteLine(new FromSeveral().Seen);
Console.WriteLine(new Part { Count = 1 }.Seen);
Table table = new Table();
Table none = null;
Console.WriteLine(table?[3] + "" "" + (none?[3] ?? ""none""));
Console.WriteLine(new Table { [1] = ""a"" }.Seen);", Members);
    }
  }
}
