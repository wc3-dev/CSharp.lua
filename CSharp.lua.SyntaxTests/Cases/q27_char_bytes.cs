using System;
using System.Globalization;
class Program {
  static void P(Func<string[]> f) { try { var a = f(); if (a == null) { Console.WriteLine("null"); return; } var s = a.Length + ":"; foreach (var x in a) s += x == null ? "{null}" : "[" + x + "]"; Console.WriteLine(s); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void V<T>(Func<T> f) { try { Console.WriteLine("(" + f() + ")"); } catch (Exception e) { Console.WriteLine("EX " + e.GetType().Name); } }
  static void T1() { string text = "aéb"; V(() => new string("aéb".ToCharArray()) == "aéb"); V(() => new string(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Reverse(System.Linq.Enumerable.Reverse(text)))) == text); V(() => new string(text.ToCharArray(), 1, text.Length - 1) == text.Substring(1)); V(() => new string(text[1], 2).Length == 2); }
  static void T2() { string text = "aéb"; V(() => { var sb = new System.Text.StringBuilder(); foreach (char c in text) sb.Append(c); return sb.ToString() == text; }); }
  static void T3() { string text = "aéb"; V(() => "éab".Trim("éab"[0]).Length < "éab".Length); V(() => text.TrimEnd('b').EndsWith("é")); V(() => text.Split('b')[0] == "aé"); V(() => text.Replace('b', 'x').EndsWith("x")); V(() => text.LastIndexOf('b') == text.Length - 1); V(() => text.IndexOf("é") == 1); }
  static void T4() { V(() => "aébéc".Split("aébéc"[1]).Length); V(() => "aéa".LastIndexOf("aéa"[1])); V(() => "aéa".TrimStart('a').TrimStart("aéa"[1]).Length < "éa".Length); }
  static void Main() { H.R("T1", T1); H.R("T2", T2); H.R("T3", T3); H.R("T4", T4); }
}

static class H { public static void R(string n, System.Action a) { System.Console.WriteLine("# " + n); try { a(); } catch (System.Exception e) { string m; try { m = e.Message; } catch (System.Exception) { m = "?"; } System.Console.WriteLine("#! " + n + " " + m); System.Console.WriteLine(n + " EXC"); } } }
