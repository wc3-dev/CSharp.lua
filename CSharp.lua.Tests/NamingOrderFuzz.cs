using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CSharpLua.Tests {
  /// <summary>Random class hierarchies of same-named members, one class to a file and a file that uses them.</summary>
  internal static class NamingOrderFuzz {
    private enum Kind { Method, Auto, Prop, Field, Event, CustomEvent }
    private enum Mod { None, New, Virtual, NewVirtual, Override, Private, Abstract }

    private sealed class Member {
      public string Name;
      public Kind Kind;
      public Mod Mod;
      public string Overload; // an extra parameter for a method, to make an overload
    }

    private static bool CanBeOverridden(Member m) => m.Mod is Mod.Virtual or Mod.NewVirtual or Mod.Override or Mod.Abstract;

    public static (string Text, string Path)[] Build(int seed, int classCount = 4) {
      var random = new Random(seed);
      var names = new[] { "Alpha", "Beta" };
      var classes = new List<List<Member>>();
      var parents = new List<int>();
      for (int c = 0; c < classCount; ++c) {
        int parent = c == 0 ? -1 : (random.Next(3) == 0 ? random.Next(c) : c - 1);
        parents.Add(parent);
        // What a class inherits, by name: the member found nearest.
        var inherited = new Dictionary<string, Member>();
        for (int p = parent; p >= 0; p = parents[p]) {
          foreach (var m in classes[p]) {
            if (!inherited.ContainsKey(m.Name) && m.Mod != Mod.Private) {
              inherited[m.Name] = m;
            }
          }
        }
        var members = new List<Member>();
        foreach (var name in names.OrderBy(_ => random.Next())) {
          if (random.Next(4) == 0) {
            continue;
          }
          inherited.TryGetValue(name, out var baseMember);
          var kind = (Kind)random.Next(6);
          Mod mod;
          if (baseMember != null && CanBeOverridden(baseMember) && baseMember.Mod != Mod.Abstract && random.Next(2) == 0) {
            kind = baseMember.Kind;
            mod = Mod.Override;
          } else if (baseMember != null) {
            mod = random.Next(3) switch { 0 => Mod.New, 1 => Mod.NewVirtual, _ => Mod.New };
          } else {
            mod = random.Next(4) switch { 0 => Mod.Virtual, 1 => Mod.Private, _ => Mod.None };
          }
          if (kind == Kind.Field && (mod is Mod.Virtual or Mod.NewVirtual or Mod.Override)) {
            mod = baseMember != null ? Mod.New : Mod.None;
          }
          if (kind == Kind.Field && mod == Mod.Override) {
            mod = Mod.New;
          }
          members.Add(new Member { Name = name, Kind = kind, Mod = mod });
          if (kind == Kind.Method && random.Next(3) == 0 && mod != Mod.Override) {
            members.Add(new Member { Name = name, Kind = Kind.Method, Mod = mod == Mod.Virtual || mod == Mod.NewVirtual ? Mod.None : mod, Overload = "int p" });
          }
        }
        classes.Add(members);
      }

      var files = new List<(string, string)>();
      for (int c = 0; c < classCount; ++c) {
        var sb = new StringBuilder();
        sb.Append("namespace F { public class C").Append(c);
        if (parents[c] >= 0) {
          sb.Append(" : C").Append(parents[c]);
        }
        sb.Append(" {\n");
        foreach (var m in classes[c]) {
          sb.Append("  ").Append(Declare(m)).Append('\n');
        }
        sb.Append("} }\n");
        files.Add((sb.ToString(), $"C{c}.cs"));
      }

      var use = new StringBuilder("namespace F { public class Use { public void Go(");
      use.Append(string.Join(", ", Enumerable.Range(0, classCount).Select(c => $"C{c} c{c}"))).Append(") {\n");
      for (int c = 0; c < classCount; ++c) {
        var seen = new HashSet<string>();
        for (int p = c; p >= 0; p = parents[p]) {
          foreach (var m in classes[p]) {
            if (m.Mod == Mod.Private || m.Mod == Mod.Override || !seen.Add(m.Name + m.Overload)) {
              continue;
            }
            use.Append("    ").Append(UseOf(m, $"c{c}")).Append('\n');
          }
        }
      }
      use.Append("  } } }\n");
      files.Add((use.ToString(), "Use.cs"));
      return files.ToArray();
    }

    private static string UseOf(Member m, string v) {
      switch (m.Kind) {
        case Kind.Method: return $"{v}.{m.Name}({(m.Overload != null ? "1" : "")});";
        case Kind.Auto:
        case Kind.Prop: return $"{v}.{m.Name} = {v}.{m.Name} + 1;";
        case Kind.Field: return $"{v}.{m.Name} = {v}.{m.Name} + 1;";
        default: return $"{v}.{m.Name} += () => {{ }};";
      }
    }

    private static string Declare(Member m) {
      string mod = m.Mod switch {
        Mod.None => "public",
        Mod.New => "public new",
        Mod.Virtual => "public virtual",
        Mod.NewVirtual => "public new virtual",
        Mod.Override => "public override",
        Mod.Private => "private",
        _ => "public",
      };
      switch (m.Kind) {
        case Kind.Method: return $"{mod} void {m.Name}({m.Overload}) {{ }}";
        case Kind.Auto: return $"{mod} int {m.Name} {{ get; set; }}";
        case Kind.Prop: return $"{mod} int {m.Name} {{ get {{ return 1; }} set {{ }} }}";
        case Kind.Field: return $"{mod} int {m.Name};";
        case Kind.Event: return $"{mod} event System.Action {m.Name};";
        default: return $"{mod} event System.Action {m.Name} {{ add {{ }} remove {{ }} }}";
      }
    }
  }
}
