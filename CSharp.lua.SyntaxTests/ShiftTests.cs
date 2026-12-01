using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// C#'s >> of an int keeps its sign and takes its count mod 32; Lua's >> shifts in zeros, so -1 >> 1 was 2147483647 in
  /// the game (seen 11-03) and larger still on the desktop. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class ShiftTests {
    [TestMethod]
    public void TestRightShiftOfAnIntKeepsItsSign() {
      SameAsNet.Prints(@"
int a = -1, b = -8, c = int.MinValue, d = 5, e = -5, n = 2;
Console.WriteLine((a >> 1) + "" "" + (b >> 1) + "" "" + (c >> 31) + "" "" + (d >> 31) + "" "" + (e >> 33) + "" "" + (e >> 0) + "" "" + (b >> 3) + "" "" + (-100 >> n));
var f = -64;
f >>= 3;
Console.WriteLine(f);
int? g = -16;
Console.WriteLine(g >> 2);
short h = -4;
Console.WriteLine(h >> 1);
uint u = 0x80000000;
Console.WriteLine((u >> 4) + "" "" + (d >> 1) + "" "" + (1 << 4 >> 2));");
    }

    // C#'s << of an int takes its count mod 32 too, where Lua's gives 0 for a count of the integer's width or more (32 in
    // the game, 64 on the desktop). A result past int's range is left as every int operator leaves it on the desktop.
    [TestMethod]
    public void TestLeftShiftOfAnIntTakesItsCountMod32() {
      SameAsNet.Prints(@"
int one = 1, three = 3, n = 33, big = 68, minus = -30, k = 4;
Console.WriteLine((one << 33) + "" "" + (three << 64) + "" "" + (one << n) + "" "" + (one << big) + "" "" + (one << minus) + "" "" + (one << k) + "" "" + (one << 4) + "" "" + (3 << 32));
var f = 1;
f <<= 35;
var e = 5;
e <<= n;
Console.WriteLine(f + "" "" + e);
int? g = 1, none = null;
Console.WriteLine((g << 33) + "" "" + (g << n) + "" "" + (none << n) + "" "" + (g << (int?)n));
short s = 3;
byte b = 2;
Console.WriteLine((s << 33) + "" "" + (b << n) + "" "" + (one << n + 1));");
    }

    // C# 11's >>> of an int shifts in zeros, from bit 31; Lua could not load the >>> it was written as.
    [TestMethod]
    public void TestUnsignedRightShiftOfAnInt() {
      SameAsNet.Prints(@"
int neg = -8, pos = 100, n = 33, zero = 0;
Console.WriteLine((neg >>> 1) + "" "" + (neg >>> 0) + "" "" + (neg >>> 28) + "" "" + (neg >>> n) + "" "" + (neg >>> 32) + "" "" + (neg >>> zero) + "" "" + (pos >>> 2) + "" "" + (int.MinValue >>> 31));
int h = -16;
h >>>= 2;
int i = -16;
i >>>= zero;
Console.WriteLine(h + "" "" + i);
int? g = -8, none = null;
Console.WriteLine((g >>> 1) + "" "" + (none >>> 1) + "" "" + (g >>> n));
uint u = 0x80000000;
long l = 64;
short s = -2;
Console.WriteLine((u >>> 4) + "" "" + (l >>> 3) + "" "" + (s >>> 30));");
    }
  }
}
