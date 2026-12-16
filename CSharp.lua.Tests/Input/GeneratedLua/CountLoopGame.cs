using System;
using System.Collections.Generic;
[AttributeUsage(AttributeTargets.Method)]
class ChangesStateAttribute : Attribute { }
class Unit { public string Name; public Unit(string name) { Name = name; } }
static class Natives {
  /// @CSharpLua.Template = "KillUnit({0})"
  [ChangesState] public static extern void KillUnit(Unit u);
  /// @CSharpLua.Template = "KillUnit({0})"
  [ChangesState] public static extern void UnitDamageTarget(Unit u);
  /// @CSharpLua.Template = "OnDeath({0})"
  [ChangesState] public static extern void OnDeath(Action<Unit> handler);
  /// @CSharpLua.Template = "GetName({0})"
  public static extern string GetUnitName(Unit u);
  /// @CSharpLua.Template = "Condition({0})"
  public static extern object Condition(Func<bool> f);
  /// @CSharpLua.Template = "TriggerAddCondition({0})"
  [ChangesState] public static extern void TriggerAddCondition(object condition);
}
class Wrapper {
  public void Kill(Unit u) { Natives.KillUnit(u); }
  public void Two(Unit u) { Kill(u); }
}
class Prog2 {
  readonly List<Unit> units = new List<Unit>();
  readonly Wrapper wrapper = new Wrapper();
  public Prog2() { Natives.OnDeath(u => units.Remove(u)); }
  void Fill() { units.Clear(); foreach (var n in new[] { "a", "b", "c", "d" }) units.Add(new Unit(n)); }
  public int G1() { Fill(); var visits = 0; for (var i = 0; i < units.Count; i++) { visits++; Natives.KillUnit(units[i]); } return visits; }
  public int G2() { Fill(); var visits = 0; for (var i = 0; i < units.Count; i++) { visits++; wrapper.Kill(units[i]); } return visits; }
  public int G3() { Fill(); var visits = 0; for (var i = 0; i < units.Count; i++) { visits++; wrapper.Two(units[i]); } return visits; }
  public int G4() { Fill(); var visits = 0; for (var i = 0; i < units.Count; i++) { visits++; Natives.UnitDamageTarget(units[i]); } return visits; }
  public string G5() { Fill(); var names = ""; for (var i = 0; i < units.Count; i++) { names += Natives.GetUnitName(units[i]); } return names; }
  public int G6() { Fill(); var local = new List<Unit>(units); var visits = 0; for (var i = 0; i < local.Count; i++) { visits++; Natives.KillUnit(local[i]); } return visits; }
  public string All() { return G1() + " " + G2() + " " + G3() + " " + G4() + " " + G5() + " " + G6(); }
}
class Prog3 {
  readonly List<Unit> units = new List<Unit>();
  public Prog3() { Natives.TriggerAddCondition(Natives.Condition(() => { units.RemoveAt(units.Count - 1); return true; })); }
  public int H1() { units.Clear(); foreach (var n in new[] { "a", "b", "c", "d" }) units.Add(new Unit(n)); var visits = 0; for (var i = 0; i < units.Count; i++) { visits++; Natives.KillUnit(units[i]); } return visits; }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All() + " " + new Prog3().H1()); } }
