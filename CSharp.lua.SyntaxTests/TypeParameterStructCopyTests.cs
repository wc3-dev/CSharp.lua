using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CSharpLua.SyntaxTests {
  /// <summary>
  /// A value of a type parameter that may be a struct (one not held to a class) is a copy where C# copies a struct: given
  /// to a method or a delegate, put in a local, returned. The Lua copied only a value whose type was known to be a struct,
  /// so a change made through the copy reached the original. It now copies such a value where it copies a struct, and the
  /// core copies it only when it is a struct, so an object is still shared. Each prints in Lua what it prints on .NET.
  /// </summary>
  [TestClass]
  public class TypeParameterStructCopyTests {
    private const string Members = @"
interface IBump {
  int Value { get; }
  void Bump();
}

struct Counter : IBump {
  public int N;
  public int Value => N;
  public void Bump() => N++;
}

sealed class Box : IBump {
  public int N;
  public int Value => N;
  public void Bump() => N++;
}

static class Generic {
  public static string InLambda<T>(T item) where T : IBump {
    Func<T, int> change = each => { each.Bump(); return each.Value; };
    var first = change(item);
    var second = change(item);
    return first + "" "" + second;
  }

  public static string LocalCopy<T>(T item) where T : IBump {
    T copy = item;
    copy.Bump();
    return item.Value + "" "" + copy.Value;
  }

  static int Inner<T>(T item) where T : IBump {
    item.Bump();
    return item.Value;
  }

  public static string PassedOn<T>(T item) where T : IBump {
    var first = Inner(item);
    var second = Inner(item);
    return first + "" "" + second;
  }

  public static T Returned<T>(T item) where T : IBump => item;

  public static string Stored<T>(T item) where T : IBump {
    var list = new List<T> { item };
    var held = list[0];
    held.Bump();
    return item.Value + "" "" + list[0].Value + "" "" + held.Value;
  }
}
";

    [TestMethod]
    public void TestAStructGivenAsATypeParameterIsCopied() {
      SameAsNet.Prints(@"
var counter = new Counter();
Console.WriteLine(Generic.InLambda(counter) + "" "" + counter.N);
Console.WriteLine(Generic.LocalCopy(new Counter()));
Console.WriteLine(Generic.PassedOn(counter) + "" "" + counter.N);
var back = Generic.Returned(counter);
back.Bump();
Console.WriteLine(back.N + "" "" + counter.N);
Console.WriteLine(Generic.Stored(new Counter()));", Members);
    }

    [TestMethod]
    public void TestAnObjectGivenAsATypeParameterIsShared() {
      SameAsNet.Prints(@"
var box = new Box();
Console.WriteLine(Generic.InLambda(box) + "" "" + box.N);
Console.WriteLine(Generic.LocalCopy(new Box()));
Console.WriteLine(Generic.PassedOn(box) + "" "" + box.N);
var back = Generic.Returned(box);
back.Bump();
Console.WriteLine(back.N + "" "" + box.N);
Console.WriteLine(Generic.Stored(new Box()));", Members);
    }

    // A struct held as an interface is a box, which a type parameter of the interface shares.
    [TestMethod]
    public void TestABoxedStructGivenAsATypeParameterIsShared() {
      SameAsNet.Prints(@"
IBump boxed = new Counter();
Console.WriteLine(Generic.PassedOn(boxed) + "" "" + boxed.Value);
object held = new Counter();
Console.WriteLine(Generic.InLambda((IBump)held) + "" "" + ((Counter)held).N);", Members);
    }
  }
}
