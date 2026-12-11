using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// char.IsLetter, IsUpper, IsLower, ToUpper and ToLower knew the ASCII letters and a few ranges of Greek and Cyrillic
  /// (IsLetter was false for an 'é', ToUpper of a final sigma gave the wrong char); they now read a table of .NET's own data
  /// from 128 up; so do IsDigit, IsNumber, IsPunctuation, IsSymbol, IsSeparator, IsWhiteSpace and GetNumericValue. Each prints in
  /// Lua what it prints on .NET, for every char of the Basic Multilingual Plane.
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

    [TestMethod]
    public void TestEveryCharsClass() {
      SameAsNet.Prints(@"
int[] counts = new int[8], sums = new int[8];
for (int i = 0; i < 65536; i++) {
  char c = (char)i;
  bool[] r = { char.IsDigit(c), char.IsNumber(c), char.IsPunctuation(c), char.IsSymbol(c), char.IsWhiteSpace(c), char.IsSeparator(c), char.IsControl(c), char.IsLetterOrDigit(c) };
  for (int k = 0; k < 8; k++) if (r[k]) { counts[k]++; sums[k] = (sums[k] * 31 + i) % 1000003; }
}
Console.WriteLine(string.Join("" "", counts));
Console.WriteLine(string.Join("" "", sums));");
    }

    [TestMethod]
    public void TestEveryCharsNumericValue() {
      SameAsNet.Prints(@"
int known = 0, whole = 0, sum = 0;
for (int i = 0; i < 65536; i++) {
  double v = char.GetNumericValue((char)i);
  if (v == -1) continue;
  known++;
  if (v == System.Math.Floor(v)) whole++;
  sum = (int)((sum * 31L + (long)System.Math.Round(v * 1000000) + i) % 1000003);
}
Console.WriteLine(known + "" "" + whole + "" "" + sum);
Console.WriteLine(char.GetNumericValue('\u00bd') + "" "" + char.GetNumericValue('\u0663') + "" "" + char.GetNumericValue('\u2155') + "" "" + char.GetNumericValue('\u0f33') + "" "" + char.GetNumericValue('\u4e00') + "" "" + char.GetNumericValue(""a7"", 1));");
    }

    [TestMethod]
    public void TestClassesOfSingleChars() {
      SameAsNet.Prints(@"
char beng = (char)0x9E8, frac = (char)0xBD, euro = (char)0x20AC, dash = (char)0x2014, quote = (char)0x201C, nbsp = (char)0xA0, ogham = (char)0x1680, mongol = (char)0x180E, ideo = (char)0x3000, nel = (char)0x85;
Console.WriteLine(char.IsDigit(beng) + "" "" + char.IsNumber(beng) + "" "" + char.IsNumber(frac) + "" "" + char.IsDigit(frac) + "" "" + char.IsLetterOrDigit(beng));
Console.WriteLine(char.IsSymbol(euro) + "" "" + char.IsPunctuation(dash) + "" "" + char.IsPunctuation(quote) + "" "" + char.IsSymbol(dash) + "" "" + char.IsPunctuation(""a!"", 1));
Console.WriteLine(char.IsSeparator(nbsp) + "" "" + char.IsSeparator(ogham) + "" "" + char.IsSeparator(mongol) + "" "" + char.IsWhiteSpace(mongol) + "" "" + char.IsSeparator(ideo) + "" "" + char.IsWhiteSpace(nel) + "" "" + char.IsControl(nel));");
    }
  }
}
