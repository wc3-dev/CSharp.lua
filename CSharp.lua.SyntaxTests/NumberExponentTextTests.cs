using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A number whose text has an exponent was Lua's: 1e+20, and 1e+020 where the C library writes three digits. .NET writes
  /// 1E+20 and 1E-05, with a capital E, a sign and two digits at least, whatever the machine.
  /// </summary>
  [TestClass]
  public class NumberExponentTextTests {
    [TestMethod]
    public void TestExponentFormOfFloatsAndDoubles() {
      SameAsNet.Prints("""
Console.WriteLine(1e20f.ToString());
Console.WriteLine(3e30f.ToString());
Console.WriteLine(1e-5f.ToString());
Console.WriteLine(1.5e-7f.ToString());
Console.WriteLine(1e15f.ToString());
Console.WriteLine((-1e20f).ToString());
Console.WriteLine(4.5e-8f.ToString());
Console.WriteLine(0.0001f.ToString());
Console.WriteLine(0.00001f.ToString());
Console.WriteLine(1e7f.ToString());
Console.WriteLine(1e20.ToString());
Console.WriteLine(1e-5.ToString());
Console.WriteLine(1.5e300.ToString());
Console.WriteLine(1.2345e-10.ToString());
Console.WriteLine(1e21.ToString());
Console.WriteLine(9.9999e-5.ToString());
Console.WriteLine(1E+100.ToString());
Console.WriteLine($"{1e20f} {1e-5f} {2.5e25}");
Console.WriteLine("a" + 1e20f + 1e-6);
Console.WriteLine(1e20f.ToString("G"));
Console.WriteLine((1e20f * 1f).ToString());
Console.WriteLine(((object)1e20f).ToString());
Console.WriteLine(Convert.ToString(1e20f));
Console.WriteLine(Convert.ToString(1e-5));
Console.WriteLine(string.Format("{0} {1}", 1e20f, 1e-5f));
float big = 1e20f; float small = 1e-5f;
Console.WriteLine(big + " " + small + " " + big * 10 + " " + small / 10);
var sb = new StringBuilder(); sb.Append(big).Append(' ').Append(small);
Console.WriteLine(sb.ToString());
""");
    }
  }
}
