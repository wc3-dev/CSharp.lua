using System;
using System.Collections.Generic;
using System.Linq;

struct Inner { public int X; public Inner(int x) { X = x; } }
struct Outer { public Inner In; public Outer(int x) { In = new Inner(x); } public void Poke() { In.X = 5; } }
struct L1 { public Outer O; public L1(int x) { O = new Outer(x); } }
struct G { public int X; public G(int x) { X = x; } static void Bump(ref int v) { v += 100; } public void Grow() { Bump(ref X); } }
struct T1 { public (int, int) V; public T1(int a) { V = (a, a); } }
struct Plain { public int A; public Plain(int a) { A = a; } public int Twice() { return A * 2; } }
struct Holder { public Plain P; public Holder(int a) { P = new Plain(a); } }
class Prog2 {
  public string Q1() { var a = new List<L1> { new L1(1) }; var c = a.ToArray(); c[0].O.In.X = 9; return a[0].O.In.X + " " + c[0].O.In.X; }
  public string Q2() { var a = new List<Outer> { new Outer(1) }; var c = a.ToArray(); c[0].Poke(); a[0].Poke(); return a[0].In.X + " " + c[0].In.X; }
  public string Q2b() { var a = new List<Outer> { new Outer(1) }; a[0].Poke(); return a[0].In.X + ""; }
  public string Q3() { var a = new List<G> { new G(1) }; var c = a.ToArray(); c[0].Grow(); a[0].Grow(); return a[0].X + " " + c[0].X; }
  public string Q3b() { var a = new List<G> { new G(1) }; a[0].Grow(); return a[0].X + ""; }
  public string Q5() { var a = new List<T1> { new T1(1) }; var c = a.ToArray(); c[0].V.Item1 = 9; return a[0].V.Item1 + " " + c[0].V.Item1; }
  public string Q6() { var a = new List<Holder> { new Holder(1) }; var c = a.ToArray(); return a[0].P.Twice() + " " + c[0].P.Twice(); }
  public string All() { return string.Join("\n", new[] { Q1(), Q2(), Q2b(), Q3(), Q3b(), Q5(), Q6() }); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All()); } }
