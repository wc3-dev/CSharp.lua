using System;
class Prog2 {
  public string A() { int v = 4; return new Func<int>(() => v)().ToString(); }
  public string B() { int v = 4; return new Func<int, int>(x => x + v)(3).ToString(); }
  public string C() { int v = 4; Func<int> f = () => v; return f().ToString(); }
  public string D() { int v = 4; return (new Func<int>(() => v + 1))().ToString(); }
  public string E() { int v = 4; return new Action(() => v++).ToString().Length > 0 ? v.ToString() : ""; }
  public string F() { int v = 5; new Action(() => v++)(); return v.ToString(); }
  public string G() { int v = 4; return ((Func<int>)(() => v * 2))().ToString(); }
  public string H() { return new Func<string>(delegate { return "d"; })(); }
  public string All() { return A() + B() + C() + D() + E() + F() + G() + H(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All()); } }
