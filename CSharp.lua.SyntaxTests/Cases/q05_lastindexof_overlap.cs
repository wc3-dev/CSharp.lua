using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => "aaa".LastIndexOf("aa")); V(() => "ababab".LastIndexOf("abab")); V(() => "aaaa".LastIndexOf("aa", 2)); V(() => "aXaXa".LastIndexOf("aXa")); }
  static void T2() { V(() => "abcabc".LastIndexOf("bc", 3)); V(() => "abcabc".LastIndexOf("bc")); V(() => "aaaa".LastIndexOf("aa", 3, 2)); V(() => "aAaA".LastIndexOf("aa", StringComparison.OrdinalIgnoreCase)); }
  static void T3() { V(() => "a.b.c".LastIndexOf(".")); V(() => "a%b%c".LastIndexOf("%")); V(() => "abcabc".LastIndexOf('b', 3)); V(() => "abcabc".LastIndexOf('a', 5, 2)); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
