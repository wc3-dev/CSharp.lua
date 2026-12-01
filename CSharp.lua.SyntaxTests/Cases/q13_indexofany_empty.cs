using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => "abc".IndexOfAny(new char[0])); V(() => "abc".LastIndexOfAny(new char[0])); V(() => "".IndexOfAny(new char[0])); }
  static void T2() { V(() => "abc".IndexOfAny(new[] { 'c', 'b' })); V(() => "abc".IndexOfAny(new[] { 'c', 'b' }, 2)); V(() => "b]".IndexOfAny(new[] { ']', '^' })); V(() => "abcabc".LastIndexOfAny(new[] { 'a', 'b' })); V(() => "abcabc".LastIndexOfAny(new[] { 'a' }, 2)); }
  static void T3() { V(() => "".LastIndexOfAny(new[] { 'a' })); V(() => "a-b".IndexOfAny(new[] { '-' }, 1, 1)); V(() => "a-b".IndexOfAny(new[] { 'b' }, 0, 2)); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
