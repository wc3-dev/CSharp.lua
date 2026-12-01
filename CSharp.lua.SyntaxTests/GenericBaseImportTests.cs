using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A generic class keeps its base type, with its own type parameter in it, in a local of the class it makes; it read that
  /// base through the file's local for the base's namespace, which is set only once every type is defined. A class that
  /// inherits the generic one makes it while it is defined, and the script stopped as it loaded with "attempt to index a
  /// nil value (upvalue 'Lib')" whenever the file's local was added after the generic class was written. Each prints in Lua
  /// what it prints on .NET.
  /// </summary>
  [TestClass]
  public class GenericBaseImportTests {
    private const string Members = @"
namespace App {
  public class IntHolder : Holder<int> {
    public IntHolder() : base(""int"") {}
    public override string Name() => ""IntHolder:"" + base.Name();
  }
  public abstract class Holder<T> : Lib.Pair<T, Lib.Plain> {
    protected Holder(string tag) : base(tag) {}
    public override string Name() => ""Holder<"" + typeof(T).Name + "">:"" + base.Name();
  }
}
namespace Lib {
  public abstract class Pair<TA, TB> {
    public string Tag;
    protected Pair(string tag) { Tag = tag; }
    public virtual string Name() => ""Pair "" + Tag + "" "" + typeof(TB).Name;
  }
  public class Plain {}
}
";

    [TestMethod]
    public void TestAGenericBaseFromAnotherNamespaceIsThereWhenTheTypesAreDefined() {
      SameAsNet.Prints(@"
Console.WriteLine(new App.IntHolder().Name());
Console.WriteLine(new Lib.Plain() != null);", Members);
    }
  }
}
