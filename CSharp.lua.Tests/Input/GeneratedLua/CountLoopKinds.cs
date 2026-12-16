using System;
using System.Collections.Generic;
using System.Linq;
interface IThing { void Update(); }
class A1 : IThing { public int V; public void Update() { V++; } }
class A2 : IThing { public int V; public void Update() { V += 2; } }
class Killer : IThing { public static List<IThing> World = new List<IThing>(); public void Update() { World.RemoveAt(0); } }
class Base2 { public virtual void Step() { } }
class Step1 : Base2 { public override void Step() { } }
class Step2 : Base2 { public static List<Base2> All = new List<Base2>(); public override void Step() { All.RemoveAt(All.Count - 1); } }
class Other { }
class Prog2 {
  List<IThing> things = new List<IThing>();
  List<Other> others = new List<Other>();
  List<Base2> steps = new List<Base2>();
  int sum;
  void Touch() { sum++; }
  void AddOther() { others.Add(new Other()); }
  void Temp() { var t = new List<IThing>(); t.Add(new A1()); sum += t.Count; }
  public string F1() { var l = new List<int>{1,2,3}; var s = 0; for (int i = 0; i < l.Count; i++) s += l[i]; return s + ""; }
  public string F2(List<A1> l) { var s = 0; for (int i = 0; i < l.Count; i++) { l[i].Update(); s += l[i].V; } return s + ""; }
  public string F3(List<int> src) { var r = new List<int>(); for (int i = 0; i < src.Count; i++) if (src[i] > 1) r.Add(src[i]); return r.Count + ""; }
  public string F4() { things.Clear(); things.Add(new A1()); things.Add(new A2()); for (int i = 0; i < things.Count; i++) things[i].Update(); return things.Count + ""; }
  public string F5() { steps.Clear(); steps.Add(new Step1()); steps.Add(new Step1()); for (int i = 0; i < steps.Count; i++) steps[i].Step(); return steps.Count + ""; }
  public string F6(Action a) { var l = new List<int>{1,2,3}; var s = 0; for (int i = 0; i < l.Count; i++) { a(); s++; } return s + ""; }
  public string F7() { var l = new List<string>{"a","b"}; var s = 0; for (int i = 0; i < l.Count; i++) s += Math.Max(l[i].Length, 1); return s + ""; }
  public string F8() { things.Clear(); things.Add(new A1()); for (int i = 0; i < things.Count; i++) AddOther(); return others.Count + ""; }
  public string F9() { things.Clear(); things.Add(new A1()); for (int i = 0; i < things.Count; i++) Temp(); return sum + ""; }
  public string F10() { things.Clear(); things.Add(new A1()); for (int i = 0; i < things.Count; i++) Touch(); return sum + ""; }
  public string F11() { var l = new List<int>{1,2,3}; var s = 0; for (int i = 0; i < l.Count; i++) { l.ForEach(x => s += x); } return s + ""; }
  public string F12() { var l = new List<int>{1,2,3}; var s = 0; var extra = new List<int>(); for (int i = 0; i < l.Count; i++) { extra.Add(i); extra.Clear(); } return extra.Count + ""; }
  public string F13() { var l = new List<int>{1,2,3}; var q = l.Where(x => x > 1).ToList(); var s = 0; for (int i = 0; i < q.Count; i++) { l.Add(1); s++; } return s + ""; }
  public string F14() { var d = new Dictionary<int,int>{{1,1},{2,2}}; var s = 0; for (int i = 0; i < d.Count; i++) { s += d[i + 1]; } return s + ""; }
  public string F15() { var l = new List<int>{1,2,3}; var s = 0; var copy = new List<int>(l); for (int i = 0; i < l.Count; i++) { copy.RemoveAt(0); s++; } return s + ""; }
  public string F16() { var l = new List<int>{1,2,3}; var s = 0; List<int> alias = l; for (int i = 0; i < l.Count; i++) { alias.Add(0); s++; if (s > 5) break; } return s + ""; }
  public string F17() { things.Clear(); things.Add(new Killer()); things.Add(new A1()); Killer.World = things; for (int i = 0; i < things.Count; i++) things[i].Update(); return things.Count + ""; }
  public string F18() { steps.Clear(); steps.Add(new Step1()); steps.Add(new Step2()); Step2.All = steps; for (int i = 0; i < steps.Count; i++) steps[i].Step(); return steps.Count + ""; }
  public string All() { return F1()+" "+F2(new List<A1>{new A1()})+" "+F3(new List<int>{1,2,3})+" "+F4()+" "+F5()+" "+F6(() => {})+" "+F7()+" "+F8()+" "+F9()+" "+F10()+" "+F11()+" "+F12()+" "+F13()+" "+F14()+" "+F15()+" "+F16()+" "+F17()+" "+F18(); }
}
class Program {
  public static void Main() { Console.WriteLine(new Prog2().All()); }
}
