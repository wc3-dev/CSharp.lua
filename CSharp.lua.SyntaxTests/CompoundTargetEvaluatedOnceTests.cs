using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// The index or the object of ++, -- and a compound assignment was written twice: map[Key()]++ became
  /// map:set(Key(), map:get(Key()) + 1), and Get().N += 2 became Get().N = Get().N + 2, so a call, a getter or an i++ in
  /// them ran twice, and drew one key and wrote another. C# evaluates the object and each index once, left to right, before
  /// the right side. Each prints in Lua what it prints on .NET, calls and their order included.
  /// </summary>
  [TestClass]
  public class CompoundTargetEvaluatedOnceTests {
    private const string Members = @"
class Box {
  public int N;
  public int P { get; set; }
  public int? M;
  public string S = ""a"";
  public string T { get; set; } = ""a"";
  public string Name;
  public Action Ev;
  public event Action Fired;
  public void Fire() { if (Fired != null) Fired(); }
  public int[] Items = new int[4];
  public Dictionary<int, int> Counts = H.Seed();
}

struct Pt { public int X; }

class Grid {
  private int[] cells = new int[16];
  public int this[int x, int y] {
    get { Console.WriteLine(""get "" + x + "","" + y); return cells[x * 4 + y]; }
    set { Console.WriteLine(""set "" + x + "","" + y + ""="" + value); cells[x * 4 + y] = value; }
  }
}

class H {
  public static Box Shared = new Box();
  public static Dictionary<int, int> Stat = H.Seed();
  static Dictionary<int, int> viaGetter = H.Seed();
  public static Dictionary<int, int> ViaGetter { get { Console.WriteLine(""ViaGetter""); return viaGetter; } }
  public static Dictionary<int, int> Seed() { return new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 0, [3] = 0 }; }
  public static int Key() { Console.WriteLine(""Key""); return 1; }
  public static int At(string name) { Console.WriteLine(""At "" + name); return 1; }
  public static int Take(out int v) { v = 100; return 1; }
  public static int Right() { Console.WriteLine(""Right""); return 10; }
  public static Box Get() { Console.WriteLine(""Get""); return Shared; }
  public static void Show(Dictionary<int, int> d) { Console.WriteLine(""d=["" + string.Join("","", d.OrderBy(p => p.Key).Select(p => p.Key + "":"" + p.Value)) + ""]""); }
  public static void Show(Box b) { Console.WriteLine(""N="" + b.N + "" P="" + b.P + "" S="" + b.S + "" T="" + b.T); }
}
";

    [TestMethod]
    public void TestDictionaryIndexOnce() {
      SameAsNet.Prints(@"
var d = new Dictionary<int, int> { [1] = 5 };
d[H.Key()]++;
d[H.Key()]--;
++d[H.Key()];
--d[H.Key()];
d[H.Key()] += 2;
d[H.Key()] -= 1;
d[H.Key()] *= 3;
d[H.Key()] /= 2;
d[H.Key()] %= 4;
d[H.Key()] <<= 2;
d[H.Key()] >>= 1;
d[H.Key()] |= 8;
d[H.Key()] &= 12;
d[H.Key()] ^= 5;
H.Show(d);", Members);
    }

    [TestMethod]
    public void TestListAndArrayIndexOnce() {
      SameAsNet.Prints(@"
var list = new List<int> { 0, 4, 0 };
var array = new int[] { 0, 4, 0 };
list[H.At(""list"")]++;
list[H.At(""list"")] += 2;
array[H.At(""array"")]++;
array[H.At(""array"")] += 2;
--array[H.At(""array"")];
Console.WriteLine(string.Join("","", list) + "" "" + string.Join("","", array));", Members);
    }

    [TestMethod]
    public void TestIndexIncrementValueUsed() {
      SameAsNet.Prints(@"
var d = new Dictionary<int, int> { [1] = 5 };
var was = d[H.Key()]++;
var now = ++d[H.Key()];
var sum = (d[H.Key()] += 5);
var down = d[H.Key()]--;
Console.WriteLine(was + "" "" + now + "" "" + sum + "" "" + down);
H.Show(d);", Members);
    }

    [TestMethod]
    public void TestObjectOnce() {
      SameAsNet.Prints(@"
H.Get().N += 2;
H.Get().P += 2;
H.Get().N++;
H.Get().P++;
--H.Get().N;
--H.Get().P;
H.Get().N *= 3;
H.Get().P *= 3;
var was = H.Get().N++;
var also = H.Get().P++;
var sum = (H.Get().N += 1);
var psum = (H.Get().P += 1);
Console.WriteLine(was + "" "" + also + "" "" + sum + "" "" + psum);
H.Show(H.Shared);", Members);
    }

    [TestMethod]
    public void TestObjectOfAnElement() {
      SameAsNet.Prints(@"
var d = new Dictionary<int, Box> { [1] = new Box() };
var boxes = new Box[] { new Box(), new Box() };
d[H.Key()].N += 2;
d[H.Key()].P++;
boxes[H.At(""boxes"")].N += 4;
boxes[H.At(""boxes"")].P--;
boxes[H.At(""boxes"")].Items[H.At(""items"")] += 3;
boxes[H.At(""boxes"")].Counts[H.At(""counts"")] = 1;
boxes[H.At(""boxes"")].Counts[H.At(""counts"")]++;
H.Show(d[1]);
H.Show(boxes[1]);
Console.WriteLine(boxes[1].Items[1] + "" "" + boxes[1].Counts[1]);", Members);
    }

    [TestMethod]
    public void TestStructElementField() {
      SameAsNet.Prints(@"
var points = new Pt[3];
points[H.At(""points"")].X += 2;
points[H.At(""points"")].X++;
Console.WriteLine(points[1].X);", Members);
    }

    [TestMethod]
    public void TestNullCoalescingAssignment() {
      SameAsNet.Prints(@"
var names = new Dictionary<int, string> { [1] = null };
names[H.Key()] ??= ""first"";
names[H.Key()] ??= ""second"";
H.Get().Name ??= ""named"";
H.Get().Name ??= ""again"";
var list = new List<string> { null, ""x"" };
list[H.At(""list"")] ??= ""y"";
Console.WriteLine(names[1] + "" "" + H.Shared.Name + "" "" + list[1]);", Members);
    }

    [TestMethod]
    public void TestNestedIndexes() {
      SameAsNet.Prints(@"
var jagged = new int[][] { new int[3], new int[3] };
var dicts = new Dictionary<int, Dictionary<int, int>> { [1] = new Dictionary<int, int> { [2] = 5 } };
var lists = new List<int[]> { new int[3], new int[3] };
jagged[H.At(""a"")][H.At(""b"")] += 1;
jagged[H.At(""a"")][H.At(""b"")]++;
dicts[H.At(""c"")][H.At(""d"") + 1] += 2;
dicts[H.At(""c"")][H.At(""d"") + 1]++;
lists[H.At(""e"")][H.At(""f"")] -= 4;
var was = lists[H.At(""e"")][H.At(""f"")]++;
Console.WriteLine(jagged[1][1] + "" "" + dicts[1][2] + "" "" + lists[1][1] + "" "" + was);", Members);
    }

    [TestMethod]
    public void TestMultiDimensionalArray() {
      SameAsNet.Prints(@"
var grid = new int[3, 3];
grid[H.At(""x""), H.At(""y"")] += 2;
grid[H.At(""x""), H.At(""y"")]++;
var was = grid[H.At(""x""), H.At(""y"")]--;
Console.WriteLine(grid[1, 1] + "" "" + was);", Members);
    }

    [TestMethod]
    public void TestIndexerWithSeveralArguments() {
      SameAsNet.Prints(@"
var g = new Grid();
g[H.At(""x""), H.At(""y"")] += 2;
g[H.At(""x""), H.At(""y"")]++;
var was = g[H.At(""x""), H.At(""y"")]++;
Console.WriteLine(was);", Members);
    }

    [TestMethod]
    public void TestTextAppended() {
      SameAsNet.Prints(@"
var texts = new Dictionary<int, string> { [1] = ""t"" };
var list = new List<string> { ""a"", ""b"" };
var array = new string[] { ""p"", ""q"" };
texts[H.Key()] += ""x"";
list[H.At(""list"")] += ""y"";
array[H.At(""array"")] += ""z"";
H.Get().S += ""s"";
H.Get().T += ""t"";
var value = (texts[H.Key()] += ""!"");
Console.WriteLine(texts[1] + "" "" + list[1] + "" "" + array[1] + "" "" + value);
H.Show(H.Shared);", Members);
    }

    [TestMethod]
    public void TestEventAdded() {
      SameAsNet.Prints(@"
int fired = 0;
H.Get().Fired += () => fired++;
H.Get().Fired += () => fired += 10;
H.Shared.Fire();
H.Get().Ev += () => fired += 100;
H.Get().Ev += () => fired += 1000;
H.Shared.Ev();
Console.WriteLine(fired);", Members);
    }

    [TestMethod]
    public void TestNullableElements() {
      SameAsNet.Prints(@"
var d = new Dictionary<int, int?> { [1] = 5, [2] = null };
var array = new int?[] { null, 7 };
d[H.Key()] += 2;
d[H.Key() + 1] += 2;
array[H.At(""array"")] += 3;
array[H.At(""array"") - 1] += 3;
H.Get().M += 1;
H.Shared.M = 4;
H.Get().M += 1;
H.Get().M++;
Console.WriteLine(d[1] + "" "" + (d[2] == null) + "" "" + array[1] + "" "" + (array[0] == null) + "" "" + H.Shared.M);", Members);
    }

    [TestMethod]
    public void TestOrderAgainstTheRightSide() {
      SameAsNet.Prints(@"
var d = H.Seed();
d[H.Key()] += H.Right();
H.Get().N += H.Right();
H.Get().P -= H.Right();
var array = new int[3];
array[H.At(""array"")] += H.Right() + H.Right();
bool yes = true;
d[H.Key()] += yes ? H.Right() : 0;
d[H.Key()] += d[H.Key()]++;
H.Show(d);
H.Show(H.Shared);", Members);
    }

    [TestMethod]
    public void TestLocalIndexChangedByTheRightSide() {
      SameAsNet.Prints(@"
var array = new int[4];
var list = new List<int> { 0, 0, 0, 0 };
int i = 0;
array[i] += i++;
array[i] += i++ + 10;
list[i] += i++ + 20;
Console.WriteLine(i + "" "" + string.Join("","", array) + "" "" + string.Join("","", list));
int j = 0;
array[j++] += 5;
array[j++]++;
list[j++] -= 3;
Console.WriteLine(j + "" "" + string.Join("","", array) + "" "" + string.Join("","", list));
H.Shared.N = 1;
H.Shared.Items[H.Shared.N] += H.Shared.N++ + 100;
Console.WriteLine(H.Shared.N + "" "" + string.Join("","", H.Shared.Items));", Members);
    }

    [TestMethod]
    public void TestLoopsAndLambdas() {
      SameAsNet.Prints(@"
var d = H.Seed();
while (d[H.Key()]++ < 2) { }
for (; d[H.Key()] < 6; d[H.Key()]++) { }
do { } while (++d[H.Key()] < 9);
Func<int> f = () => d[H.Key()]++;
Action g = () => d[H.Key()] += 2;
Func<int> h = () => H.Get().N += 2;
Func<int> k = () => H.Get().P++;
Console.WriteLine(f() + "" "" + h() + "" "" + k());
g();
H.Show(d);
H.Show(H.Shared);", Members);
    }

    [TestMethod]
    public void TestArrowBodies() {
      SameAsNet.Prints(@"
var o = new Counter();
Console.WriteLine(o.Bump() + "" "" + o.Add(3) + "" "" + o.Total);
Console.WriteLine(o.Mark);", @"
class Counter {
  Dictionary<int, int> d = H.Seed();
  public int Total { get { Console.WriteLine(""Total""); return d[1]; } }
  public int Bump() => d[H.Key()]++;
  public int Add(int n) => d[H.Key()] += n;
  public int Mark => H.Get().N += 5;
}
" + Members);
    }

    [TestMethod]
    public void TestOnlyWhenTheConditionHolds() {
      SameAsNet.Prints(@"
var d = H.Seed();
bool yes = true;
bool no = false;
if (no && d[H.Key()]++ > 0) { }
if (yes || d[H.Key()]++ > 0) { }
if (yes && d[H.Key()]++ == 0) { }
int a = yes ? d[H.Key()]++ : d[H.At(""no"")]--;
int b = no ? d[H.Key()]++ : H.Get().N++;
int c = no ? H.Get().N += 7 : d[H.Key()] += 7;
Console.WriteLine(a + "" "" + b + "" "" + c);
H.Show(d);
H.Show(H.Shared);", Members);
    }

    [TestMethod]
    public void TestAssignmentValueUsed() {
      SameAsNet.Prints(@"
var d = H.Seed();
var e = H.Seed();
var v = (d[H.Key()] = 5);
int w = d[H.Key()] = 6;
var x = H.Get().N = 7;
var y = H.Get().P = 8;
d[H.Key()] = e[H.At(""e"")] = 9;
H.Get().N = H.Get().P = 3;
Console.WriteLine(v + "" "" + w + "" "" + x + "" "" + y);
H.Show(d);
H.Show(e);
H.Show(H.Shared);", Members);
    }

    [TestMethod]
    public void TestStaticTargets() {
      SameAsNet.Prints(@"
H.Stat[H.Key()]++;
H.Stat[H.Key()] += 4;
H.ViaGetter[H.Key()]++;
H.ViaGetter[H.Key()] += 6;
H.Shared.Counts[H.Key()]++;
H.Shared.Counts[H.Key()] += 2;
Console.WriteLine(H.Stat[1] + "" "" + H.ViaGetter[1] + "" "" + H.Shared.Counts[1]);", Members);
    }

    [TestMethod]
    public void TestInstanceMembersAndGetters() {
      SameAsNet.Prints(@"
var w = new Worker();
w.Run();
Console.WriteLine(w.Show());", @"
class Worker {
  Dictionary<int, int> map = H.Seed();
  int[] array = new int[4];
  Box inner = new Box();
  public Dictionary<int, int> Map { get { Console.WriteLine(""Map""); return map; } }
  public Box Inner { get { Console.WriteLine(""Inner""); return inner; } }
  int Next() { Console.WriteLine(""Next""); return 1; }
  public void Run() {
    map[Next()]++;
    this.map[Next()] += 2;
    array[Next()] -= 1;
    this.array[Next()]++;
    Map[Next()]++;
    Map[Next()] += 5;
    Inner.N += 3;
    Inner.N++;
    this.Inner.P += 4;
    var was = Map[Next()]++;
    var is2 = (Inner.N += 1);
    Console.WriteLine(was + "" "" + is2);
  }
  public string Show() { return map[1] + "" "" + array[1] + "" "" + inner.N + "" "" + inner.P; }
}
" + Members);
    }

    [TestMethod]
    public void TestReceiverForms() {
      SameAsNet.Prints(@"
new Box().N += 2;
((Box)H.Get()).N += 3;
(H.Get()).N += 4;
(H.Get().Items)[H.Key()] += 5;
var d = H.Seed();
(d[H.Key()])++;
(d[H.Key()]) += 2;
object o = H.Get();
((Box)o).P += 6;
((Box)o).P++;
H.Show(H.Shared);
H.Show(d);", Members);
    }

    [TestMethod]
    public void TestIndexFromTheEnd() {
      SameAsNet.Prints(@"
var list = new List<int> { 1, 2, 3 };
var array = new int[] { 1, 2, 3 };
list[^H.At(""list"")]++;
array[^H.At(""array"")] += 5;
list[^1] += 2;
array[^1]--;
Console.WriteLine(string.Join("","", list) + "" "" + string.Join("","", array));", Members);
    }

    [TestMethod]
    public void TestOperatorsOfOtherTypes() {
      SameAsNet.Prints(@"
var bytes = new byte[] { 250, 1 };
var flags = new Dictionary<int, Flags> { [1] = Flags.A };
var bools = new bool[] { true, false };
var nb = new bool?[] { true, null };
var doubles = new double[] { 1.5, 2 };
var vecs = new List<V>() { new V { X = 1 }, new V { X = 2 } };
var longs = new long[] { 5, 6 };
int k = 3;
bytes[H.At(""bytes"")] += 10;
bytes[H.At(""bytes"") - 1]++;
flags[H.Key()] |= Flags.B;
flags[H.Key()] &= ~Flags.A;
bools[H.At(""bools"") - 1] &= false;
bools[H.At(""bools"")] |= true;
bools[H.At(""bools"")] ^= true;
nb[H.At(""nb"") - 1] &= false;
nb[H.At(""nb"")] |= true;
doubles[H.At(""doubles"")] /= 4;
doubles[H.At(""doubles"")] *= 3;
vecs[H.At(""vecs"")] += new V { X = 10 };
longs[H.At(""longs"")] <<= k;
longs[H.At(""longs"")] >>= 1;
longs[H.At(""longs"")] >>>= 1;
Console.WriteLine(string.Join("","", bytes) + "" "" + flags[1] + "" "" + string.Join("","", bools) + "" "" + nb[0] + "" "" + nb[1] + "" "" + string.Join("","", doubles) + "" "" + vecs[1].X + "" "" + string.Join("","", longs));", @"
[Flags] enum Flags { None = 0, A = 1, B = 2 }
class V { public int X; public static V operator +(V a, V b) { return new V { X = a.X + b.X }; } }
" + Members);
    }

    [TestMethod]
    public void TestDelegateElementsAndAccessorEvents() {
      SameAsNet.Prints(@"
int n = 0;
var actions = new Action[] { null, null };
Action add = () => n++;
actions[H.At(""actions"")] += add;
actions[H.At(""actions"")] += add;
actions[1]();
var s = new Source();
S2().Tick += add;
S2().Tick -= add;
S2().Tick += add;
void Probe() { }
Source S2() { Console.WriteLine(""S""); return s; }
s.Fire();
Console.WriteLine(n);", @"
class Source {
  Action handlers;
  public event Action Tick { add { Console.WriteLine(""add""); handlers += value; } remove { Console.WriteLine(""remove""); handlers -= value; } }
  public void Fire() { if (handlers != null) handlers(); }
}
" + Members);
    }

    [TestMethod]
    public void TestDefaultAndNamedIndexerArguments() {
      SameAsNet.Prints(@"
var g = new Table();
g[H.At(""x""), y: H.At(""y"")] += 3;
g[H.At(""x"")] += 4;
g[H.At(""x""), 1]++;
g[x: H.At(""x""), y: H.At(""y"")]++;
Console.WriteLine(g.Dump());", @"
class Table {
  int[] cells = new int[16];
  public int this[int x, int y = 2] {
    get { Console.WriteLine(""get "" + x + "","" + y); return cells[x * 4 + y]; }
    set { Console.WriteLine(""set "" + x + "","" + y + ""="" + value); cells[x * 4 + y] = value; }
  }
  public string Dump() { return cells[6] + "" "" + cells[5]; }
}
" + Members);
    }

    [TestMethod]
    public void TestPrivateIndexerAndStaticAccessors() {
      SameAsNet.Prints(@"
Hold.Run();", @"
static class Hold {
  static int[] cells = new int[4];
  static int Next() { Console.WriteLine(""Next""); return 1; }
  static int Count { get { Console.WriteLine(""Count""); return 0; } set { Console.WriteLine(""Count="" + value); } }
  static int this2(int i) { return i; }
  public static void Run() {
    cells[Next()] += 2;
    cells[Next()]++;
    Count += 4;
    Count++;
    var w = new Priv();
    w.Run();
  }
}
class Priv {
  int[] cells = new int[4];
  int this[int i] { get { Console.WriteLine(""pget "" + i); return cells[i]; } set { Console.WriteLine(""pset "" + i + ""="" + value); cells[i] = value; } }
  int Next() { Console.WriteLine(""Next""); return 1; }
  public void Run() {
    this[Next()] += 2;
    this[Next()]++;
    var was = this[Next()]--;
    Console.WriteLine(was);
  }
}
" + Members);
    }
    [TestMethod]
    public void TestPropertyThatMayComputeIsNotRepeated() {
      SameAsNet.Prints(@"
var counts = H.Seed();
ISource source = new Drawing();
counts[source.Next]++;
counts[source.Next] += 2;
var o = new Over();
counts[o.Value]++;
Base b = new Over();
counts[b.Value] += 5;
H.Show(counts);", @"
interface ISource { int Next { get; } }
class Drawing : ISource {
  int n;
  public int Next { get { n++; Console.WriteLine(""draw "" + n); return n; } }
}
class Base { public virtual int Value { get; } = 1; }
class Over : Base { public override int Value { get { Console.WriteLine(""over""); return 2; } } }
" + Members);
    }

    [TestMethod]
    public void TestLocalWrittenByTheRightSide() {
      SameAsNet.Prints(@"
int x = 1;
x += H.Take(out x);
Console.WriteLine(x);
int y = 10;
y += (y = 5) + H.Take(out int _);
Console.WriteLine(y);
int z = 3;
z -= z++ + H.Take(out z);
Console.WriteLine(z);
H.Shared.N = 4;
H.Shared.N += (H.Shared.N = 6) + H.Take(out int _);
Console.WriteLine(H.Shared.N);", Members);
    }
    [TestMethod]
    public void TestOrdinaryTargetsStayAsTheyAre() {
      SameAsNet.Prints(@"
var d = H.Seed();
var box = new Box();
int key = 1;
const int Two = 2;
d[key]++;
d[key + 1] += 3;
d[Two] -= 1;
box.Items[key] += 2;
box.Items[key * 2]++;
box.N += 3;
box.P++;
box.Counts[key]++;
Console.WriteLine(d[1] + "" "" + d[2] + "" "" + box.Items[1] + "" "" + box.Items[2] + "" "" + box.N + "" "" + box.P + "" "" + box.Counts[1]);", Members);
    }
  }
}
