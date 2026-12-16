using System;
class Prog2 {
  static string Show(string s) => "[" + s + "]";
  public string A() { return "a" + true + null; }
  public string B() { int x = 5; return "a" + x + null; }
  public string C() { char c = 'c'; return "a" + c + null + "z"; }
  public string D() { double d = 1.5; return "" + d + null + d; }
  public string E() { long l = 7; return "s" + l + null + (char)99; }
  public string F() { int? n = 3; int? m = null; return "s" + n + null + m; }
  public string G() { return "" + 1 + null + 2; }
  public string H() { int x = 5; return "a" + (x + 1) + null; }
  public string I() { bool b = true; return "a" + b + null + b; }
  public string J() { string str = "q"; return str + null; }
  public string K() { string str = "q"; int x = 5; return str + x + null + x; }
  public string L() { string str = null; return str + null + str; }
  public string M() { string str = "q"; return null + str; }
  public string N() { bool b = true; return null + b; }
  public string O() { string str = "q"; bool b = false; str += b + null; return str; }
  public string P() { object o = null; return o + "z" + null; }
  public string Q() { int x = 5; return "a" + x + null + null + x; }
  public string R() { int x = 5; return $"{"a" + x + null}"; }
  public string S() { float f = 2.5f; return Show("a" + f + null); }
  public string T() { int x = 5; string r = "t"; r += "a" + x + null; return r; }
  public string U() { int x = 5; string r = (null) + "a" + x + (null); return r; }
  public string All() { return A()+"|"+B()+"|"+C()+"|"+D()+"|"+E()+"|"+F()+"|"+G()+"|"+H()+"|"+I()+"|"+J()+"|"+K()+"|"+L()+"|"+M()+"|"+N()+"|"+O()+"|"+P()+"|"+Q()+"|"+R()+"|"+S()+"|"+T()+"|"+U(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All().Replace("|", "\n")); } }
