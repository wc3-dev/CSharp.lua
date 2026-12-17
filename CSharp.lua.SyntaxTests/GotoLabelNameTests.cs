using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A label named as a word Lua keeps for itself (end:, goto end;) made Lua that does not load. Such a label, one named
  /// as a label the compiler writes (out, caseLabel0, defaultLabel) and one named as a local all run as on .NET.
  /// </summary>
  [TestClass]
  public class GotoLabelNameTests {
    // The words of Lua a C# label can be named: those that are no C# keyword as they are, the others with an @.
    private static readonly string[] PlainWords = { "and", "elseif", "end", "function", "local", "nil", "not", "or", "repeat", "then", "until" };
    private static readonly string[] KeywordWords = { "break", "do", "else", "false", "for", "goto", "if", "in", "return", "true", "while" };

    private static string Loop(string method, string label) {
      // a jump back, a jump forward out of a loop, and a jump to a label that is first met after the goto
      return $@"public static void {method}() {{
  int i = 0;
  {label}: i++;
  if (i < 3) goto {label};
  for (int j = 0; j < 5; j++) {{ if (j == 2) goto {label}2; Console.Write(j); }}
  {label}2: Console.WriteLine("" {method} "" + i);
}}";
    }

    [TestMethod]
    public void TestEveryWordOfLuaAsLabel() {
      var words = PlainWords.Concat(KeywordWords.Select(i => "@" + i)).ToArray();
      var members = "class L {\n" + string.Join("\n", words.Select(i => Loop("M_" + i.TrimStart('@'), i))) + "\n}";
      var main = string.Join("\n", words.Select(i => "L.M_" + i.TrimStart('@') + "();"));
      SameAsNet.Prints(main, members);
    }

    [TestMethod]
    public void TestWordAsLabelWithAnotherLabelNamedAsItsRename() {
      SameAsNet.Prints("""
int i = 0;
end: i++;
label_end: i++;
if (i < 6) goto end;
if (i < 8) goto label_end;
Console.WriteLine(i);
""");
    }

    [TestMethod]
    public void TestWordAsLabelWithALocalOfThatName() {
      SameAsNet.Prints("""
int end = 0;
int then = 1;
end: end++;
then: then *= 2;
if (end < 3) goto end;
if (then < 20) goto then;
Console.WriteLine(end + " " + then);
""");
    }

    [TestMethod]
    public void TestWordAsLabelInALoopAndASwitch() {
      SameAsNet.Prints("""
for (int k = 0; k < 3; k++) {
  switch (k) {
    case 0: Console.Write("a"); goto end;
    case 1: Console.Write("b"); goto case 2;
    case 2: Console.Write("c"); goto default;
    default: Console.Write("d"); goto end;
  }
  end: Console.Write("|");
}
Console.WriteLine();
""");
    }

    [TestMethod]
    public void TestLabelsNamedAsLabelsOfTheCompiler() {
      SameAsNet.Prints("""
Console.WriteLine(Labels.Run(0) + Labels.Run(1) + Labels.Run(2) + Labels.Run(3));
""", """
static class Labels {
  public static string Run(int n) {
    string s = "";
    int c = 0;
    switch (n) {
      case 0: s += "0"; goto case 1;
      case 1: s += "1"; goto default;
      case 3: s += "3"; goto caseLabel1;
      default: s += "d"; break;
    }
    caseLabel1: c++;
    if (c < 2 && n == 3) goto caseLabel1;
    defaultLabel: c++;
    if (c < 3) goto defaultLabel;
    @out: c++;
    if (c < 4) goto @out;
    caseLabel0: s += c;
    return s + ";";
  }
}
""");
    }
  }
}
