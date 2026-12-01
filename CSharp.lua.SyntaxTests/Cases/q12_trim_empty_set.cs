using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => "  a ".Trim(new char[0])); V(() => "  a ".Trim((char[])null)); }
  static void T2() { V(() => "  a ".TrimStart(new char[0])); V(() => "  a ".TrimStart((char[])null)); }
  static void T3() { V(() => "  a ".TrimEnd(new char[0])); V(() => "  a ".TrimEnd((char[])null)); }
  static void T4() { V(() => "[a]".Trim('[', ']')); V(() => "%a%".TrimStart('%')); V(() => "^a^".TrimEnd('^')); V(() => "xyaxy".Trim(new[] { 'x', 'y' })); V(() => "\u0001a\u0001".Trim('\u0001').Length); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); H.R("T4", T4); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
