using System;
using System.Collections.Generic;
using System.Linq;
interface IHas { int Count2 { get; } string Name { get; } }
abstract class Base : IHas {
  public abstract int Count2 { get; }
  public abstract string Name { get; }
  protected abstract string Value { get; set; }
  protected abstract IReadOnlyList<int> Items { get; }
  public abstract string Label { get; protected set; }
  public string Describe() {
    Value = null;
    var a = Count2 + this.Count2;
    Func<int> f = () => Count2 * 2;
    int L() => Count2 + 1;
    var sw = Name switch { "n" => 1, _ => 2 };
    var items = Items.Count + this.Items.Count + Items[0];
    string r = Name?.ToUpper();
    var p = this is { Count2: 3 };
    Label = "l";
    Label += "m";
    return a + " " + f() + " " + L() + " " + sw + " " + "" + items + " " + r + " " + p + " " + Label + " " + Value + " " + 1 + " " + (Name == "n") + (Count2 > 2 ? "big" : "small") + " " + 2;
  }
  public int Sum() { int s = 0; for (int i = 0; i < Count2; i++) s += i; return s; }
}
class Impl : Base {
  public override int Count2 => 3;
  public override string Name => "n";
  string v = "val";
  protected override string Value { get => v; set => v = value ?? "null"; }
  protected override IReadOnlyList<int> Items => new[] { 7, 8 };
  string lab;
  public override string Label { get => lab; protected set => lab = value + "!"; }
}
abstract class Mid : Base {
  public override string Name => Count2 + "mid";
}
class Leaf : Mid {
  public override int Count2 => 9;
  protected override string Value { get; set; }
  protected override IReadOnlyList<int> Items => new List<int> { 1 };
  public override string Label { get; protected set; }
}
class Program {
  public static void Main() {
    Console.WriteLine(new Impl().Describe());
    Console.WriteLine(new Leaf().Describe());
    Console.WriteLine(new Impl().Sum() + " " + new Leaf().Sum());
    IHas h = new Leaf(); Console.WriteLine(h.Name + h.Count2);
  }
}

