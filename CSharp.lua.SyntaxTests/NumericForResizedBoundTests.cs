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


    private const string ThroughOthers = @"
class Pool {
  public List<int> Items = new List<int> { 1, 2, 3 };
  public void Grow(int x) { if (Items.Count < 7) Items.Add(x); }
  public static void Push(List<int> list, int x) { if (list.Count < 7) list.Add(x); }
  public void Drop() { if (Items.Count > 0) Items.RemoveAt(0); }
  public string Run() {
    var n = 0;
    for (int i = 0; i < Items.Count; i++) { n++; Grow(i); }
    var m = 0;
    for (int i = 0; i < Items.Count; i++) { m++; if (m < 20) Drop(); }
    return n + "" "" + m + "" "" + Items.Count;
  }
}
";

    [TestMethod]
    public void TestABodyThatChangesTheListThroughSomethingElseReadsTheBoundOnEveryPass() {
      SameAsNet.Prints(@"
var list = new List<int> { 1, 2, 3 };
var alias = list;
var n = 0;
for (int i = 0; i < list.Count; i++) { n++; if (n < 6) alias.Add(i); }
Console.WriteLine(n + "" "" + list.Count);
var viaMethod = new List<int> { 1, 2 };
n = 0;
for (int i = 0; i < viaMethod.Count; i++) { n++; Pool.Push(viaMethod, i); }
Console.WriteLine(n + "" "" + viaMethod.Count);
var maybe = new List<int> { 1, 2 };
n = 0;
for (int i = 0; i < maybe.Count; i++) { n++; if (n < 6) maybe?.Add(i); }
Console.WriteLine(n + "" "" + maybe.Count);
var q = new Queue<int>(new[] { 1, 2, 3, 4 });
var other = q;
n = 0;
for (int i = 0; i < q.Count; i++) { n++; other.Dequeue(); }
Console.WriteLine(n + "" "" + q.Count);
var viaLambda = new List<int> { 1, 2 };
Action<int> add = x => { if (viaLambda.Count < 6) viaLambda.Add(x); };
n = 0;
for (int i = 0; i < viaLambda.Count; i++) { n++; add(i); }
Console.WriteLine(n + "" "" + viaLambda.Count);
var viaLocal = new List<int> { 1, 2 };
void Extend(int x) { if (viaLocal.Count < 6) viaLocal.Add(x); }
n = 0;
for (int i = 0; i < viaLocal.Count; i++) { n++; Extend(i); }
Console.WriteLine(n + "" "" + viaLocal.Count);
var map = new Dictionary<int, int> { [0] = 0 };
var same = map;
n = 0;
for (int i = 0; i < map.Count; i++) { n++; if (n < 5) same[n + 10] = n; }
Console.WriteLine(n + "" "" + map.Count);
Console.WriteLine(new Pool().Run());", ThroughOthers);
    }

    [TestMethod]
    public void TestALoopWhoseBodyCannotReachTheListStaysNumeric() {
      var lua = Compile(@"
var list = new List<int> { 1, 2, 3 };
var sum = 0;
for (int i = 0; i < list.Count; i++) { sum += Twice(list[i]); }
var kept = new List<int>();
for (int i = 0; i < list.Count; i++) { kept.Add(list[i]); Fill(kept); }
Console.WriteLine(sum + kept.Count);");
      Assert.AreEqual(2, System.Text.RegularExpressions.Regex.Matches(lua, @"for i = 0, ").Count, "numeric loops");
    }
    private static string Compile(string main) {
      return Compiler.CompileSingleCode("using System;\nusing System.Collections.Generic;\nclass Program {\n  static int Twice(int x) { return x * 2; }\n  static void Fill(List<int> into) { into.Add(1); }\n  public static void Main() {\n" + main + "\n  }\n}\n");
    }
  }
}


