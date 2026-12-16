using System;
using System.Collections.Generic;
using System.Linq;
class Holder { public readonly List<int> Items = new List<int> { 1, 2, 3 }; public void Grow(int n) { Items.Add(n); } }
class Prog2 {
  readonly List<int> own = new List<int>();
  readonly List<int> other = new List<int>();
  List<int> kept = new List<int>();
  static List<int> shared = new List<int>();
  Action<int> callback;
  int total;
  void FillOther(int x) { other.Add(x); }
  void Replace(List<int> src) { var tmp = new List<int>(); for (int i = 0; i < src.Count; i++) { if (src[i] > 1) tmp.Add(src[i]); } kept = tmp; }
  List<int> Make(int x) { var l = new List<int>(); l.Add(x); return l; }
  void Spread(List<int> into, int x) { into.Add(x); }
  public string G1() { own.Clear(); own.Add(1); own.Add(2); other.Clear(); for (int i = 0; i < own.Count; i++) { FillOther(own[i]); } return other.Count + ""; }
  public string G2() { kept = new List<int>{1,2,3}; Replace(kept); return kept.Count + ""; }
  public string G3(List<int> param) { var n = 0; var helper = new List<int>(); Spread(helper, 1); for (int i = 0; i < param.Count; i++) { helper.Add(param[i]); n++; } return n + "" + helper.Count; }
  public string G4(List<int> param) { var n = 0; callback = x => other.Add(x); for (int i = 0; i < param.Count; i++) { callback(param[i]); n++; } return n + "" + other.Count; }
  public string G5() { shared.Clear(); shared.Add(1); callback = x => { if (shared.Count < 5) shared.Add(x); }; var n = 0; for (int i = 0; i < shared.Count; i++) { callback(i); n++; } return n + ""; }
  public string G6(List<int> param) { var n = 0; for (int i = 0; i < param.Count; i++) { n += Make(param[i]).Count; } return n + ""; }
  public string G7() { var q = new Queue<int>(new[]{1,2,3}); var n = 0; for (int i = 0; i < q.Count; i++) { q.Dequeue(); n++; } return n + ""; }
  public string G8(List<int> param) { var n = 0; for (int i = 0; i < param.Count; i++) { Spread(param, i); n++; if (n > 4) break; } return n + ""; }
  public string G9() { own.Clear(); own.Add(1); var n = 0; for (int i = 0; i < own.Count; i++) { Grow(); n++; } return n + ""; }
  void Grow() { if (own.Count < 4) own.Add(0); }
  public string G10() { own.Clear(); own.Add(1); var n = 0; Action grow = Grow; for (int i = 0; i < own.Count; i++) { grow(); n++; } return n + ""; }
  public string G11() { var h = new Holder(); var n = 0; for (int i = 0; i < h.Items.Count; i++) { n++; if (i < 3) h.Grow(i); } return n + ""; }
  public string All() { return G1()+" "+G2()+" "+G3(new List<int>{1,2})+" "+G4(new List<int>{1,2})+" "+G5()+" "+G6(new List<int>{1,2})+" "+G7()+" "+G8(new List<int>{1})+" "+G9()+" "+G10()+" "+G11(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All()); } }
