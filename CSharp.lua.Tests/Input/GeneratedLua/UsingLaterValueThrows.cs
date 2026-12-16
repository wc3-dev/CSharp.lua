using System;
using System.Collections.Generic;
class Res : IDisposable { public string N; public static List<string> Log = new List<string>(); public Res(string n) { N = n; Log.Add("make " + n); } public void Dispose() { Log.Add("dispose " + N); } }
class Prog2 {
  static Res Fail() { Res.Log.Add("fail"); throw new Exception("boom"); }
  static Res Make(string n) => new Res(n);
  static string Done() { var r = string.Join(",", Res.Log); Res.Log.Clear(); return r; }
  public string A() { try { using Res a = new Res("a"), b = Fail(); } catch (Exception) { } return Done(); }
  public string B() { try { using (Res a = new Res("a"), b = Fail()) { } } catch (Exception) { } return Done(); }
  public string C() { try { using (Res a = new Res("a"), b = new Res("b"), c = Fail()) { } } catch (Exception) { } return Done(); }
  public string D() { try { using Res a = new Res("a"); using Res b = Fail(); } catch (Exception) { } return Done(); }
  public string G() { try { using (Res a = new Res("a"), b = new Res(null ?? Throw())) { } } catch (Exception) { } return Done(); }
  static string Throw() { Res.Log.Add("throw"); throw new Exception(); }
  public string J() { try { using Res a = new Res("a"), b = new Res("b"), c = Fail(), d = new Res("d"); } catch (Exception) { } return Done(); }
  int Ret() { using (Res a = Make("a"), b = Make("b")) { Res.Log.Add("body"); return 7; } }
  public string K() { var v = Ret(); return v + " " + Done(); }
  public string L() { var n = 0; for (int i = 0; i < 5; i++) { using (Res a = Make("a" + i), b = Make("b" + i)) { if (i == 1) continue; if (i == 3) break; n += i; } } return n + " " + Done(); }
  string RetDecl() { using Res a = Make("a"), b = Make("b"); Res.Log.Add("body"); return "r"; }
  public string M() { var v = RetDecl(); return v + " " + Done(); }
  public string N() { var n = 0; for (int i = 0; i < 4; i++) { using Res a = Make("a" + i), b = Make("b" + i); if (i == 1) continue; if (i == 2) break; n += 10; } return n + " " + Done(); }
  public string O() { Func<int> f = () => { using (Res a = Make("a"), b = Make("b")) { return 3; } }; return f() + " " + Done(); }
  public string P() { try { using (Res a = Make("a"), b = Make("b")) { throw new Exception("x"); } } catch (Exception e) { Res.Log.Add("caught " + e.Message); } return Done(); }
  public string Q() { using (Res a = null, b = Make("b")) { Res.Log.Add("q"); } return Done(); }
  public string R() { using (Res a = Make("a"), b = Make("b")) using (Res c = Make("c")) { Res.Log.Add("body"); } return Done(); }
  public string S() { var n = 0; foreach (var x in new[]{1,2,3}) { using (Res a = Make("a"), b = Make("b")) { using (Res c = Make("c")) { if (x == 2) continue; n += x; } } } return n + " " + Done(); }
  public string T() { var n = 0; while (true) { using (Res a = Make("a"), b = Make("b")) { n++; if (n > 2) break; } } return n + " " + Done(); }
  public string All() { return A()+"|"+B()+"|"+C()+"|"+D()+"|"+G()+"|"+J()+"|"+K()+"|"+L()+"|"+M()+"|"+N()+"|"+O()+"|"+P()+"|"+Q()+"|"+R()+"|"+S()+"|"+T(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All().Replace("|", "\n")); } }
