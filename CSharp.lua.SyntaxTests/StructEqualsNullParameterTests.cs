using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A struct's == against null is lifted, and never calls the operator, only when both its parameters are the same struct.
  /// With a second parameter that can itself be null (string b) C# calls the operator with the null. The Lua wrote
  /// vec == null as vec == nil whenever the first parameter was a struct, so vec == null, vec != null and vec == (string)null
  /// never called it. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class StructEqualsNullParameterTests {
    private const string Members = @"
struct Vec {
  public int X;
  public static bool operator ==(Vec a, string b) { Console.WriteLine(""Vec==string "" + (b == null ? ""null"" : b)); return b == null; }
  public static bool operator !=(Vec a, string b) { Console.WriteLine(""Vec!=string "" + (b == null ? ""null"" : b)); return b != null; }
  public static bool operator ==(string a, Vec b) { Console.WriteLine(""string==Vec "" + (a == null ? ""null"" : a)); return a == null; }
  public static bool operator !=(string a, Vec b) { Console.WriteLine(""string!=Vec "" + (a == null ? ""null"" : a)); return a != null; }
  public override bool Equals(object other) => false;
  public override int GetHashCode() => 0;
}

struct Same {
  public int X;
  public static bool operator ==(Same a, Same b) { Console.WriteLine(""Same==Same""); return a.X == b.X; }
  public static bool operator !=(Same a, Same b) => !(a == b);
  public override bool Equals(object other) => false;
  public override int GetHashCode() => 0;
}

struct ByIn {
  public int X;
  public static bool operator ==(in ByIn a, in ByIn b) { Console.WriteLine(""ByIn==ByIn""); return a.X == b.X; }
  public static bool operator !=(in ByIn a, in ByIn b) => !(a == b);
  public override bool Equals(object other) => false;
  public override int GetHashCode() => 0;
}

struct Boxed {
  public int X;
  public static bool operator ==(Boxed? a, Boxed? b) { Console.WriteLine(""Boxed?==Boxed?""); return !a.HasValue && !b.HasValue; }
  public static bool operator !=(Boxed? a, Boxed? b) => !(a == b);
  public override bool Equals(object other) => false;
  public override int GetHashCode() => 0;
}
";

    [TestMethod]
    public void TestStructEqualsNull() {
      SameAsNet.Prints(@"
var vec = new Vec { X = 1 };
Console.WriteLine(vec == null);", Members);
    }

    [TestMethod]
    public void TestStructNotEqualsNull() {
      SameAsNet.Prints(@"
var vec = new Vec { X = 1 };
Console.WriteLine(vec != null);", Members);
    }

    [TestMethod]
    public void TestStructEqualsCastNull() {
      SameAsNet.Prints(@"
var vec = new Vec { X = 1 };
Console.WriteLine(vec == (string)null);", Members);
    }

    [TestMethod]
    public void TestNullEqualsStruct() {
      SameAsNet.Prints(@"
var vec = new Vec { X = 1 };
Console.WriteLine(null == vec);", Members);
    }

    [TestMethod]
    public void TestNullNotEqualsStruct() {
      SameAsNet.Prints(@"
var vec = new Vec { X = 1 };
Console.WriteLine(null != vec);", Members);
    }

    [TestMethod]
    public void TestCastNullEqualsStruct() {
      SameAsNet.Prints(@"
var vec = new Vec { X = 1 };
Console.WriteLine((string)null == vec);", Members);
    }

    [TestMethod]
    public void TestLiftedOperatorOfTheSameStructIsStillANilCheck() {
      SameAsNet.Prints(@"
var same = new Same { X = 1 };
Same? none = null;
Same? some = new Same { X = 1 };
Console.WriteLine((same == null) + "" "" + (same != null) + "" "" + (null == same) + "" "" + (null != same));
Console.WriteLine((none == null) + "" "" + (none != null) + "" "" + (some == null) + "" "" + (some != null) + "" "" + (null == some));", Members);
    }

    [TestMethod]
    public void TestLiftedOperatorWithInParametersIsStillANilCheck() {
      SameAsNet.Prints(@"
var byIn = new ByIn { X = 1 };
Console.WriteLine((byIn == null) + "" "" + (byIn != null) + "" "" + (null == byIn));", Members);
    }

    [TestMethod]
    public void TestOperatorOfNullablesIsCalledWithTheNull() {
      SameAsNet.Prints(@"
var boxed = new Boxed { X = 1 };
Boxed? none = null;
Console.WriteLine((boxed == null) + "" "" + (boxed != null) + "" "" + (null == boxed));
Console.WriteLine((none == null) + "" "" + (none != null) + "" "" + (null != none));", Members);
    }
  }
}
