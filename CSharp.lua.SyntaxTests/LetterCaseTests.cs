using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The case of a text with a letter from 0x80 up: in Lua a text is its UTF-8 bytes, and ToUpper, ToLower and the
  /// comparisons that ignore case left every such letter as it was. They now map Latin, Greek, Cyrillic and the rest of the
  /// Basic Multilingual Plane as .NET's invariant culture does, so each prints in Lua what it prints on .NET. A text with no
  /// such letter takes Lua's own way, as it did.
  /// </summary>
  [TestClass]
  public class LetterCaseTests {
    // One letter as text (its UTF-8 in Lua), and a number that tells a text apart from another by its letters.
    private const string Helpers = @"
static class T {
  public static string Of(int code) { return new Rune(code).ToString(); }
  public static long Sum(string s) { long sum = 0; foreach (var rune in s.EnumerateRunes()) sum = (sum * 31 + rune.Value) % 1000003; return sum; }
  public static string Codes(string s) { var sb = new StringBuilder(); foreach (var rune in s.EnumerateRunes()) sb.Append(rune.Value).Append(' '); return sb.ToString(); }
}";

    // Every letter of the blocks, one at a time, upper and lower, with each of the four members.
    private static string EveryLetter(int from, int to) {
      return @"
int changedUp = 0, changedLow = 0, same = 0, sumUp = 0, sumLow = 0, bad = 0, ignoreEquals = 0, ignoreCompare = 0, ignoreStarts = 0, keyed = 0;
var dictionary = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
for (int i = " + from + "; i <= " + to + @"; i++) {
  if (i >= 0xD800 && i <= 0xDFFF) continue;
  string s = T.Of(i);
  string up = s.ToUpper(), low = s.ToLower(), upInv = s.ToUpperInvariant(), lowInv = s.ToLowerInvariant();
  if (up != upInv || low != lowInv) bad++;
  if (up != s) { changedUp++; sumUp = (int)((sumUp * 31L + T.Sum(up)) % 1000003); }
  if (low != s) { changedLow++; sumLow = (int)((sumLow * 31L + T.Sum(low)) % 1000003); }
  if (up == s && low == s) same++;
  if (string.Equals(s, up, StringComparison.OrdinalIgnoreCase) && string.Equals(low, s, StringComparison.OrdinalIgnoreCase) && s.Equals(up, StringComparison.OrdinalIgnoreCase)) ignoreEquals++;
  // U+1E9B is the one letter whose culture compare ignoring case (ICU) does not take for its capital; Lua does.
  if ((string.Compare(s, up, true) == 0 || i == 0x1E9B) && string.Compare(low, s, StringComparison.OrdinalIgnoreCase) == 0) ignoreCompare++;
  if (("">"" + s + ""<"").StartsWith("">"" + up, StringComparison.OrdinalIgnoreCase) && (""<"" + s).EndsWith(low, StringComparison.OrdinalIgnoreCase)) ignoreStarts++;
  dictionary[low] = i;
  if (dictionary.ContainsKey(up)) keyed++;
}
Console.WriteLine(changedUp + "" "" + changedLow + "" "" + same + "" "" + bad);
Console.WriteLine(sumUp + "" "" + sumLow);
Console.WriteLine(ignoreEquals + "" "" + ignoreCompare + "" "" + ignoreStarts + "" "" + keyed + "" "" + dictionary.Count);";
    }

    [TestMethod]
    public void TestEveryLatinLetter() {
      SameAsNet.Prints(EveryLetter(0x80, 0x24F), Helpers);
    }

    [TestMethod]
    public void TestEveryGreekAndCyrillicLetter() {
      SameAsNet.Prints(EveryLetter(0x370, 0x52F), Helpers);
    }

    [TestMethod]
    public void TestEveryLetterOfArmenianAndGeorgian() {
      SameAsNet.Prints(EveryLetter(0x530, 0x10FF), Helpers);
    }

    [TestMethod]
    public void TestEveryLetterOfTheExtendedLatinAndGreek() {
      SameAsNet.Prints(EveryLetter(0x13A0, 0x13FF), Helpers);
      SameAsNet.Prints(EveryLetter(0x1C80, 0x1FFF), Helpers);
      SameAsNet.Prints(EveryLetter(0x2100, 0x24FF), Helpers);
    }

    [TestMethod]
    public void TestEveryLetterOfTheLastBlocks() {
      SameAsNet.Prints(EveryLetter(0x2C00, 0x2D2F), Helpers);
      SameAsNet.Prints(EveryLetter(0xA640, 0xA7FF), Helpers);
      SameAsNet.Prints(EveryLetter(0xFB00, 0xFFFF), Helpers);
    }

    [TestMethod]
    public void TestWordsOfSeveralLanguages() {
      SameAsNet.Prints(@"
string[] words = { ""Åsa Björk åäö ÅÄÖ"", ""Räksmörgås"", ""Zażółć gęślą jaźń ŁÓDŹ"", ""Ünal Çelik ğüşıöç İSTANBUL ıi Iİ"",
  ""Straße STRASSE ß ẞ"", ""Привет, Мир! ёЁ їЇ"", ""ΑΘΗΝΑ Αθήνα ς Σ σ ΐ"", ""café ÉCOLE"", ""no letters here 123"", ""ÿŸ µ"", """" };
foreach (var w in words) {
  Console.WriteLine(T.Codes(w.ToUpper()));
  Console.WriteLine(T.Codes(w.ToLower()));
  Console.WriteLine(T.Codes(w.ToUpperInvariant()) + T.Codes(w.ToLowerInvariant()));
  Console.WriteLine(w.Equals(w.ToUpper(), StringComparison.OrdinalIgnoreCase) + "" "" + string.Compare(w, w.ToLower(), true) + "" "" + string.Equals(w.ToUpper(), w.ToLower(), StringComparison.OrdinalIgnoreCase));
}", Helpers);
    }

    [TestMethod]
    public void TestTheTurkishIsAreWhatInvariantDoes() {
      SameAsNet.Prints(@"
string s = ""I ı i İ"";
Console.WriteLine(T.Codes(s.ToUpper()));
Console.WriteLine(T.Codes(s.ToLower()));
Console.WriteLine(""ı"".Equals(""I"", StringComparison.OrdinalIgnoreCase) + "" "" + ""i"".Equals(""İ"", StringComparison.OrdinalIgnoreCase) + "" "" + ""i"".Equals(""I"", StringComparison.OrdinalIgnoreCase));
Console.WriteLine(char.ToUpper('ı') + 0 + "" "" + (int)char.ToLower('İ') + "" "" + (int)char.ToUpperInvariant('i'));", Helpers);
    }

    [TestMethod]
    public void TestLettersWhoseCaseHasAnotherLengthInBytes() {
      // U+017F (2 bytes) upper-cases to S (1), U+212A the Kelvin sign (3) lower-cases to k (1), U+023A (2) to U+2C65 (3), U+1E9E (3) to U+00DF (2).
      SameAsNet.Prints(@"
string s = T.Of(0x17F) + T.Of(0x212A) + T.Of(0x23A) + T.Of(0x2C65) + T.Of(0x1E9E) + T.Of(0xDF) + ""x"";
Console.WriteLine(T.Codes(s.ToUpper()));
Console.WriteLine(T.Codes(s.ToLower()));
Console.WriteLine(T.Of(0x17F).Equals(""S"", StringComparison.OrdinalIgnoreCase) + "" "" + T.Of(0x212A).Equals(""k"", StringComparison.OrdinalIgnoreCase) + "" "" + T.Of(0x23A).Equals(T.Of(0x2C65), StringComparison.OrdinalIgnoreCase) + "" "" + T.Of(0x1E9E).Equals(T.Of(0xDF), StringComparison.OrdinalIgnoreCase));
Console.WriteLine((""a"" + T.Of(0x23A)).IndexOf(""b"" + T.Of(0x23A), StringComparison.OrdinalIgnoreCase) + "" "" + (""b"" + T.Of(0x23A) + ""x"").Contains(T.Of(0x2C65) + ""X"", StringComparison.OrdinalIgnoreCase));
var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [T.Of(0x17F)] = 1 };
Console.WriteLine(d.ContainsKey(""S"") + "" "" + d.ContainsKey(""s""));", Helpers);
    }

    [TestMethod]
    public void TestAnEmojiAndMixedText() {
      SameAsNet.Prints(@"
string s = ""aé😀Ö→ж 😀x"";
Console.WriteLine(T.Codes(s.ToUpper()));
Console.WriteLine(T.Codes(s.ToLower()));
Console.WriteLine(T.Codes(""ÄÖ😀"".ToLower()) + T.Codes(""😀"".ToUpper()));
Console.WriteLine(s.ToUpper().ToLower().Equals(s.ToLower()) + "" "" + s.Equals(s.ToUpper(), StringComparison.OrdinalIgnoreCase) + "" "" + (s.ToUpper() == s));", Helpers);
    }

    [TestMethod]
    public void TestIndexesAndSearchesThatIgnoreCase() {
      SameAsNet.Prints(@"
string s = ""Hej Åsa och åke, ÅSA!"";
Console.WriteLine(s.IndexOf(""åsa"", StringComparison.OrdinalIgnoreCase) + "" "" + (s.IndexOf(""ÅSA"", 5, StringComparison.OrdinalIgnoreCase) > 5) + "" "" + (s.LastIndexOf(""åsa"", StringComparison.OrdinalIgnoreCase) > 5) + "" "" + (s.LastIndexOf(""åsa"", StringComparison.OrdinalIgnoreCase) == s.IndexOf(""ÅSA"", 5, StringComparison.OrdinalIgnoreCase)));
Console.WriteLine(s.Replace(""ÅSA"", ""Anna"", StringComparison.OrdinalIgnoreCase) + "" "" + s.Contains(""ÅKE"", StringComparison.OrdinalIgnoreCase) + "" "" + s.StartsWith(""HEJ å"", StringComparison.OrdinalIgnoreCase) + "" "" + s.EndsWith(""åsa!"", StringComparison.OrdinalIgnoreCase));
Console.WriteLine(string.Compare(""Åsa"", ""åsa"", StringComparison.OrdinalIgnoreCase) + "" "" + string.Compare(""åsa"", ""Åsa"", true) + "" "" + ""Åsa"".Equals(""åSA"", StringComparison.InvariantCultureIgnoreCase) + "" "" + ""Åsa"".Equals(""åSA"", StringComparison.CurrentCultureIgnoreCase) + "" "" + ""Åsa"".Equals(""åsa""));
var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ""Älg"", ""ÖRN"" };
Console.WriteLine(set.Contains(""älg"") + "" "" + set.Contains(""örn"") + "" "" + set.Contains(""Ål"") + "" "" + set.Add(""ÄLG""));
var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
d[""Märta""] = 1; d[""MÄRTA""] = 2; d[""märta""] += 5;
Console.WriteLine(d.Count + "" "" + d[""mÄrta""]);
Console.WriteLine(StringComparer.OrdinalIgnoreCase.Equals(""Ö"", ""ö"") + "" "" + StringComparer.OrdinalIgnoreCase.Compare(""Ö"", ""ö"") + "" "" + (StringComparer.OrdinalIgnoreCase.GetHashCode(""Åke"") == StringComparer.OrdinalIgnoreCase.GetHashCode(""åKE"")));", Helpers);
    }

    [TestMethod]
    public void TestAnAsciiTextIsAsItWas() {
      SameAsNet.Prints(@"
string s = ""Hello, World! [abc] _x_ `~ 123 {ZZ} \\ ^"";
Console.WriteLine(s.ToUpper() + s.ToLower() + s.ToUpperInvariant() + s.ToLowerInvariant());
Console.WriteLine(s.Equals(s.ToUpper(), StringComparison.OrdinalIgnoreCase) + "" "" + string.Compare(s, s.ToLower(), true) + "" "" + s.IndexOf(""WORLD"", StringComparison.OrdinalIgnoreCase));");
    }

    // A text that is not UTF-8 goes through unchanged and stops nothing: a char made from a number below 256 is one byte
    // (E9 is the start of a three byte letter), as are a lone continuation byte and a lead byte at the end.
    [TestMethod]
    public void TestBrokenUtf8GoesThroughUnchanged() {
      var output = LuaRun.Run(@"
using System;
using System.Text;

class Program {
  static string Codes(string s) { var sb = new StringBuilder(); foreach (char c in s) sb.Append((int)c).Append(' '); return sb.ToString(); }
  public static void Main() {
    int e9 = 0xE9, c3 = 0xC3, a9 = 0xA9, b80 = 0x80, c0 = 0xC0, af = 0xAF, ed = 0xED, a0 = 0xA0, f4 = 0xF4, b90 = 0x90, e2 = 0xE2, b82 = 0x82;
    string lone = ""a"" + (char)e9 + ""b"";
    string lead = ""é"" + (char)c3;
    string cont = ""x"" + (char)a9 + ""é"" + (char)b80 + (char)b80;
    string overlong = """" + (char)c0 + (char)af + ""z"";
    string surrogate = """" + (char)ed + (char)a0 + (char)b80 + ""q"";
    string beyond = """" + (char)f4 + (char)b90 + (char)b80 + (char)b80 + ""w"";
    string truncated = """" + (char)e2 + (char)b82 + ""é"";
    foreach (var s in new[] { lone, lead, cont, overlong, surrogate, beyond, truncated }) {
      Console.WriteLine(Codes(s.ToUpper()));
      Console.WriteLine(Codes(s.ToLower()));
      Console.WriteLine(s.Equals(s.ToUpper(), StringComparison.OrdinalIgnoreCase) + "" "" + s.IndexOf(""é"", StringComparison.OrdinalIgnoreCase));
    }
  }
}
");
      Assert.AreEqual(
        "65 233 66 \n97 233 98 \n" + "True -1\n"
        + "195 137 195 \n195 169 195 \n" + "True 0\n"
        + "88 169 195 137 128 128 \n120 169 195 169 128 128 \n" + "True 2\n"
        + "192 175 90 \n192 175 122 \n" + "True -1\n"
        + "237 160 128 81 \n237 160 128 113 \n" + "True -1\n"
        + "244 144 128 128 87 \n244 144 128 128 119 \n" + "True -1\n"
        + "226 130 195 137 \n226 130 195 169 \n" + "True 2\n",
        output.Replace("\r\n", "\n"));
    }
  }
}
