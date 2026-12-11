using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// char.IsLetter, IsUpper, IsLower, ToUpper and ToLower knew the ASCII letters and a few ranges of Greek and Cyrillic
  /// (IsLetter was false for an 'é', ToUpper of a final sigma gave the wrong char); they now read a table of .NET's own data
  /// from 128 up. Each prints in Lua what it prints on .NET, for every char of the Basic Multilingual Plane.
  /// </summary>
  [TestClass]
  public class WideCharCaseTests {
    [TestMethod]
    public void TestEveryCharsLetterAndCase() {
      SameAsNet.Prints(@"
int letters = 0, uppers = 0, lowers = 0, ups = 0, lows = 0, letterSum = 0, upperSum = 0, lowerSum = 0, upSum = 0, lowSum = 0, orDigit = 0;
for (int i = 0; i < 65536; i++) {
  char c = (char)i;
  if (char.IsLetter(c)) { letters++; letterSum = (letterSum * 31 + i) % 1000003; }
  if (char.IsUpper(c)) { uppers++; upperSum = (upperSum * 31 + i) % 1000003; }
  if (char.IsLower(c)) { lowers++; lowerSum = (lowerSum * 31 + i) % 1000003; }
  if (char.ToUpper(c) != c) { ups++; upSum = (upSum * 31 + char.ToUpper(c)) % 1000003; }
  if (char.ToLowerInvariant(c) != c) { lows++; lowSum = (lowSum * 31 + char.ToLowerInvariant(c)) % 1000003; }
  if (char.IsLetterOrDigit(c) && !char.IsDigit(c)) orDigit++;
}
Console.WriteLine(letters + "" "" + uppers + "" "" + lowers + "" "" + ups + "" "" + lows + "" "" + orDigit);
Console.WriteLine(letterSum + "" "" + upperSum + "" "" + lowerSum + "" "" + upSum + "" "" + lowSum);");
    }

    [TestMethod]
    public void TestLettersAndCaseOfSingleChars() {
      SameAsNet.Prints(@"
int n = 0xE9;
char e = (char)n, sigma = (char)0x3C2, big = (char)0x410, han = (char)0x4E2D, dz = (char)0x1C5, sharp = (char)0xDF, smile = (char)0x263A;
Console.WriteLine(char.IsLetter(e) + "" "" + char.IsLower(e) + "" "" + char.IsUpper(e) + "" "" + (int)char.ToUpper(e) + "" "" + (int)char.ToUpper(sigma) + "" "" + (int)char.ToLower(big));
Console.WriteLine(char.IsLetter(han) + "" "" + char.IsUpper(han) + "" "" + (int)char.ToUpper(dz) + "" "" + (int)char.ToLower(dz) + "" "" + (int)char.ToUpper(sharp) + "" "" + char.IsLetter(smile));
Console.WriteLine(char.IsLetter(""é"", 0) + "" "" + char.ToUpper('a') + char.ToLower('Z') + char.ToUpper('1'));");
    }
  }
}
