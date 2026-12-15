using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A string field or auto-property of an object that starts with a text had the text on the class table, where a nil on the
  /// object reads through to it: private string? tampered = "not read"; then tampered = null; left tampered == null false.
  /// The text is now set on each object, when something may set the member to null (every member but a private, a readonly or a
  /// get-only one that nothing in its type writes again). Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class TextFieldSetToNullTests {
    [TestMethod]
    public void TestPrivateFieldSetToNull() {
      SameAsNet.Prints(@"
var a = new Tamper();
Console.WriteLine(a.IsNull());
a.Clear();
Console.WriteLine(a.IsNull());
a.Set(""again"");
Console.WriteLine(a.IsNull() + "" "" + a.Text());
a.Clear();
Console.WriteLine(new Tamper().IsNull() + "" "" + a.IsNull());", @"
class Tamper {
  private string? tampered = ""not read"";
  public bool IsNull() => tampered == null;
  public string Text() => tampered ?? ""none"";
  public void Clear() { tampered = null; }
  public void Set(string text) { tampered = text; }
}");
    }

    [TestMethod]
    public void TestPublicFieldAndPropertySetToNull() {
      SameAsNet.Prints(@"
var a = new Open();
Console.WriteLine(a.Field + "" "" + a.Prop + "" "" + a.Plain + "" "" + a.PlainProp);
a.Field = null;
a.Prop = null;
a.Plain = null;
a.PlainProp = null;
Console.WriteLine((a.Field == null) + "" "" + (a.Prop == null) + "" "" + (a.Plain == null) + "" "" + (a.PlainProp == null));
var b = new Open();
Console.WriteLine(b.Field + "" "" + b.Prop + "" "" + b.Plain + "" "" + b.PlainProp);", @"
class Open {
  public string? Field = ""f"";
  public string? Prop { get; set; } = ""p"";
  public string Plain = ""plain"";
  public string PlainProp { get; set; } = ""plain prop"";
}");
    }

    [TestMethod]
    public void TestReadonlyAndGetOnlySetInTheConstructor() {
      SameAsNet.Prints(@"
Console.WriteLine((new Fixed(true).Tag == null) + "" "" + (new Fixed(true).Id == null) + "" "" + (new Fixed(true).Name == null));
Console.WriteLine(new Fixed(false).Tag + "" "" + new Fixed(false).Id + "" "" + new Fixed(false).Name);
Console.WriteLine(new Steady().Tag + "" "" + new Steady().Id + "" "" + new Steady().Show());", @"
class Fixed {
  public readonly string? Tag = ""tag"";
  public string? Id { get; } = ""id"";
  private readonly string? name = ""name"";
  public string? Name => name;
  public Fixed(bool clear) { if (clear) { Tag = null; Id = null; name = null; } }
}
class Steady {
  public readonly string Tag = ""steady tag"";
  public string Id { get; } = ""steady id"";
  private string label = ""steady label"";
  public string Show() { return label; }
}");
    }

    [TestMethod]
    public void TestBaseFieldSetByADerivedClass() {
      SameAsNet.Prints(@"
var d = new Derived();
Console.WriteLine(d.IsNull() + "" "" + d.Mixed + "" "" + d.Kept);
var e = new Derived { Mixed = null };
Console.WriteLine((e.Mixed == null) + "" "" + e.Kept);
var b = new Base();
Console.WriteLine(b.Mixed + "" "" + b.Kept + "" "" + b.ShowName());", @"
class Base {
  protected string? name = ""base name"";
  public string? Mixed = ""mixed"";
  public string Kept { get; set; } = ""kept"";
  public string ShowName() { return name ?? ""none""; }
}
class Derived : Base {
  public Derived() { name = null; Kept = ""set""; }
  public bool IsNull() => name == null;
}");
    }

    [TestMethod]
    public void TestObjectInitializers() {
      SameAsNet.Prints(@"
var a = new Open2 { Name = null, Title = null, Note = ""n"" };
Console.WriteLine((a.Name == null) + "" "" + (a.Title == null) + "" "" + a.Note);
var b = new Open2();
Console.WriteLine(b.Name + "" "" + b.Title + "" "" + b.Note);
string[] names = { null, ""x"" };
var c = new Open2 { Name = names[0], Title = names[1] };
Console.WriteLine((c.Name == null) + "" "" + c.Title);", @"
class Open2 {
  public string Name = ""name"";
  public string Title { get; set; } = ""title"";
  public string Note { get; set; } = ""note"";
}");
    }

    [TestMethod]
    public void TestStringFromAConstant() {
      SameAsNet.Prints(@"
var a = new FromConst();
a.Text = null;
a.Other = null;
Console.WriteLine((a.Text == null) + "" "" + (a.Other == null) + "" "" + new FromConst().Text + "" "" + FromConst.Shared);
FromConst.Shared = null;
Console.WriteLine(FromConst.Shared == null);", @"
class FromConst {
  const string Greeting = ""hello"";
  public string Text = Greeting;
  public string Other { get; set; } = Greeting + "" there"";
  public static string Shared = ""shared"";
}");
    }

    [TestMethod]
    public void TestOtherTypesStayRight() {
      SameAsNet.Prints(@"
var a = new Others<string>();
a.Count = null;
a.Flag = null;
a.Thing = null;
a.Value = null;
a.Text = null;
Console.WriteLine((a.Count == null) + "" "" + (a.Flag == null) + "" "" + (a.Thing == null) + "" "" + (a.Value == null) + "" "" + (a.Text == null));
var b = new Others<string>();
Console.WriteLine(b.Count + "" "" + b.Flag + "" "" + b.Thing + "" "" + b.Value + "" "" + b.Text + "" "" + b.Number + "" "" + b.Letter);
b.Number = 4;
Console.WriteLine(b.Number + "" "" + new Others<int>().Value);", @"
class Others<T> {
  public int? Count = 5;
  public bool? Flag { get; set; } = true;
  public object Thing = ""thing"";
  public T Value = default;
  public string Text;
  public int Number = 3;
  public char Letter = 'x';
}");
    }

    [TestMethod]
    public void TestStructAndRecord() {
      SameAsNet.Prints(@"
var s = new Spot(1);
Console.WriteLine(s.Name);
s.Name = null;
Console.WriteLine(s.Name == null);
var copy = s;
Console.WriteLine(copy.Name == null);
var r = new Rec();
Console.WriteLine(r.Name + "" "" + r.Other);
var cleared = r with { Name = null };
Console.WriteLine((cleared.Name == null) + "" "" + cleared.Other + "" "" + r.Name);
var made = new Rec { Name = null, Other = null };
Console.WriteLine((made.Name == null) + "" "" + (made.Other == null));
var p = new Pos();
var q = p with { Label = null };
Console.WriteLine(p.Label + "" "" + (q.Label == null));
var w = new Pos(null);
Console.WriteLine(w.Label == null);", @"
struct Spot {
  public string? Name = ""spot"";
  public Spot(int n) { }
}
record Rec {
  public string? Name { get; init; } = ""rec"";
  public string Other { get; set; } = ""other"";
}
record Pos(string? Label = ""label"");
");
    }

    [TestMethod]
    public void TestPrivateWrittenFromElsewhereInItsType() {
      SameAsNet.Prints(@"
var o = new Outer();
Console.WriteLine(o.Show());
o.WipeByNested();
Console.WriteLine(o.Show());
var p = new Outer();
p.WipeByRef();
Console.WriteLine(p.Show());
var q = new Outer();
q.WipeInPartial();
Console.WriteLine(q.Show());
var r = new Outer();
r.WipeByLambda();
Console.WriteLine(r.Show());", @"
partial class Outer {
  private string? a = ""a text"";
  private string? b = ""b text"";
  private string? c = ""c text"";
  private string? d = ""d text"";
  private string? Prop { get; set; } = ""prop text"";
  public string Show() { return (a ?? ""null"") + "","" + (b ?? ""null"") + "","" + (c ?? ""null"") + "","" + (d ?? ""null"") + "","" + (Prop ?? ""null""); }
  class Nested { public static void Wipe(Outer o) { o.a = null; } }
  public void WipeByNested() { Nested.Wipe(this); }
  static void Clear(ref string? s) { s = null; }
  public void WipeByRef() { Clear(ref b); }
  public void WipeByLambda() { System.Action f = () => Prop = null; f(); }
}
partial class Outer {
  public void WipeInPartial() { c = null; }
}");
    }

    [TestMethod]
    public void TestStructWithoutAConstructor() {
      SameAsNet.Prints(@"
var s = new Plain();
Console.WriteLine(s.T + "" "" + s.U);
s.T = null;
Console.WriteLine(s.T == null);
", @"
struct Plain {
  public string? T = ""a"";
  public string U { get; set; } = ""u"";
  public Plain() { }
}");
    }
    [TestMethod]
    public void TestSetThroughAnOtherClass() {
      SameAsNet.Prints(@"
var h = new Holder();
Console.WriteLine(h.Shown());
Helper.Wipe(h);
Console.WriteLine(h.Shown());
Helper.WipeAll(new[] { new Holder(), new Holder() });
Console.WriteLine(new Holder().Shown());", @"
class Holder {
  public string? Label = ""held"";
  public string Shown() { return Label ?? ""null""; }
}
static class Helper {
  public static void Wipe(Holder h) { h.Label = null; }
  public static void WipeAll(Holder[] hs) { foreach (var h in hs) h.Label = null; }
}");
    }
  }
}
