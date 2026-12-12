using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A for bounded by x.Count was a numeric Lua for, which reads its bound once, even when the body changes the size of x;
  /// C# reads the bound on every pass. Such a loop is a while now; one whose body only reads x stays a numeric for.
  /// </summary>
  [TestClass]
  public class NumericForResizedBoundTests {
    private const string Types = @"
class Holder {
  public List<int> Items = new List<int> { 1, 2, 3 };
  public Queue<int> Queue = new Queue<int>(new[] { 1, 2, 3 });
  public Stack<int> Stack = new Stack<int>(new[] { 1, 2, 3 });
  public Dictionary<int, int> Map = new Dictionary<int, int> { [1] = 1, [2] = 2, [3] = 3 };
  public string Grow() {
    var log = """";
    for (int i = 0; i < Items.Count; i++) {
      if (Items[i] < 8) { Items.Add(Items[i] * 2); }
    }
    log += string.Join("","", Items) + "";"";
    for (int i = 0; i < this.Queue.Count; i++) {
      if (i < 4) { Queue.Enqueue(i + 10); }
    }
    log += string.Join("","", Queue) + "";"";
    for (int i = 0; i < Stack.Count; i++) {
      if (Stack.Count < 6) { Stack.Push(i); }
    }
    log += string.Join("","", Stack) + "";"";
    for (int i = 0; i < Map.Count; i++) {
      if (i < 3) { Map.Add(i + 100, i); }
    }
    return log + Map.Count;
  }
}
";

    [TestMethod]
    public void TestAnAddingBodyReadsTheBoundOnEveryPass() {
      SameAsNet.Prints(@"
var list = new List<int> { 1, 2, 3 };
for (int i = 0; i < list.Count; i++) {
  if (list[i] < 10) {
    list.Add(list[i] + 10);
  }
}
Console.WriteLine(string.Join("","", list));
var n = 0;
for (int i = 0; i <= list.Count - 1; i++) {
  if (n < 3) { if (i % 2 == 0) { n++; list.Insert(0, -i); } }
}
Console.WriteLine(n + "" "" + list.Count);
Console.WriteLine(new Holder().Grow());", Types);
    }

    [TestMethod]
    public void TestARemovingBodyDoesNotReadPastTheEnd() {
      SameAsNet.Prints(@"
var items = new List<int> { 1, 2, 3, 4, 5, 6, 7 };
for (int i = 0; i < items.Count; i++) {
  if (items[i] % 2 == 0) {
    items.RemoveAt(i);
  }
}
Console.WriteLine(string.Join("","", items));
var more = new List<int> { 5, 6, 7, 8, 9 };
for (int i = 0; i < more.Count; i++) {
  if (more[i] > 6) {
    more.RemoveAll(x => x == 9);
    more.Remove(8);
  }
}
Console.WriteLine(string.Join("","", more));
var q = new Queue<int>(new[] { 1, 2, 3, 4 });
var seen = 0;
for (int i = 0; i < q.Count; i++) {
  q.Dequeue();
  seen++;
}
Console.WriteLine(seen + "" "" + q.Count);");
    }

    [TestMethod]
    public void TestALoopThatReadsOnlyStaysNumeric() {
      var lua = Compile(@"
var list = new List<int> { 1, 2, 3 };
var other = new List<int>();
var sum = 0;
for (int i = 0; i < list.Count; i++) { sum += list[i]; if (list.Contains(i)) { sum++; } }
for (int i = 0; i < list.Count; i++) { other.Add(list[i]); }
for (int i = 0; i < list.Count; i++) { Action later = () => list.Add(1); sum += list.IndexOf(i); }
for (int i = 0; i < list.Count; i++) { if (list[i] == 2) { list.RemoveAt(i); break; } }
var array = new int[3];
for (int i = 0; i < array.Length; i++) { array[i] = i; }
for (int i = 0; i < ""abc"".Length; i++) { sum += i; }
Console.WriteLine(sum);");
      Assert.AreEqual(6, System.Text.RegularExpressions.Regex.Matches(lua, @"for i = 0, ").Count, "numeric loops");
      Assert.IsFalse(lua.Contains("while"), "a read-only loop became a while");
    }

    [TestMethod]
    public void TestALoopThatAddsIsAWhile() {
      var lua = Compile(@"
var list = new List<int> { 1, 2, 3 };
for (int i = 0; i < list.Count; i++) { if (i < 5) { list.Add(i); } }
Console.WriteLine(list.Count);");
      Assert.IsFalse(lua.Contains("for i = 0"), "numeric for kept");
      Assert.IsTrue(lua.Contains("while i < #list do"), "no while on the bound");
    }

    private static string Compile(string main) {
      return Compiler.CompileSingleCode("using System;\nusing System.Collections.Generic;\nclass Program {\n  public static void Main() {\n" + main + "\n  }\n}\n");
    }
  }
}
