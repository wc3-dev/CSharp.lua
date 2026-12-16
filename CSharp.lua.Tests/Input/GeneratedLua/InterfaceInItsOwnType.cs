using System;
class Door : Door.IOpen {
  public interface IOpen { string Open(); }
  public string Open() { return "open"; }
  public class Handle : IOpen { public string Open() { return "handle"; } }
}
class Gate : Gate.ILock, Gate.IShut {
  public interface ILock { string Lock(); }
  public interface IShut : ILock { string Shut(); }
  public string Lock() { return "lock"; }
  public string Shut() { return "shut"; }
}
class Box<T> : Box<T>.IPut {
  public interface IPut { string Put(); }
  public string Put() { return "put"; }
}
struct Pt : Pt.IMove { public interface IMove { string Move(); } public string Move() { return "move"; } }
class Prog2 {
  public string All() { Door.IOpen d = new Door(); Door.IOpen h = new Door.Handle(); Gate g = new Gate(); Box<int>.IPut b = new Box<int>(); Pt.IMove p = new Pt();
    return d.Open() + "|" + h.Open() + "|" + g.Lock() + g.Shut() + "|" + b.Put() + "|" + p.Move(); }
}
class Program { public static void Main() { Console.WriteLine(new Prog2().All().Replace("|", "\n")); } }
