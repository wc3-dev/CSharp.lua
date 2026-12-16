using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A record's ToString shows what C# does: the public instance fields and the public readable properties, in the order
  /// declared, a base record's first; a static, a private, protected or internal member, a constant, an indexer, a
  /// property without a getter and an override (the base shows it) are left out. A char property shows its letter and
  /// an enum property its name, also as a nullable and in a record struct.
  /// </summary>
  [TestClass]
  public class RecordTextTests {
    private const string Records = """
enum K { A, B, C }
record R(int X, string S) { public int F = 7; public static int St { get; set; } = 3; int Priv { get; set; } = 4; protected int Prot { get; set; } = 5; public int Pub { get; set; } = 6; }
record Base(int A) { public string BN = "bn"; public int BP { get; set; } = 9; }
record Derived(int A, int B) : Base(A) { public int DP { get; set; } = 1; public int DF = 2; }
record Derived2(int A, int B, int C) : Derived(A, B) { public int CP => 5; }
record Empty();
record OnlyFields { public int F = 1; public int G = 2; }
record struct RS(int X) { public int F; }
record V(int X) { public virtual int Vp { get; set; } = 1; public int F1 = 5; public int P1 { get; set; } = 6; }
record W(int X, int Y) : V(X) { public override int Vp { get; set; } = 2; public int Q { get; set; } = 3; }
record M { public int this[int i] => i; public int SetOnly { set { } } public int Calc => 42; internal int I = 1; private int Pr = 2; public static int S = 3; public const int Kc = 4; public readonly int RO = 5; public int Auto { get; init; } = 8; }
record Gen<T>(T Value) { public T Other { get; set; } }
abstract record Shape(string Name) { public abstract double Area { get; } }
record Circle(double R) : Shape("c") { public override double Area => 3; public int Extra; }
record Kinds(K Kind, char C, K? N, bool Flag, double D) { public K KF; public char CF = 'w'; public char? NC; }
record struct KindsS(K Kind, char C) { public K KF; }
record DK(int Z) : Kinds(K.B, 'q', null, true, 1.5) { public K Own = K.C; }
""";

    [TestMethod]
    public void TestFieldsAndPropertiesOfRecordText() {
      SameAsNet.Prints("""
Console.WriteLine(new R(1, "a"));
Console.WriteLine(new Base(1));
Console.WriteLine(new Derived(1, 2));
Console.WriteLine(new Derived2(1, 2, 3));
Console.WriteLine(new Empty());
Console.WriteLine(new OnlyFields());
Console.WriteLine(new RS(3) { F = 4 });
Console.WriteLine($"{new R(1, null)}");
Console.WriteLine("x" + new Base(2));
Console.WriteLine(new V(1));
Console.WriteLine(new W(1, 2));
Console.WriteLine(new M());
Console.WriteLine(new Gen<int>(1));
Shape sh = new Circle(2);
Console.WriteLine(sh);
Console.WriteLine(new V(1) with { F1 = 9 });
""", Records);
    }

    [TestMethod]
    public void TestCharAndEnumPropertiesOfRecordText() {
      SameAsNet.Prints("""
Console.WriteLine(new Kinds(K.B, 'c', K.C, true, 1.5));
Console.WriteLine(new Kinds(K.A, 'z', null, false, 0) { KF = K.C, NC = 'y' });
Console.WriteLine($"{new Kinds(K.B, 'c', null, true, 1)}");
Console.WriteLine(new KindsS(K.C, 'k') { KF = K.B });
Console.WriteLine(new DK(5));
var sb = new StringBuilder();
sb.Append(new Kinds(K.C, 'p', null, false, 2));
Console.WriteLine(sb.ToString());
""", Records);
    }

    // A positional parameter named like a member the record inherits makes no property and keeps no value: the text shows the
    // base's member (a getter, an initialized property), not the parameter.
    [TestMethod]
    public void TestParameterNamedLikeAnInheritedMember() {
      SameAsNet.Prints("""
Console.WriteLine(new Q2(1, 2));
Console.WriteLine(new Q2(1, 2).B);
Console.WriteLine(new Q3(1));
Console.WriteLine(new R2(1, 2, 3));
Console.WriteLine(new R4(1, 2));
Console.WriteLine(new R6(1, 2));
Console.WriteLine(new R6(1, 2).B);
var (a, b) = new R4(7, 8);
Console.WriteLine(a + " " + b);
Console.WriteLine(new R4(1, 2) == new R4(1, 3));
""", """
record Q1(int A) { public virtual int B => 3; }
record Q2(int A, int B) : Q1(A);
record Q3(int A) : Q1(A) { public override int B => 9; }
record R1(int A, int B);
record R2(int A, int B, int C) : R1(A, B);
record R3(int A) { public int B { get; } = 5; }
record R4(int A, int B) : R3(A);
record R5(int A) { public virtual int B { get; init; } = 6; }
record R6(int A, int B) : R5(A);
""");
    }
  }
}
