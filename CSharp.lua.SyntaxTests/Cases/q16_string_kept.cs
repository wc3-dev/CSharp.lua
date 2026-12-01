using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => "1.2.3".Contains("1.2.3")); V(() => "a(b".Contains("(")); V(() => "abc".Contains("z*")); V(() => "x%%ab".IndexOf("%%ab")); }
  static void T2() { V(() => "abcABC".IndexOf("CA", StringComparison.OrdinalIgnoreCase)); V(() => "abc".IndexOf('B', StringComparison.OrdinalIgnoreCase)); V(() => "abcabc".IndexOf("B", 2, StringComparison.OrdinalIgnoreCase)); V(() => "abcABC".LastIndexOf("b", StringComparison.OrdinalIgnoreCase)); }
  static void T3() { V(() => "abc".StartsWith('a')); V(() => "abc".EndsWith('c')); V(() => "".StartsWith('a')); V(() => "abc".EndsWith("")); }
  static void T4() { V(() => string.Concat("a", "b".Replace("b", "c"))); V(() => new System.Text.StringBuilder("aaa").Replace("aa", "b").ToString()); V(() => new System.Text.StringBuilder("a.b").Replace(".", "-").ToString()); }
  static void T5() { V(() => "abc".IndexOf("b", int.MaxValue)); V(() => "abc".IndexOf("b", 0, int.MaxValue)); V(() => "abc".Substring(1, int.MaxValue)); V(() => "abc".LastIndexOf("b", int.MaxValue)); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); H.R("T4", T4); H.R("T5", T5); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
