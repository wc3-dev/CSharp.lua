using System;
using System.Collections.Generic;
using System.Linq;
struct P { public int X; public void Move() { X += 10; } public P(int x) { X = x; } }
class Holder { public List<P> L = new List<P>(); public P Get(int i) => L[i]; public P[] Arr = new P[1]; }
class Prog2 {
  static void MoveIt(P p) { }
  static List<P> Make() => new List<P>{ new P(1), new P(2) };
  public string A() { var l = Make(); var c = l.ToArray(); c[0].X = 9; return l[0].X + " " + c[0].X; }
  public string B() { var l = Make(); var c = l.ToList(); c[0].Move(); return l[0].X + " " + c[0].X; }
  public string C() { var l = Make(); var c = new List<P>(l); c[0].Move(); return l[0].X + " " + c[0].X; }
  public string D() { var l = Make(); var c = new P[2]; l.CopyTo(c); c[0].X = 9; return l[0].X + " " + c[0].X; }
  public string E() { var l = Make(); foreach (var p in l) p.Move(); return l[0].X + " " + l[1].X; }
  public string F() { var l = Make(); l[0].Move(); return l[0].X + ""; }
  public string G() { var l = Make(); l.First().Move(); return l[0].X + ""; }
  public string H() { var l = Make(); l.ForEach(Mv); return l[0].X + " " + l[1].X; }
  static void Mv(P p) { p.Move(); }
  public string I() { var l = Make(); var c = l.Select(p => p).ToList(); c[0].Move(); return l[0].X + " " + c[0].X; }
  public string J() { var l = Make(); var c = l.ToArray(); c[0].Move(); return l[0].X + " " + c[0].X; }
  public string L2() { var l = Make(); var c = l.GetRange(0, 2); c[0].Move(); return l[0].X + " " + c[0].X; }
  public string M() { var h = new Holder(); h.L.Add(new P(1)); h.Get(0).Move(); return h.L[0].X + ""; }
  public string N() { var a = new[]{ new P(1), new P(2) }; var c = (P[])a.Clone(); c[0].X = 9; return a[0].X + " " + c[0].X; }
  public string O() { var a = new[]{ new P(1), new P(2) }; var c = a[..]; c[0].X = 9; return a[0].X + " " + c[0].X; }
  public string Q() { var l = Make(); List<P> c = [..l]; c[0].Move(); return l[0].X + " " + c[0].X; }
  public string R() { var l = Make(); var c = l.Concat(l).ToArray(); c[0].X = 9; return l[0].X + " " + c[0].X; }
  public string S() { var l = Make(); var c = new Stack<P>(l); c.Peek().Move(); return l[1].X + " " + c.Peek().X; }
  public string T() { var d = new Dictionary<int,P>{{1,new P(1)}}; d[1].Move(); return d[1].X + ""; }
  public string U() { var d = new Dictionary<int,P>{{1,new P(1)}}; foreach (var kv in d) kv.Value.Move(); return d[1].X + ""; }
  public string V() { var d = new Dictionary<int,P>{{1,new P(1)}}; foreach (var v in d.Values) v.Move(); return d[1].X + ""; }
  public string W() { var l = Make(); var c = l.OrderBy(p => -p.X).ToList(); c[0].Move(); return l[1].X + " " + c[0].X; }
  public string X() { var h = new Holder(); h.Arr[0] = new P(1); h.Arr[0].Move(); var c = h.Arr.ToArray(); c[0].Move(); return h.Arr[0].X + " " + c[0].X; }
  public string Y() { var l = Make(); foreach (var p in l) { var q = p; q.Move(); } return l[0].X + ""; }
  public string Z() { var l = Make(); for (int i = 0; i < l.Count; i++) l[i].Move(); return l[0].X + ""; }
  public string All() { return A()+"|"+B()+"|"+C()+"|"+D()+"|"+E()+"|"+F()+"|"+G()+"|"+H()+"|"+I()+"|"+J()+"|"+L2()+"|"+M()+"|"+N()+"|"+O()+"|"+Q()+"|"+R()+"|"+S()+"|"+T()+"|"+U()+"|"+V()+"|"+W()+"|"+X()+"|"+Y()+"|"+Z(); }
}
class Program {
  public static void Main() { Console.WriteLine(new Prog2().All().Replace("|", "\n")); }
}
