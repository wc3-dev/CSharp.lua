using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CSharpLua.Tests {
  /// <summary>Compiles files to Lua in a chosen order of transforming them, to see whether the Lua depends on it.</summary>
  internal static class NamingOrder {
    /// <summary>
    /// All the Lua written for the files (each .lua file, by its name, and the manifest). transformOrder, as indexes into
    /// files, is the order the files are transformed one after the other; null leaves it to the compiler, which transforms them
    /// on several threads unless sequential is set.
    /// </summary>
    public static string Compile((string Text, string Path)[] files, IReadOnlyList<int> transformOrder = null, bool sequential = true) {
      var setting = new LuaSyntaxGenerator.SettingInfo { IsNoConcurrent = sequential, TransformOrder = transformOrder };
      var generator = new LuaSyntaxGenerator(files, Compiler.GetSystemLibs(), null, Array.Empty<string>(), setting);
      var folder = Path.Combine(Path.GetTempPath(), "naming-order-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      try {
        generator.Generate(folder);
        var sb = new StringBuilder();
        foreach (var file in Directory.GetFiles(folder, "*.lua", SearchOption.AllDirectories).OrderBy(i => i, StringComparer.Ordinal)) {
          sb.Append("-- ").Append(Path.GetRelativePath(folder, file)).Append('\n');
          sb.Append(File.ReadAllText(file)).Append('\n');
        }
        return sb.ToString();
      } finally {
        Directory.Delete(folder, true);
      }
    }

    /// <summary>The first line where two texts differ, with the lines around it, or null when they are the same.</summary>
    public static string FirstDifference(string expected, string actual) {
      if (expected == actual) {
        return null;
      }
      var a = expected.Split('\n');
      var b = actual.Split('\n');
      int i = 0;
      while (i < a.Length && i < b.Length && a[i] == b[i]) {
        ++i;
      }
      return $"line {i + 1}: expected `{(i < a.Length ? a[i].Trim() : "<end>")}` but got `{(i < b.Length ? b[i].Trim() : "<end>")}`";
    }

    /// <summary>The orders to try: reversed, rotated, and some shuffles of a seed.</summary>
    public static IEnumerable<int[]> Orders(int count, int shuffles) {
      var identity = Enumerable.Range(0, count).ToArray();
      yield return identity.Reverse().ToArray();
      for (int shift = 1; shift < count; ++shift) {
        yield return identity.Select(i => (i + shift) % count).ToArray();
      }
      var random = new Random(count * 7919);
      for (int i = 0; i < shuffles; ++i) {
        yield return identity.OrderBy(_ => random.Next()).ToArray();
      }
    }
  }
}
