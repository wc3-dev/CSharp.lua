using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { P(() => "a,b,,c".Split(',')); P(() => "a,b,c".Split(',', 2)); P(() => "a,,c".Split(',', StringSplitOptions.RemoveEmptyEntries)); P(() => "a,,b,c".Split(',', 2, StringSplitOptions.RemoveEmptyEntries)); }
  static void T2() { P(() => "a--b--c".Split("--")); P(() => "a--b--c".Split("--", 2)); P(() => "a----c".Split("--", StringSplitOptions.RemoveEmptyEntries)); P(() => "a----b--c".Split("--", 2, StringSplitOptions.RemoveEmptyEntries)); }
  static void T3() { P(() => "a,b;c".Split(new[] { ',', ';' })); P(() => "a,b;c".Split(new[] { ',', ';' }, 2)); P(() => "a,;c".Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)); P(() => "a,;b;c".Split(new[] { ',', ';' }, 2, StringSplitOptions.RemoveEmptyEntries)); }
  static void T4() { P(() => "a,b;;c".Split(new[] { ",", ";" }, StringSplitOptions.RemoveEmptyEntries)); P(() => "a,b;c".Split(new[] { ",", ";" }, 2, StringSplitOptions.None)); }
  static void T5() { P(() => "a,b,c".Split(',', count: 2)); P(() => "a,,c".Split(separator: ',', options: StringSplitOptions.RemoveEmptyEntries)); P(() => "a,,c".Split(options: StringSplitOptions.RemoveEmptyEntries, separator: ',')); P(() => "a,b,c".Split(count: 2, separator: ',')); }
  static void T6() { P(() => "a,b,c".Split(",", count: 2)); P(() => "a,,c".Split(separator: ",", options: StringSplitOptions.RemoveEmptyEntries)); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); H.R("T4", T4); H.R("T5", T5); H.R("T6", T6); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
