using System;
using System.Collections.Generic;
using System.Linq;
class Prog2 {
  Dictionary<int,int> m = new Dictionary<int,int>{{1,5}};
  bool Chk(int s) => s > 100;
  string A(int s, int at) { switch (s) { case int x when Chk(x) || !m.TryGetValue(x, out var v) || v != at: return "yes"; default: return "no"; } }
  public string B(int s, int at) { var q = new[]{1,2}.Where(k => Chk(k) || !m.TryGetValue(k, out var v) || v != at).Count(); return q + ""; }
  public string C(int s, int at) { int n = 0; for (int i = 0; Chk(i) || !m.TryGetValue(i, out var v) || v != at; i++) { n++; if (n > 3) break; } return n + ""; }
  public string D(int s, int at) { int n = 0; do { n++; } while (n < 3 && (Chk(n) || !m.TryGetValue(s, out var v) || v != at)); return n + ""; }
  public string E(int s, int at) { string r = null; if (r == null || !m.TryGetValue(s, out var v) || v != at) { return "yes"; } return "no"; }
  public string F(int s, int at) { string r = Chk(s) || !m.TryGetValue(s, out var v) || v != at ? "yes" : "no"; return r; }
  public string G(int s, int at) { return $"{(Chk(s) || !m.TryGetValue(s, out var v) || v != at)}"; }
  public string H(int s, int at) { if (Chk(s) || (!m.TryGetValue(s, out var v) || v != at)) return "yes"; return "no"; }
  public string I(int s, int at) { if (!(!Chk(s) && m.TryGetValue(s, out var v) && v == at)) return "yes"; return "no"; }
  public string J(int s, int at) { if (Chk(s) | !m.TryGetValue(s, out var v) | v != at) return "yes"; return "no"; }
  public string K(int s, int at) { bool b = false; b |= Chk(s) || !m.TryGetValue(s, out var v) || v != at; return b + ""; }
  public string L(int s, int at) { bool b = Chk(s); b = b || !m.TryGetValue(s, out var v) || v != at; return b + ""; }
  public string M(int s, int at) { var l = new List<string>{"a"}; foreach (var z in l) { if (z == "b" || !m.TryGetValue(s, out var v) || v != at) continue; return "hit" + v; } return "end"; }
  public string N(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || (v != at)) return "yes"; return "no" + v; }
  public string O(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || v != at && Chk(v)) return "yes"; return "no" + v; }
  public string P(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || Math.Abs(v - at) is > 1 or < 0) return "yes"; return "no" + v; }
  public string Q(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || (v, at) is (5, 5)) return "yes"; return "no" + v; }
  public string R(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || new List<int>{v}.Count == 0) return "yes"; return "no" + v; }
  public string T(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || v++ != at) return "yes"; return "no" + v; }
  public string U(int s, int at) { Action a = () => { if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) Console.Write("yes"); else Console.Write("no" + v); }; a(); return ""; }
  public string V(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out int v) || v != at) { return "yes"; } return "no"; }
  public string W(int s, int at) { if (Chk(s) || !Try(s, out var v) || v != at) { return "yes"; } return "no" + v; }
  bool Try(int s, out int v) { v = 5; return s == 1; }
  public string X(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) { return "yes"; } return "no"; }
  public string Y(int s, int at) { if (Chk(s) || !int.TryParse("5", out var v) || v != at) { return "yes"; } return "no" + v; }
  public string Z(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || (Chk(at) || v != at)) { return "yes"; } return "no" + v; }
  public string All(int s, int at) { return A(s,at)+" "+B(s,at)+" "+C(s,at)+" "+D(s,at)+" "+E(s,at)+" "+F(s,at)+" "+G(s,at)+" "+H(s,at)+" "+I(s,at)+" "+J(s,at)+" "+K(s,at)+" "+L(s,at)+" "+M(s,at)+" "+N(s,at)+" "+O(s,at)+" "+P(s,at)+" "+Q(s,at)+" "+R(s,at)+" "+T(s,at)+" "+U(s,at)+" "+V(s,at)+" "+W(s,at)+" "+X(s,at)+" "+Y(s,at)+" "+Z(s,at); }
}
class Program {
  public static void Main() {
    var p = new Prog2();
    foreach (var (s,a) in new[]{ (1,5), (1,4), (2,5), (200,5) }) {
      Console.WriteLine(p.All(s,a));
    }
  }
}


