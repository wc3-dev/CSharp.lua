using System;
using System.Collections.Generic;
class H<T> {
  static int store;
  public static int P { get { return store; } set { store = value; } }
  static List<Action<T>> hs = new List<Action<T>>();
  public static event Action<T> Went { add { hs.Add(value); } remove { hs.Remove(value); } }
  public static event Action<T> Plain;
  public static void Fire(T t) { foreach (var h in hs.ToArray()) h(t); Plain?.Invoke(t); }
  public class Inner {
    public string Prop() { P = 5; P += 2; P++; return P + ""; }
    public string Add(T t) { var n = ""; Action<T> cb = x => n += "w" + x; Went += cb; Fire(t); Went -= cb; Fire(t); return n; }
    public string Plain2(T t) { var n = ""; Action<T> cb = x => n += "p" + x; Plain += cb; Fire(t); Plain -= cb; Fire(t); return n; }
    public string Qualified(T t) { var n = ""; Action<T> cb = x => n += "q" + x; H<T>.Went += cb; Fire(t); H<T>.Went -= cb; Fire(t); return n; }
  }
  public string Self(T t) { var n = ""; Action<T> cb = x => n += "s" + x; Went += cb; Fire(t); Went -= cb; Fire(t); return n; }
}
class Prog2 {
  public string A() { return new H<int>.Inner().Prop(); }
  public string B() { return new H<string>.Inner().Add("s"); }
  public string C() { return new H<string>.Inner().Plain2("s"); }
  public string D() { return new H<string>.Inner().Qualified("s"); }
  public string E() { return new H<string>().Self("s"); }
  public string All() { return A() + "|" + B() + "|" + C() + "|" + D() + "|" + E(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All().Replace("|", "\n")); } }

