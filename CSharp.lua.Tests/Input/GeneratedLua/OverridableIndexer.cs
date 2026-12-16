using System;
abstract class Shape {
  public abstract int this[int i] { get; }
  public virtual string this[string s] { get { return "base" + s; } }
  public string Total() { return (this[1] + this[2]).ToString() + this["x"]; }
}
class Sq : Shape {
  public override int this[int i] { get { return i * 10; } }
  public override string this[string s] { get { return "sq" + s; } }
}
class Mid : Shape { public override int this[int i] { get { return i; } } }
class Leaf : Mid { public override int this[int i] { get { return base[i] + 100; } } }
interface IBox { int this[int i] { get; } }
class Box : IBox { public int this[int i] { get { return -i; } } }
class Prog2 {
  public string All() { return new Sq().Total() + "|" + new Mid().Total() + "|" + new Leaf().Total() + "|" + new Box()[3] + "|" + ((IBox)new Box())[4]; }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All()); } }
