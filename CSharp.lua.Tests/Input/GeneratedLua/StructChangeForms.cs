using System;
using System.Collections.Generic;
using System.Linq;
struct Inner { public int X; public Inner(int x) { X = x; } }
struct Outer { public Inner In; public int Z; public Outer(int x) { In = new Inner(x); Z = 0; } }
struct Whole { public int X; public void Reset() { this = new Whole(); } public Whole(int x) { X = x; } }
struct Refd { public int X; public Refd(int x) { X = x; } }
struct Pt { public int X, Y; public Pt(int x, int y) { X = x; Y = y; } public void Set() { (X, Y) = (5, 6); } }
struct Pr { public int A; public int B; public int Sum { get { return A + B; } set { A = value; } } public Pr(int a) { A = a; B = 0; } }
struct Mv { public int X; public Mv(int x) { X = x; } public void Move() { X += 10; } }
class Prog2 {
  static void Grow(ref int v) { v += 100; }
  public string P1() { var a = new List<Outer> { new Outer(1) }; var c = a.ToArray(); c[0].In.X = 9; return a[0].In.X + " " + c[0].In.X; }
  public string P2() { var a = new List<Whole> { new Whole(1) }; var c = a.ToArray(); c[0].Reset(); return a[0].X + " " + c[0].X; }
  public string P3a() { var a = new List<Refd> { new Refd(1) }; var c = a.ToArray(); Grow(ref c[0].X); return a[0].X + " " + c[0].X; }
  public string P3b() { var a = new List<Refd> { new Refd(1) }; var c = a.ToArray(); int.TryParse("7", out c[0].X); return a[0].X + " " + c[0].X; }
  public string P3c() { var a = new List<Refd> { new Refd(1) }; var c = a.ToArray(); ref var x = ref c[0].X; x = 9; return a[0].X + " " + c[0].X; }
  public string P4a() { var a = new List<Pt> { new Pt(1, 2) }; var c = a.ToArray(); (c[0].X, c[0].Y) = (7, 8); return a[0].X + " " + c[0].X + " " + c[0].Y; }
  public string P4b() { var a = new List<Pt> { new Pt(1, 2) }; var c = a.ToArray(); c[0].Set(); return a[0].X + " " + c[0].X + " " + c[0].Y; }
  public string P5a() { var a = new List<Mv> { new Mv(1) }; var c = a.ToArray(); c[0].Move(); return a[0].X + " " + c[0].X; }
  public string P5b() { var a = new List<Pr> { new Pr(1) }; var c = a.ToArray(); c[0].Sum = 9; return a[0].A + " " + c[0].A; }
  public string P6a() { var a = new List<(int, int)> { (1, 2) }; var c = a.ToArray(); c[0].Item1 = 9; return a[0].Item1 + " " + c[0].Item1; }
  public string P6b() { var a = new List<(int x, int y)> { (1, 2) }; var c = a.ToArray(); c[0].x = 9; return a[0].x + " " + c[0].x; }
  public string P6c() { var a = new List<(int x, int y)> { (1, 2) }; a[0] = (5, 5); var c = a.ToList(); c[0] = (7, 7); return a[0].x + " " + c[0].x; }
  public string All() { return string.Join("\n", new[] { P1(), P2(), P3a(), P3b(), P3c(), P4a(), P4b(), P5a(), P5b(), P6a(), P6b(), P6c() }); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All()); } }
