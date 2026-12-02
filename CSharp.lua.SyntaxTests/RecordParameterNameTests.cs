using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A record kept a positional parameter in a field of the parameter's Lua name, which is not always its property's: a
  /// property named like a key of the core (base, static, __index) is given another name in Lua, as any member is, and a
  /// parameter named like a member the code around the record keeps in a local (a method, a static field, a getQ) is given
  /// another name, as any local is. The property then read nil, as did the deconstruction, and ToString showed the Lua name
  /// (base1) or no value. A class's primary constructor parameter named like such a key put its field's default in the
  /// class's table, where it took the key's place, and the script stopped. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class RecordParameterNameTests {
    private const string Records = @"
record Keyed(int @base, int @static, int __index, int Y);
record struct KeyedValue(int @class, int __metadata__);
record Declared {
  public int @default { get; init; }
  public int Twice => @default * 2;
}
record WithBody(int X) {
  public int @interface => X + 1;
}
record Derived(int @base, int Y, int Z) : Keyed(@base, 0, 0, Y);
record Plain(int A, int B2);
record OnPlain(int A, int C) : Plain(A, 7);

class Holder {
  static int Size(int n) => n;
  static int count = 3;
  static int Q => 8;
  public record Shape(int Sides, int Size, int count, int getQ) {
    public int Area => Size * Sides;
  }
  public static string Text() => Size(1) + "" "" + count + "" "" + Q;
}

class Primary(int @base, int @static, int __metadata__) {
  public int Sum => @base + @static + __metadata__;
}
";

    [TestMethod]
    public void TestARecordPropertyNamedLikeACoreKey() {
      SameAsNet.Prints(@"
var k = new Keyed(1, 2, 3, 4);
var (a, b, c, d) = k;
Console.WriteLine(k.@base + "" "" + k.@static + "" "" + k.__index + "" "" + k.Y + "" "" + a + b + c + d);
Console.WriteLine(k);
var w = k with { @base = 9 };
Console.WriteLine(w + "" "" + (w == k) + "" "" + (k == new Keyed(1, 2, 3, 4)) + "" "" + k.Equals(w));
var v = new KeyedValue(5, 6);
var (e, f) = v;
Console.WriteLine(v + "" "" + v.@class + "" "" + e + f + "" "" + (v == new KeyedValue(5, 6)));
Console.WriteLine(new Declared { @default = 7 } + "" "" + new WithBody(2) + "" "" + new WithBody(2).@interface);
var g = new Derived(1, 2, 3);
var (x, y, z) = g;
Console.WriteLine(g + "" "" + g.@base + "" "" + x + y + z);", Records);
    }

    // The core's Deconstruct gave a record's first members, which for a record derived from a positional one are its
    // base's: OnPlain(1, 2) gave 1 and 7.
    [TestMethod]
    public void TestADerivedRecordDeconstructsItsOwnParameters() {
      SameAsNet.Prints(@"
var (x, y) = new OnPlain(1, 2);
var (p, q) = new Plain(3, 4);
Console.WriteLine(x + "" "" + y + "" "" + (new OnPlain(1, 2) is (1, 2)) + "" "" + p + q + "" "" + new OnPlain(1, 2));", Records);
    }

    [TestMethod]
    public void TestARecordParameterNamedLikeALocalOfTheCodeAround() {
      SameAsNet.Prints(@"
var s = new Holder.Shape(4, 5, 6, 7);
var (a, b, c, d) = s;
Console.WriteLine(s.Size + "" "" + s.count + "" "" + s.getQ + "" "" + s.Area + "" "" + a + b + c + d);
Console.WriteLine(s);
var t = s with { Size = 9 };
Console.WriteLine(t.Size + "" "" + t.Area + "" "" + (t == s) + "" "" + (s == new Holder.Shape(4, 5, 6, 7)));
Console.WriteLine(Holder.Text());", Records);
    }

    [TestMethod]
    public void TestAPrimaryConstructorParameterNamedLikeACoreKey() {
      SameAsNet.Prints(@"Console.WriteLine(new Primary(1, 2, 3).Sum);", Records);
    }
  }
}
