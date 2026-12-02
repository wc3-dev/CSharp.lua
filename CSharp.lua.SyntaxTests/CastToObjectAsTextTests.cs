using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A char or an enum cast to object where it is joined to text or put in an interpolation hole ("x" + (object)c) showed
  /// its number: the box names it on .NET, and in Lua the box is the number. Such a value is now made text as the char or
  /// enum itself is. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class CastToObjectAsTextTests {
    private const string Types = @"
enum Colour { Red, Green }
";

    [TestMethod]
    public void TestACharOrEnumCastToObjectAsText() {
      SameAsNet.Prints(@"
var letter = (char)65;
var colour = Colour.Green;
Console.WriteLine(""x"" + (object)letter + (object)colour + $""<{(object)colour}|{(object)letter}>"" + ((object)Colour.Red) + (object)(Colour)0);", Types);
    }
  }
}
