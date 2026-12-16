using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// char.CompareTo gave -1, 0 or 1, where .NET gives the difference of the two chars ('c'.CompareTo('a') is 2); so do
  /// byte, sbyte, short and ushort, and Comparer&lt;char&gt;.Default. int, long, uint, double, bool and string give the sign.
  /// </summary>
  [TestClass]
  public class CharCompareToTests {
    [TestMethod]
    public void TestCompareToOfCharsAndSmallIntegers() {
      SameAsNet.Prints("""
Console.WriteLine('c'.CompareTo('a'));
Console.WriteLine('a'.CompareTo('c'));
Console.WriteLine('a'.CompareTo('a'));
char x = 'z', y = 'A';
Console.WriteLine(x.CompareTo(y));
Console.WriteLine(y.CompareTo(x));
Console.WriteLine(x.CompareTo((object)y));
Console.WriteLine(char.MaxValue.CompareTo('\0'));
Console.WriteLine(((char)200).CompareTo((char)100));
Console.WriteLine(((char)1000).CompareTo((char)5));
Console.WriteLine(1.CompareTo(5));
Console.WriteLine(5.CompareTo(1));
Console.WriteLine(5L.CompareTo(1L));
Console.WriteLine(5.5.CompareTo(1.5));
Console.WriteLine(((byte)5).CompareTo((byte)1));
Console.WriteLine(((short)5).CompareTo((short)100));
Console.WriteLine(((sbyte)5).CompareTo((sbyte)100));
Console.WriteLine(((ushort)5).CompareTo((ushort)100));
Console.WriteLine(((uint)5).CompareTo((uint)100));
Console.WriteLine(true.CompareTo(false));
Console.WriteLine("abc".CompareTo("abd"));
var list = new List<char> { 'c', 'a', 'b' };
list.Sort();
Console.WriteLine(string.Join("", list));
list.Sort((p, q) => q.CompareTo(p));
Console.WriteLine(string.Join("", list));
Console.WriteLine(Comparer<char>.Default.Compare('c', 'a'));
Console.WriteLine(Comparer<int>.Default.Compare(9, 1));
Console.WriteLine(string.Join("", "hello".OrderBy(c => c)));
Console.WriteLine("hello".Max());
""");
    }
  }
}
