using System;
using System.Collections.Generic;
using System.Linq;
class Prog2 {
  static Dictionary<int,int> m = new Dictionary<int,int>{{1,5}};
  static bool Chk(int s) => s > 100;
  static bool Fld = Chk(1) || !m.TryGetValue(1, out var fv) || fv != 5;
  bool Prop(int s, int at) { return true; }
  public string A(int s, int at) { if (s == 7) return "seven"; else if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) return "yes"; else return "no" + v; }
  public string B(int s, int at) => s switch { int x when Chk(x) || !m.TryGetValue(x, out var v) || v != at => "yes", _ => "no" };
  public string C(int s, int at) { string L() { if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) return "yes"; return "no" + v; } return L(); }
  public string D(int s, int at) { Func<int,bool> f = k => Chk(k) || !m.TryGetValue(k, out var v) || v != at; return f(s) + ""; }
  public string E(int s, int at) { if (s == 1) { } else if (s == 2) { } else if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) { return "yes"; } else { return "no" + v; } return "z"; }
  public string F(int s, int at) { var r = new List<string>(); foreach (var z in new[]{1,2,5}) { if (Chk(z) || !m.TryGetValue(z, out var v) || v != at) { r.Add("y"); continue; } r.Add("n" + v); } return string.Join(",", r); }
  public string G(int s, int at) { if (s is 1 || (Chk(s) || !m.TryGetValue(s, out var v) || v != at)) return "yes"; return "no"; }
  public string H(int s, int at) { try { if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) throw new Exception("x"); return "no" + v; } catch (Exception e) { return "yes"; } }
  public string I(int s, int at) { object o = s; if (o is int q && (Chk(q) || !m.TryGetValue(q, out var v) || v != at)) return "yes"; return "no"; }
  public string J(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || v != at) return "yes"; var w = v + 1; return "no" + w; }
  public string K(int s, int at) { var t = (Chk(s) || !m.TryGetValue(s, out var v) || v != at) ? 1 : 2; return t + ""; }
  public string L(int s, int at) { bool b = !(Chk(s) || !m.TryGetValue(s, out var v) || v != at); return b + ""; }
  public string M(int s, int at) { if ((Chk(s) || at == 1) || !m.TryGetValue(s, out var v) || v != at) return "yes"; return "no" + v; }
  public string N(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || !m.TryGetValue(v, out var w) || w != at) return "yes"; return "no" + v + w; }
  public string O(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || (m.TryGetValue(v, out var w) ? w != at : v != at)) return "yes"; return "no" + v; }
  public string P(int s, int at) { if (Chk(s) || !(m.TryGetValue(s, out var v) && v == at)) return "yes"; return "no" + v; }
  public string Q(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || (v is > 3 and < 9) == false) return "yes"; return "no" + v; }
  public string R(int s, int at) { if (Chk(s) || !m.TryGetValue(s, out var v) || new[]{v}.Any(q => q != at)) return "yes"; return "no" + v; }
  public string All(int s, int at) { return A(s,at)+" "+B(s,at)+" "+C(s,at)+" "+D(s,at)+" "+E(s,at)+" "+F(s,at)+" "+G(s,at)+" "+H(s,at)+" "+I(s,at)+" "+J(s,at)+" "+K(s,at)+" "+L(s,at)+" "+M(s,at)+" "+N(s,at)+" "+O(s,at)+" "+P(s,at)+" "+Q(s,at)+" "+R(s,at)+" "+Fld; }
}
class Program {
  public static void Main() {
    var p = new Prog2();
    foreach (var (s,a) in new[]{ (1,5), (1,4), (2,5), (200,5), (7,7) }) {
      Console.WriteLine(p.All(s,a));
    }
  }
}
