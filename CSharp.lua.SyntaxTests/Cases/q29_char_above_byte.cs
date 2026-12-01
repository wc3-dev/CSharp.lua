using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { V(() => ((char)0x263A).ToString() == "☺"); V(() => new System.Text.StringBuilder().Append((char)0x263A).ToString() == "☺"); V(() => new string((char)0x263A, 2) == "☺☺"); V(() => new string(new[] { (char)0x263A }) == "☺"); }
  static void T2() { V(() => "a☺b".Split((char)0x263A).Length); V(() => "☺a☺".Trim((char)0x263A)); V(() => "a☺b".Replace((char)0x263A, '-')); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
