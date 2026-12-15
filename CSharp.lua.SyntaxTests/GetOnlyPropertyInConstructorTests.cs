using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A get-only auto-property that overrides an abstract or a virtual one, or that a derived class may override, and that its
  /// own constructor sets, was set by a call to a setter it does not have: Icon = icon became setIcon(this, icon) and stopped
  /// the game with a nil method. C# sets the property's backing field there; so does the Lua now, and a read, which asks the
  /// getter, a base class's too, gets it. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GetOnlyPropertyInConstructorTests {
    [TestMethod]
    public void TestAbstractPropertyOverriddenByAGetOnlyOne() {
      SameAsNet.Prints(@"
var a = new Hat(""cap"", 3);
Console.WriteLine(a.Show());
Console.WriteLine(a.Icon + "" "" + a.Weight + "" "" + a.Price);
Trait t = a;
Console.WriteLine(t.Icon + "" "" + t.Weight);", @"
abstract class Trait {
  public abstract string Icon { get; }
  public abstract int Weight { get; }
  public abstract int? Price { get; }
  public string Show() { return Icon + "","" + Weight + "","" + Price; }
}
class Hat : Trait {
  public override string Icon { get; }
  public override int Weight { get; }
  public override int? Price { get; }
  public Hat(string icon, int weight) { Icon = icon; Weight = weight; Price = weight * 2; }
}");
    }

    [TestMethod]
    public void TestThisAndSeveralForms() {
      SameAsNet.Prints(@"
var a = new Gear(""g"");
Console.WriteLine(a.Name + "" "" + a.Count + "" "" + a.Left + "" "" + a.Right + "" "" + a.Note);
var b = new Gear(null);
Console.WriteLine((b.Name == null) + "" "" + b.Count);", @"
abstract class Part {
  public abstract string Name { get; }
  public abstract int Count { get; }
  public abstract int Left { get; }
  public abstract int Right { get; }
  public abstract string Note { get; }
}
class Gear : Part {
  public override string Name { get; }
  public override int Count { get; } = 1;
  public override int Left { get; }
  public override int Right { get; }
  public override string Note { get; } = ""initial"";
  public Gear(string name) {
    this.Name = name;
    Count += 4;
    (Left, Right) = (7, 8);
    Console.WriteLine(Name + "" "" + Count + "" "" + Note);
    Note = Note + ""!"";
  }
}");
    }

    [TestMethod]
    public void TestVirtualPropertyAndItsOverride() {
      SameAsNet.Prints(@"
var b = new Base(""base"");
var d = new Derived(""derived"");
Console.WriteLine(b.Name + "" "" + d.Name + "" "" + d.BaseName());
Console.WriteLine(b.Read() + "" "" + d.Read());", @"
class Base {
  public virtual string Name { get; }
  public Base(string name) { Name = name; }
  public string Read() { return Name; }
  public string BaseName() { return ""base:"" + Name; }
}
class Derived : Base {
  public override string Name { get; }
  public Derived(string name) : base(name + ""1"") { Name = name; }
}");
    }

    [TestMethod]
    public void TestBaseReadsBeforeTheDerivedSets() {
      SameAsNet.Prints(@"
var a = new Late(""late"");
Console.WriteLine(a.Label);", @"
abstract class Early {
  public abstract string Label { get; }
  protected Early() { Console.WriteLine(""base sees "" + (Label ?? ""null"")); }
}
class Late : Early {
  public override string Label { get; }
  public Late(string label) { Label = label; Console.WriteLine(""derived sees "" + Label); }
}");
    }

    [TestMethod]
    public void TestInterfaceImplementations() {
      SameAsNet.Prints(@"
IHas[] all = { new Plain(""p""), new Open(""o""), new Own(""w""), new Hidden(""h"") };
foreach (var h in all) Console.WriteLine(h.Label + "" "" + h.Count);", @"
interface IHas { string Label { get; } int Count { get; } }
class Plain : IHas {
  public string Label { get; }
  public int Count { get; }
  public Plain(string label) { Label = label; Count = 1; }
}
class Open : IHas {
  public virtual string Label { get; }
  public virtual int Count { get; }
  public Open(string label) { Label = label; Count = 2; }
}
class Own : Open {
  public override string Label { get; }
  public override int Count { get; }
  public Own(string label) : base(label + ""!"") { Label = label; Count = 3; }
}
class Hidden : IHas {
  public string Label { get; }
  int IHas.Count => 4;
  public Hidden(string label) { Label = label; }
  public int Count => 4;
}");
    }

    [TestMethod]
    public void TestSealedAndStaticAndInit() {
      SameAsNet.Prints(@"
var s = new Closed(""s"");
var t = new Setting { Tag = ""t"" };
var u = new Setting2 { Tag = ""u"", Other = ""o"" };
Console.WriteLine(s.Name + "" "" + t.Tag + "" "" + u.Tag + "" "" + u.Other + "" "" + Statics.Name + "" "" + Statics.Size);", @"
abstract class Named { public abstract string Name { get; } }
sealed class Closed : Named {
  public override string Name { get; }
  public Closed(string name) { Name = name; }
}
class Setting { public virtual string Tag { get; init; } }
class Setting2 : Setting {
  public override string Tag { get; init; }
  public virtual string Other { get; init; }
  public Setting2() { Other = ""ctor""; }
}
static class Statics {
  public static string Name { get; }
  public static int Size { get; }
  static Statics() { Name = ""static name""; Size = 6; }
}");
    }

    [TestMethod]
    public void TestOverrideOfAGetSetPropertyByAGetOnlyOne() {
      SameAsNet.Prints(@"
var a = new Fixed();
a.Level = 5;
Console.WriteLine(a.Level + "" "" + a.Raw());
var b = new Cell(9);
b.Level = 2;
Console.WriteLine(b.Level);", @"
class Adjustable {
  protected int stored = 1;
  public virtual int Level { get { return stored; } set { stored = value; } }
  public int Raw() { return stored; }
}
class Fixed : Adjustable {
  public override int Level { get { return 100; } }
}
class Cell : Adjustable {
  public Cell(int n) { stored = n; }
  public sealed override int Level { get { return stored * 2; } set { stored = value; } }
}");
    }
  }
}
