using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.Tests {
  /// <summary>
  /// What the compiler writes is a function of the sources and the order they are given in: not of the order the threads got
  /// to the files in, which these tests set one by one with LuaSyntaxGenerator.SettingInfo.TransformOrder.
  /// </summary>
  [TestClass]
  public class DeterministicNamesTests {
    private static void AssertSameInAnyTransformOrder(string name, (string Text, string Path)[] files) {
      var expected = NamingOrder.Compile(files);
      var failures = new List<string>();
      foreach (var order in NamingOrder.Orders(files.Length, 6)) {
        var actual = NamingOrder.Compile(files, order);
        var difference = NamingOrder.FirstDifference(expected, actual);
        if (difference != null) {
          failures.Add($"{string.Join(",", order)}: {difference}");
        }
      }
      Assert.AreEqual(0, failures.Count, $"{name} differs when the files are transformed in another order:\n" + string.Join("\n", failures));
    }

    [TestMethod]
    public void TestSequentialInOrderGivesTheSameAsNoOrder() {
      foreach (var (name, files) in NamingOrderSources.All()) {
        var identity = Enumerable.Range(0, files.Length).ToArray();
        Assert.IsNull(NamingOrder.FirstDifference(NamingOrder.Compile(files), NamingOrder.Compile(files, identity)), name);
      }
    }

    [TestMethod]
    public void TestHierarchy() => Run("Hierarchy");
    [TestMethod]
    public void TestNewVirtual() => Run("NewVirtual");
    [TestMethod]
    public void TestStatics() => Run("Statics");
    [TestMethod]
    public void TestPartial() => Run("Partial");
    [TestMethod]
    public void TestNested() => Run("Nested");
    [TestMethod]
    public void TestForcePublic() => Run("ForcePublic");
    [TestMethod]
    public void TestForcePublicGeneric() => Run("ForcePublicGeneric");
    [TestMethod]
    public void TestInnerFields() => Run("InnerFields");
    [TestMethod]
    public void TestMisc() => Run("Misc");

    [TestMethod]
    public void TestConcurrentTransformIsTheSameEveryTime() {
      var failures = new List<string>();
      foreach (var (name, files) in NamingOrderSources.All()) {
        var expected = NamingOrder.Compile(files);
        for (int i = 0; i < 12; ++i) {
          var difference = NamingOrder.FirstDifference(expected, NamingOrder.Compile(files, sequential: false));
          if (difference != null) {
            failures.Add($"{name} run {i}: {difference}");
          }
        }
      }
      Assert.AreEqual(0, failures.Count, "the concurrent transform differs from the sequential one:\n" + string.Join("\n", failures));
    }

    // Random hierarchies of same-named members (a fixed list of seeds, one of which, 14, needed the group of each member to be
    // looked at whichever was asked first).
    [TestMethod]
    public void TestRandomHierarchies() {
      var failures = new List<string>();
      foreach (int seed in new[] { 2, 5, 14, 31, 47, 70 }) {
        var files = NamingOrderFuzz.Build(seed);
        var expected = NamingOrder.Compile(files);
        foreach (var order in NamingOrder.Orders(files.Length, 0).Take(1).Concat(new[] { new[] { 3, 4, 0, 1, 2 }, new[] { 1, 4, 2, 0, 3 } })) {
          var difference = NamingOrder.FirstDifference(expected, NamingOrder.Compile(files, order));
          if (difference != null) {
            failures.Add($"seed {seed} order {string.Join(",", order)}: {difference}");
          }
        }
      }
      Assert.AreEqual(0, failures.Count, string.Join("\n", failures));
    }

    private static void Run(string name) {
      var files = NamingOrderSources.All().Single(i => i.Name == name).Files;
      AssertSameInAnyTransformOrder(name, files);
    }
  }
}
