using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => "  a ".AsSpan().Trim().ToString()); V(() => "  a ".AsSpan().TrimStart().ToString()); V(() => "  a ".AsSpan().TrimEnd().ToString()); }
  static void T2() { V(() => "abc".AsSpan(1).ToString()); V(() => "abc".AsSpan(1, 1).ToString()); V(() => "xxaxx".AsSpan().Trim('x').ToString()); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
