using System;
using System.Collections.Generic;
using System.Linq;
class Prog2 {
  List<int> field = new List<int>();
  List<int> Other { get; set; }
  static List<int> sfield = new List<int>();
  void Grow(List<int> l) { l.Add(l.Count); }
  void GrowField() { field.Add(1); }
  public string A() { var list = new List<int>{1,2}; var l = list; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 5) l.Add(i); } return n + ""; }
  public string B() { var list = new List<int>{1,2}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 5) Grow(list); } return n + ""; }
  public string C() { List<int> list = new List<int>{1,2}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 5) list?.Add(i); } return n + ""; }
  public string D() { field.Clear(); field.Add(1); var n = 0; for (int i = 0; i < field.Count; i++) { n++; if (n < 5) GrowField(); } return n + ""; }
  public string E() { var list = new List<int>{1,2,3,4}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; Remove(list); } return n + ""; }
  void Remove(List<int> l) { if (l.Count > 0) l.RemoveAt(0); }
  public string F() { var list = new List<int>{1,2,3,4}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (list[i] == 2) list.RemoveAt(i--); } return n + ""; }
  public string G() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) list.Add(9); } return n + ""; }
  public string H() { var list = new List<int>{1,2,3}; var n = 0; Action a = () => list.Add(1); for (int i = 0; i < list.Count; i++) { n++; if (n < 6) a(); } return n + ""; }
  public string I() { var n = 0; sfield.Clear(); sfield.Add(1); for (int i = 0; i < sfield.Count; i++) { n++; if (n < 6) Helper(); } return n + ""; }
  void Helper() { sfield.Add(2); }
  public string J() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) list.Insert(0, 5); } return n + ""; }
  public string K() { var d = new Dictionary<int,int>{{1,1}}; var n = 0; for (int i = 0; i < d.Count; i++) { n++; if (n < 6) d[100 + n] = 1; } return n + ""; }
  public string L() { var arr = new int[3]; var n = 0; for (int i = 0; i < arr.Length; i++) { n++; if (n == 1) arr = new int[6]; } return n + ""; }
  public string M() { Other = new List<int>{1}; var n = 0; for (int i = 0; i < Other.Count; i++) { n++; if (n < 5) Other.Add(1); } return n + ""; }
  public string N() { Other = new List<int>{1}; var n = 0; for (int i = 0; i < Other.Count; i++) { n++; if (n == 1) Other = new List<int>{1,2,3,4}; } return n + ""; }
  public string O() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) AddTo(ref list); } return n + ""; }
  void AddTo(ref List<int> l) { l.Add(1); }
  public string P() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) list.AddRange(new[]{1}); } return n + ""; }
  public string Q() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) { var x = list; x.Add(0); } } return n + ""; }
  public string R() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) new Adder(list).Go(); } return n + ""; }
  public string S() { var q = new Queue<int>(new[]{1,2}); var n = 0; for (int i = 0; i < q.Count; i++) { n++; if (n < 6) q.Enqueue(1); } return n + ""; }
  public string T() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) list.Add(1); } return n + ""; }
  public string U() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 3) list.Clear(); } return n + ""; }
  public string V() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count(); i++) { n++; if (n < 6) list.Add(1); } return n + ""; }
  public string W() { var list = new List<int>{1,2,3}; var n = 0; for (int i = list.Count - 1; i >= 0; i--) { n++; if (n < 6) list.Add(1); } return n + ""; }
  public string X() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i <= list.Count - 1; i++) { n++; if (n < 6) Grow(list); } return n + ""; }
  public string Y() { var list = new List<int>{1,2,3}; var n = 0; int i = 0; for (; i < list.Count; i++) { n++; if (n < 6) Grow(list); } return n + ""; }
  public string Z() { var list = new List<int>{1,2,3}; var n = 0; for (int i = 0; i < list.Count; i++) { n++; if (n < 6) Foo(() => list.Add(1)); } return n + ""; }
  void Foo(Action a) { a(); }
  public string All() { return A()+" "+B()+" "+C()+" "+D()+" "+E()+" "+F()+" "+G()+" "+H()+" "+I()+" "+J()+" "+K()+" "+L()+" "+M()+" "+N()+" "+O()+" "+P()+" "+Q()+" "+R()+" "+S()+" "+T()+" "+U()+" "+V()+" "+W()+" "+X()+" "+Y()+" "+Z(); }
}
class Program {
  public static void Main() { Console.WriteLine(new Prog2().All()); }
}
class Adder { List<int> l; public Adder(List<int> l) { this.l = l; } public void Go() { l.Add(1); } }

