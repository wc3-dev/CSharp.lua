using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { P(() => "a b\tc".Split()); }
  static void T2() { P(() => "a b\tc".Split((char[])null)); P(() => "a b\tc".Split(new char[0])); }
  static void T3() { P(() => "a b\tc".Split((string)null)); P(() => "a b\tc".Split((string[])null, StringSplitOptions.None)); P(() => "a b\tc".Split(new string[0], StringSplitOptions.None)); }
  static void T4() { P(() => "a  b".Split((char[])null, StringSplitOptions.RemoveEmptyEntries)); P(() => "a b c".Split((char[])null, 2)); P(() => "a\nb\rc".Split()); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); H.R("T4", T4); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
