using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { P(() => "a,b;c|d".Split(new[] { ";", "|", "," }, StringSplitOptions.None)); P(() => "a,b;c|d".Split(new[] { "|", ";", "," }, StringSplitOptions.None)); }
  static void T2() { P(() => "aXYb".Split(new[] { "X", "XY" }, StringSplitOptions.None)); P(() => "aXYbXc".Split(new[] { "XY", "X" }, StringSplitOptions.None)); P(() => "one--two-three".Split(new[] { "-", "--" }, StringSplitOptions.None)); }
  static void T3() { P(() => "a.b%c".Split(new[] { "%", "." }, StringSplitOptions.None)); P(() => "a,b".Split(new[] { ",", null }, StringSplitOptions.None)); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
