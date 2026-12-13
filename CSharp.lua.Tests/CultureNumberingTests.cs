using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// What the compiler writes does not depend on the culture of the machine it runs on, nor on the order its files come in:
  /// a number was written with the culture's minus (U+2212 in Swedish), and the numbers that tell members of the same name
  /// apart (getDefault1, getDefault2...) followed the order the files were transformed in.
  /// </summary>
  [TestClass]
  public class CultureNumberingTests {
    private static T In<T>(CultureInfo culture, Func<T> action) {
      var current = CultureInfo.CurrentCulture;
      var currentUI = CultureInfo.CurrentUICulture;
      var defaultCulture = CultureInfo.DefaultThreadCurrentCulture;
      var defaultUI = CultureInfo.DefaultThreadCurrentUICulture;
      CultureInfo.CurrentCulture = culture;
      CultureInfo.CurrentUICulture = culture;
      CultureInfo.DefaultThreadCurrentCulture = culture;
      CultureInfo.DefaultThreadCurrentUICulture = culture;
      try {
        return action();
      } finally {
        CultureInfo.CurrentCulture = current;
        CultureInfo.CurrentUICulture = currentUI;
        CultureInfo.DefaultThreadCurrentCulture = defaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = defaultUI;
      }
    }

    private static string Class(string ns, string name, string bas, string modifiers, string value) =>
      $"namespace {ns} {{ public class {name} : {bas} {{ {modifiers} string Default {{ get {{ return \"{value}\"; }} }} }} }}";

    // The same members of the same name down a chain of classes of two namespaces, in files one by one.
    private static (string Text, string Path)[] Files() => new[] {
      ("namespace Moonwell { public class Widget { public string Default { get { return \"Widget\"; } } } }", "Widget.cs"),
      (Class("Moonwell", "Unit", "Widget", "public new virtual", "Unit"), "Unit.cs"),
      (Class("Moonwell", "Hero", "Unit", "public override", "Hero"), "Hero.cs"),
      (Class("Moonwell.Objects", "StandardUnit", "Moonwell.Hero", "public new virtual", "StandardUnit"), "StandardUnit.cs"),
      (Class("Moonwell.Objects", "StandardHero", "StandardUnit", "public override", "StandardHero"), "StandardHero.cs"),
      ("namespace Moonwell { public class Program { public static void Main() { } } }", "Program.cs"),
    };

    // The name each class's Default is written with, as "getDefault1 Unit": the getter's name and what it returns.
    private static string Names((string Text, string Path)[] files) {
      var corLib = typeof(object).Assembly.Location;
      var libs = new List<string> { corLib };
      foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(corLib), "*.dll")) {
        try {
          System.Reflection.Assembly.LoadFile(path);
          libs.Add(path);
        } catch (Exception) {
          // Not a managed library.
        }
      }
      var generator = new LuaSyntaxGenerator(files, libs, null, Array.Empty<string>(), new LuaSyntaxGenerator.SettingInfo { IsNoConcurrent = true });
      var folder = Path.Combine(Path.GetTempPath(), "culture-numbering-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      try {
        generator.Generate(folder);
        var lines = Directory.GetFiles(folder, "*.lua", SearchOption.AllDirectories)
          .OrderBy(file => file, StringComparer.Ordinal)
          .SelectMany(file => File.ReadAllLines(file))
          .Select(line => line.Trim())
          .ToArray();
        return string.Join("\n", Enumerable.Range(0, lines.Length - 1)
          .Where(i => lines[i].StartsWith("getDefault", StringComparison.Ordinal) && lines[i].Contains("= function"))
          .Select(i => lines[i].Split(' ')[0] + " " + lines[i + 1])
          .OrderBy(line => line, StringComparer.Ordinal));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [TestMethod]
    public void TestNumbersOfRangesAreWrittenTheSameInSwedishAndInvariant() {
      var invariant = In(CultureInfo.InvariantCulture, () => GameLuaOutput.Compile("Ranges"));
      var swedish = In(new CultureInfo("sv-SE"), () => GameLuaOutput.Compile("Ranges"));
      Assert.IsFalse(swedish.Contains('\u2212'), "a minus of the culture is in the Lua");
      Assert.IsTrue(invariant == swedish, "the Lua differs by culture");
    }

    [TestMethod]
    public void TestSameNamedMembersAreNumberedTheSameInSwedishAndInvariant() {
      var invariant = In(CultureInfo.InvariantCulture, () => Names(Files()));
      var swedish = In(new CultureInfo("sv-SE"), () => Names(Files()));
      StringAssert.Contains(invariant, "getDefault1");
      Assert.AreEqual(invariant, swedish);
    }

    [TestMethod]
    public void TestSameNamedMembersAreNumberedTheSameInAnyOrderOfTheFiles() {
      var files = Files();
      var expected = Names(files);
      StringAssert.Contains(expected, "getDefault1");
      var order = Enumerable.Range(0, files.Length).ToArray();
      for (int shift = 1; shift < files.Length; ++shift) {
        var rotated = order.Select(i => files[(i + shift) % files.Length]).ToArray();
        Assert.AreEqual(expected, Names(rotated), "rotated by " + shift);
        var reversed = rotated.Reverse().ToArray();
        Assert.AreEqual(expected, Names(reversed), "reversed after rotating by " + shift);
      }
    }
  }
}
