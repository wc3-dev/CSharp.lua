using System;
using System.Collections.Generic;
using System.Linq;
struct P { public int X; public void Move() { X += 10; } public void Twice() { Move(); Move(); } public P(int x) { X = x; } public int Peek() { return X; } }
struct Q { public int X; public int Y { get; set; } public Q(int x) { X = x; Y = 0; } public void SetY(int y) { Y = y; } }
struct R { public readonly int X; public R(int x) { X = x; } public R With(int x) { return new R(x); } }
struct S { public int X; public S(int x) { X = x; } public int Sum() { return X * 2; } }
class Holder { public P Pos = new P(1); public P Prop { get; set; } = new P(1); public P[] Arr = { new P(1), new P(2) }; public List<P> L = new List<P> { new P(1) }; }
class Prog2 {
  static void Mv(P p) { p.Move(); }
  static void Rd(P p) { Console.Write(p.Peek()); }
  public string A() { var h = new Holder(); h.Pos.Move(); return h.Pos.X + ""; }
  public string B() { var h = new Holder(); h.Prop.Move(); return h.Prop.X + ""; }
  public string C() { var h = new Holder(); h.Arr[0].Move(); return h.Arr[0].X + ""; }
  public string D() { var h = new Holder(); foreach (var p in h.Arr) p.Move(); return h.Arr[0].X + " " + h.Arr[1].X; }
  public string E() { var l = new List<P> { new P(1), new P(2) }; l.ForEach(p => p.Move()); return l[0].X + " " + l[1].X; }
  public string F() { var a = new[] { new P(1), new P(2) }; Array.ForEach(a, Mv); return a[0].X + " " + a[1].X; }
  public string G() { var l = new List<P> { new P(1), new P(2) }; l[0].Twice(); return l[0].X + ""; }
  public string H() { var l = new List<Q> { new Q(1) }; var c = l.ToArray(); c[0].Y = 5; return l[0].Y + " " + c[0].Y; }
  public string I() { var l = new List<Q> { new Q(1) }; l[0].SetY(3); return l[0].Y + ""; }
  public string J() { var l = new List<R> { new R(1) }; var c = l.ToArray(); return l[0].X + " " + c[0].X; }
  public string K() { var l = new List<S> { new S(1) }; var c = l.ToArray(); return l[0].Sum() + " " + c[0].Sum(); }
  public string M() { var p = new P(1); var q = p; q.Move(); return p.X + " " + q.X; }
  public string N() { var a = new[] { new P(1), new P(2) }; a[0].Move(); var b = a.Select(p => p).ToArray(); b[1].Move(); return a[0].X + " " + a[1].X + " " + b[1].X; }
  public string O() { var l = new List<P> { new P(1), new P(2) }; var n = 0; foreach (var p in l) { var c = p; c.Move(); n += c.X; } return n + " " + l[0].X; }
  public string P2() { var d = new Dictionary<string, P> { ["a"] = new P(1) }; var c = d.Values.ToArray(); c[0].Move(); return d["a"].X + " " + c[0].X; }
  public string T() { var l = new List<P> { new P(1) }; var s = new Stack<P>(l); var q = new Queue<P>(l); var h = new HashSet<int>(new[] { 1 }); return l[0].X + ""; }
  public string U() { var l = new List<P> { new P(1) }; var c = new List<P>(l); c[0] = new P(5); return l[0].X + " " + c[0].X; }
  public string All() { return A()+"|"+B()+"|"+C()+"|"+D()+"|"+E()+"|"+F()+"|"+G()+"|"+H()+"|"+I()+"|"+J()+"|"+K()+"|"+M()+"|"+N()+"|"+O()+"|"+P2()+"|"+T()+"|"+U(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All().Replace("|", "\n")); } }
