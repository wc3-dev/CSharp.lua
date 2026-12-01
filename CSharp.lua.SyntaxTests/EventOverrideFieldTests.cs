using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A field-like event that overrides an abstract or virtual event keeps its handlers in a field of another name than the
  /// event's (Fired1), as the base's name is taken, but a raise read the field of the event's own name and found none:
  /// count 0 where .NET counts 22. The raise now reads the field the handlers are kept in. Each prints in Lua what it
  /// prints on .NET.
  /// </summary>
  [TestClass]
  public class EventOverrideFieldTests {
    private const string Members = @"
abstract class Source {
  public abstract event Action Fired;
}

class Button : Source {
  public override event Action Fired;
  public void Press() => Fired?.Invoke();
  public void PressThis() { var handlers = this.Fired; handlers?.Invoke(); }
  public bool Any => Fired != null;
}

class Base {
  public virtual event Action<int> Changed;
  public void Raise(int n) => Changed?.Invoke(n);
}

class Derived : Base {
  public override event Action<int> Changed;
  public void RaiseOwn(int n) { if (Changed != null) Changed(n); }
}

interface IHas {
  event Action Done;
}

class Has : IHas {
  public event Action Done;
  public void Finish() => Done?.Invoke();
}
";

    [TestMethod]
    public void TestAnOverridingFieldLikeEventIsRaised() {
      SameAsNet.Prints(@"
var count = 0;
var button = new Button();
Source source = button;
Console.WriteLine(button.Any);
source.Fired += () => count += 10;
button.Fired += () => count += 1;
button.Press();
button.PressThis();
Console.WriteLine(""count "" + count + "" "" + button.Any);
var total = 0;
var derived = new Derived();
Base b = derived;
b.Changed += n => total += n;
derived.Changed += n => total += n * 100;
derived.RaiseOwn(2);
derived.Raise(5);
Console.WriteLine(""total "" + total);
var done = 0;
var has = new Has();
IHas ihas = has;
ihas.Done += () => done++;
has.Finish();
Console.WriteLine(""done "" + done);", Members);
    }
  }
}
