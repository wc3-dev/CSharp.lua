using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// int.MinValue / -1 and int.MinValue % -1 (and long's) throw OverflowException on .NET, also unchecked. With the -1 written as
  /// a constant they do in Lua too, at no cost (the call is cheaper than System.div); for any other value the result is -x and 0.
  /// A divisor held in a variable is not tested: that would cost every division.
  /// </summary>
  [TestClass]
  public class DivisionByMinusOneTests {
    [TestMethod]
    public void TestConstantMinusOneDivisor() {
      SameAsNet.Prints("""
void R(string n, Func<object> f) { try { Console.WriteLine(n + ": " + f()); } catch (Exception e) { Console.WriteLine(n + ": EX " + e.GetType().Name); } }
int m = int.MinValue; long lm = long.MinValue; int five = 5; long big = 5000000000L; int neg = -7;
R("div", () => m / -1);
R("rem", () => m % -1);
R("ldiv", () => lm / -1);
R("lrem", () => lm % -1);
R("ldiv const", () => lm / -1L);
R("div unchecked", () => unchecked(m / -1));
R("div5", () => five / -1);
R("rem5", () => five % -1);
R("div neg", () => neg / -1);
R("rem neg", () => neg % -1);
R("ldiv big", () => big / -1);
R("lrem big", () => big % -1);
R("max", () => int.MaxValue / -1);
R("min+1", () => (m + 1) / -1);
R("long as int range", () => (long)int.MinValue / -1);
R("compound", () => { int x = int.MinValue; x /= -1; return x; });
R("compound rem", () => { int x = int.MinValue; x %= -1; return x; });
R("compound ok", () => { int x = 9; x /= -1; return x; });
R("compound rem ok", () => { int x = 9; x %= -1; return x; });
R("compound long", () => { long x = long.MinValue; x /= -1; return x; });
R("short", () => { short s = short.MinValue; return s / -1; });
R("byte", () => { byte b = 200; return b / -1; });
R("uint", () => { uint u = 4000000000; return u / -1L; });
R("nullable", () => { int? x = null; return x / -1; });
R("nullable some", () => { int? x = 8; return x / -1; });
R("other divisors", () => 17 / 5 + " " + -17 / 5 + " " + 17 % -5 + " " + -17 % 5);
""");
    }
  }
}
