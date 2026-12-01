using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => "aBc".Replace("b", "x", StringComparison.OrdinalIgnoreCase)); V(() => "aBc".Replace("b", "x", true, CultureInfo.InvariantCulture)); V(() => "aBc".Replace("b", "x", StringComparison.Ordinal)); V(() => "aBc".Replace("b", "x", false, CultureInfo.InvariantCulture)); }
  static void T2() { V(() => "abc".Replace("", "x")); V(() => "abc".Replace(null, "x")); V(() => "abc".Replace("", "x", StringComparison.OrdinalIgnoreCase)); }
  static void T3() { V(() => "abc".Replace("b", null)); V(() => "a.b".Replace(".", "%1")); V(() => "aaa".Replace("aa", "b")); V(() => "AbAB".Replace("ab", "%", StringComparison.OrdinalIgnoreCase)); V(() => string.Concat("a", "b".Replace("b", "c"))); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
