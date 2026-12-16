using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// A type that has an interface declared inside it as its own (class Door : Door.IOpen) stopped the build with no line ("check depend failed"):
  /// the interface depends on the type it is declared in, and the type on the interface. The interface is now written before the type,
  /// and the type takes over the table the interface was set in. The sample is built as a program with a manifest, as a project is, and
  /// run with the types in its order. Tried: a class, a struct, a generic class, two interfaces one of which extends the other, and a
  /// nested class that implements the interface.
  /// </summary>
  [TestClass]
  public class InterfaceInItsOwnTypeTests {
    [TestMethod]
    public void TestATypeThatImplementsAnInterfaceDeclaredInsideItIsBuiltAndRuns() {
      var dir = Path.Combine(Path.GetTempPath(), "interface-in-its-own-type-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      try {
        var code = File.ReadAllText(Path.Combine(@"..\..\..\Input\GeneratedLua", "InterfaceInItsOwnType.cs"));
        var generator = new LuaSyntaxGenerator(new (string, string)[] { (code, "InterfaceInItsOwnType.cs") }, Compiler.GetSystemLibs(), null, Array.Empty<string>(), new LuaSyntaxGenerator.SettingInfo { IsPreventDebugObject = true });
        generator.Generate(dir);
        var manifest = File.ReadAllText(Path.Combine(dir, "manifest.lua"));
        var types = Regex.Matches(manifest.Substring(manifest.IndexOf("types", StringComparison.Ordinal)), "\"([\\w.]+)\"").Select(i => i.Groups[1].Value).TakeWhile(i => i != "Program.Main").ToList();
        var lua = File.ReadAllText(Path.Combine(dir, "InterfaceInItsOwnType.lua"));
        var output = CoreSystemLua.Run(lua + "\nSystem.init({ types = { " + string.Join(", ", types.Select(i => "\"" + i + "\"")) + " } })\nProgram.Main()\n");
        Assert.AreEqual("open\nhandle\nlockshut\nput\nmove\n", output);
      } finally {
        Directory.Delete(dir, true);
      }
    }
  }
}
