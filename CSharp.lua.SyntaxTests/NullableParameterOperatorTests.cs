using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// An operator whose parameters are nullables (Vector? a, int? b) is no lifted operator: C# calls it with the null, and
  /// it answers. The Lua wrote its call behind a test that no operand is nil, as for a lifted one, so it gave nil or false
  /// without calling it. It is now called as written. A lifted operator is still not called with a null. Each prints in
  /// Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class NullableParameterOperatorTests {
    private const string Members = @"
sealed class Meter {
  public int Value;
  public static int operator +(Meter a, int? b) => a.Value + (b ?? 100);
}

struct Vector {
  public static int Calls;
  public int X;
  public static bool operator ==(Vector? a, Vector? b) {
    Calls++;
    if (!a.HasValue || !b.HasValue) return !a.HasValue && !b.HasValue;
    return a.Value.X == b.Value.X;
  }
  public static bool operator !=(Vector? a, Vector? b) => !(a == b);
  public static Vector? operator +(Vector? a, Vector? b) => a.HasValue ? a : b;
  public override bool Equals(object other) => false;
  public override int GetHashCode() => 0;
}

struct Lifted {
  public int X;
  public static Lifted operator +(Lifted a, Lifted b) => new Lifted { X = a.X + b.X };
}
";

    [TestMethod]
    public void TestAnOperatorTakingNullablesIsCalledWithTheNull() {
      SameAsNet.Prints(@"
var meter = new Meter { Value = 1 };
int? none = null;
int? some = 5;
Console.WriteLine((meter + none) + "" "" + (meter + some));
Vector.Calls = 0;
Vector? vNone = null;
Vector? vSome = new Vector { X = 1 };
var noneIsNull = vNone == null;
var someIsNull = vSome == null;
var differ = vSome != vNone;
Console.WriteLine(noneIsNull + "" "" + someIsNull + "" "" + differ + "" "" + Vector.Calls);
var sum = vNone + vSome;
var other = vNone + vNone;
Console.WriteLine(sum.HasValue + "" "" + sum.Value.X + "" "" + other.HasValue);
Lifted? lNone = null;
Lifted? lSome = new Lifted { X = 2 };
Console.WriteLine((lNone + lSome).HasValue + "" "" + (lSome + lSome).Value.X);", Members);
    }
  }
}
