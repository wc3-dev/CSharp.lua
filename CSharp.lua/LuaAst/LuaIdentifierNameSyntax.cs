/*
Copyright 2017 YANG Huan (sy.yanghuan@gmail.com).

Licensed under the Apache License, Version 2.0 (the "License";
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

  http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
*/

using System.Collections.Generic;

namespace CSharpLua.LuaAst {
  public class LuaIdentifierNameSyntax : LuaExpressionSyntax {
    public string ValueText { get; }

    internal string TextOfName() => this is LuaSymbolNameSyntax symbol ? symbol.Text : ValueText;

    public static readonly LuaIdentifierNameSyntax Empty = "";
    public static readonly LuaIdentifierNameSyntax Placeholder = "_";
    public static readonly LuaIdentifierNameSyntax One = 1.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
    public static readonly LuaIdentifierNameSyntax System = "System";
    public static readonly LuaIdentifierNameSyntax Namespace = "namespace";
    public static readonly LuaIdentifierNameSyntax Class = "class";
    public static readonly LuaIdentifierNameSyntax Struct = "struct";
    public static readonly LuaIdentifierNameSyntax Interface = "interface";
    public static readonly LuaIdentifierNameSyntax Enum = "enum";
    public static readonly LuaIdentifierNameSyntax Value = "value";
    public static readonly LuaIdentifierNameSyntax This = "this";
    public static readonly LuaIdentifierNameSyntax True = "true";
    public static readonly LuaIdentifierNameSyntax False = "false";
    public static readonly LuaIdentifierNameSyntax Throw = "System.throw";
    public static readonly LuaIdentifierNameSyntax Each = "System.each";
    public static readonly LuaIdentifierNameSyntax Dispose = "System.dispose";
    public static readonly LuaIdentifierNameSyntax DisposeOf = "System.disposeOf";
    public static readonly LuaIdentifierNameSyntax Object = "System.Object";
    public static readonly LuaIdentifierNameSyntax Array = "System.Array";
    public static readonly LuaIdentifierNameSyntax EmptyArray = "System.Array.Empty";
    public static readonly LuaIdentifierNameSyntax Apply = "System.apply";
    public static readonly LuaIdentifierNameSyntax StaticCtor = "static";
    public static readonly LuaIdentifierNameSyntax Init = "internal";
    public static readonly LuaIdentifierNameSyntax Ctor = "__ctor__";
    public static readonly LuaIdentifierNameSyntax Inherits = "base";
    public static readonly LuaIdentifierNameSyntax SystemDefault = "System.default";
    public static readonly LuaIdentifierNameSyntax Property = "System.property";
    public static readonly LuaIdentifierNameSyntax Event = "System.event";
    public static readonly LuaIdentifierNameSyntax SystemVoid = "System.Void";
    public static readonly LuaIdentifierNameSyntax Nil = "nil";
    public static readonly LuaIdentifierNameSyntax TypeOf = "System.typeof";
    public static readonly LuaIdentifierNameSyntax Continue = "continue";
    public static readonly LuaIdentifierNameSyntax StringChar = "string.char";
    public static readonly LuaIdentifierNameSyntax CharToString = "System.Char.ToString";
    public static readonly LuaIdentifierNameSyntax ToStr = "ToString";
    public static readonly LuaIdentifierNameSyntax SystemToString = "System.toString";
    public static readonly LuaIdentifierNameSyntax EnumToString = "EnumToString";
    public static readonly LuaIdentifierNameSyntax DelegateMake = "System.fn";
    public static readonly LuaIdentifierNameSyntax DelegateBind = "System.bind";
    public static readonly LuaIdentifierNameSyntax DelegateCombine = "System.DelegateCombine";
    public static readonly LuaIdentifierNameSyntax DelegateRemove = "System.DelegateRemove";
    public static readonly LuaIdentifierNameSyntax IntegerDiv = "System.div";
    public static readonly LuaIdentifierNameSyntax Mod = "System.mod";
    public static readonly LuaIdentifierNameSyntax ModFloat = "System.modf";
    public static readonly LuaIdentifierNameSyntax BitNot = "System.bnot";
    public static readonly LuaIdentifierNameSyntax BitAnd = "System.band";
    public static readonly LuaIdentifierNameSyntax BitOr = "System.bor";
    public static readonly LuaIdentifierNameSyntax BitXor = "System.xor";
    public static readonly LuaIdentifierNameSyntax ShiftRight = "System.sr";
    public static readonly LuaIdentifierNameSyntax ShiftRightArithmetic = "System.sar";
    public static readonly LuaIdentifierNameSyntax ShiftRightLogical = "System.srl";
    public static readonly LuaIdentifierNameSyntax ShiftLeft = "System.sl";
    public static readonly LuaIdentifierNameSyntax Try = "System.try";
    public static readonly LuaIdentifierNameSyntax CatchFilter = "System.when";
    public static readonly LuaIdentifierNameSyntax Is = "System.is";
    public static readonly LuaIdentifierNameSyntax As = "System.as";
    public static readonly LuaIdentifierNameSyntax Cast = "System.cast";
    public static readonly LuaIdentifierNameSyntax Using = "System.using";
    public static readonly LuaIdentifierNameSyntax UsingX = "System.usingX";
    public static readonly LuaIdentifierNameSyntax Linq = "Linq";
    public static readonly LuaIdentifierNameSyntax SystemLinqEnumerable = "System.Linq.Enumerable";
    public static readonly LuaIdentifierNameSyntax Delegate = "System.Delegate";
    public static readonly LuaIdentifierNameSyntax Import = "System.import";
    public static readonly LuaIdentifierNameSyntax Global = "out";
    public static readonly LuaIdentifierNameSyntax Metadata = "__metadata__";
    public static readonly LuaIdentifierNameSyntax Fields = "fields";
    public static readonly LuaIdentifierNameSyntax Properties = "properties";
    public static readonly LuaIdentifierNameSyntax Events = "events";
    public static readonly LuaIdentifierNameSyntax Methods = "methods";
    public static readonly LuaIdentifierNameSyntax Clone = "__clone__";
    public static readonly LuaIdentifierNameSyntax NullableClone = "System.Nullable.clone";
    public static readonly LuaIdentifierNameSyntax CopyThis = "__copy__";
    public static readonly LuaIdentifierNameSyntax RecordMembers = "__members__";
    public static readonly LuaIdentifierNameSyntax RecordMemberNames = "__memberNames__";
    public static readonly LuaIdentifierNameSyntax RecordMemberKinds = "__memberKinds__";
    public static readonly LuaIdentifierNameSyntax GenericImports = "__imports__";
    public static readonly LuaIdentifierNameSyntax DateTime = "System.DateTime";
    public static readonly LuaIdentifierNameSyntax TimeSpan = "System.TimeSpan";
    public static readonly LuaIdentifierNameSyntax AnonymousType = "System.AnonymousType";
    public static readonly LuaIdentifierNameSyntax New = "new";
    public static readonly LuaIdentifierNameSyntax SystemNew = "System.new";
    public static readonly LuaIdentifierNameSyntax StackAlloc = "System.stackalloc";
    public static readonly LuaIdentifierNameSyntax GenericT = "__genericT__";
    public static readonly LuaIdentifierNameSyntax Base = "base";
    public static readonly LuaIdentifierNameSyntax SystemBase = "System.base";
    public static readonly LuaIdentifierNameSyntax Tuple = "System.Tuple";
    public static readonly LuaIdentifierNameSyntax RecordType = "System.RecordType";
    public static readonly LuaIdentifierNameSyntax RecordValueType = "System.RecordValueType";
    public static readonly LuaIdentifierNameSyntax Deconstruct = "Deconstruct";
    public static readonly LuaIdentifierNameSyntax NullableType = "System.Nullable";
    public static readonly LuaIdentifierNameSyntax Range = "System.Range";
    public static readonly LuaIdentifierNameSyntax Index = "System.Index";
    public static readonly LuaIdentifierNameSyntax IndexGetOffset = "System.Index.GetOffset";
    public static readonly LuaIdentifierNameSyntax __GC = "__gc";
    public static readonly LuaIdentifierNameSyntax __ToString = "__tostring";
    public static readonly LuaIdentifierNameSyntax Await = "await";
    public static readonly LuaIdentifierNameSyntax AwaitAnything = "Await";
    public static readonly LuaIdentifierNameSyntax Async = "async";
    public static readonly LuaIdentifierNameSyntax AsyncEach = "System.asynceach";
    public static readonly LuaIdentifierNameSyntax MoreManyLocalVarTempTable = "const";
    public static readonly LuaIdentifierNameSyntax InterfaceDefaultMethodVar = "extern";
    public static readonly LuaIdentifierNameSyntax SystemInit = "System.init";
    public static readonly LuaIdentifierNameSyntax InlineReturnLabel = "out";

    #region QueryExpression
    public static readonly LuaIdentifierNameSyntax LinqCast = "Linq.Cast";
    public static readonly LuaIdentifierNameSyntax LinqWhere = "Linq.Where";
    public static readonly LuaIdentifierNameSyntax LinqSelect = "Linq.Select";
    public static readonly LuaIdentifierNameSyntax LinqSelectMany = "Linq.SelectMany";
    public static readonly LuaIdentifierNameSyntax LinqOrderBy = "Linq.OrderBy";
    public static readonly LuaIdentifierNameSyntax LinqOrderByDescending = "Linq.OrderByDescending";
    public static readonly LuaIdentifierNameSyntax LinqThenBy = "Linq.ThenBy";
    public static readonly LuaIdentifierNameSyntax LinqThenByDescending = "Linq.ThenByDescending";
    public static readonly LuaIdentifierNameSyntax LinqGroupBy = "Linq.GroupBy";
    public static readonly LuaIdentifierNameSyntax LinqJoin = "Linq.Join";
    public static readonly LuaIdentifierNameSyntax LinqGroupJoin = "Linq.GroupJoin";
    #endregion

    protected LuaIdentifierNameSyntax(string valueText) {
      ValueText = valueText;
    }

    public static implicit operator LuaIdentifierNameSyntax(string valueText) {
      return new(valueText);
    }

    internal override void Render(LuaRenderer renderer) {
      renderer.Render(this);
    }

    internal LuaStringLiteralExpressionSyntax ToStringLiteral() => new(this);
  }

  public sealed class LuaPropertyOrEventIdentifierNameSyntax : LuaIdentifierNameSyntax {
    public bool IsGetOrAdd { get; set; }
    public bool IsProperty { get; }
    public LuaIdentifierNameSyntax Name { get; }

    public LuaPropertyOrEventIdentifierNameSyntax(bool isProperty, LuaIdentifierNameSyntax name) : this(isProperty, true, name) {
    }

    public LuaPropertyOrEventIdentifierNameSyntax(bool isProperty, bool isGetOrAdd, LuaIdentifierNameSyntax name) : base(string.Empty) {
      IsProperty = isProperty;
      IsGetOrAdd = isGetOrAdd;
      Name = name;
    }

    public string PrefixToken {
      get {
        if (IsProperty) {
          return IsGetOrAdd ? Tokens.Get : Tokens.Set;
        }

        return IsGetOrAdd ? Tokens.Add : Tokens.Remove;
      }
    }

    public LuaPropertyOrEventIdentifierNameSyntax GetClone() {
      return new(IsProperty, Name) { IsGetOrAdd = IsGetOrAdd };
    }

    internal override void Render(LuaRenderer renderer) {
      renderer.Render(this);
    }
  }

  public sealed class LuaSymbolNameSyntax : LuaIdentifierNameSyntax {
    public LuaExpressionSyntax NameExpression { get; private set; }

    /// <summary>The name the symbol is written with now (its own ValueText is empty).</summary>
    public string Text => NameExpression is LuaIdentifierNameSyntax inner ? inner.TextOfName() : NameExpression.ToString();

    public LuaSymbolNameSyntax(LuaExpressionSyntax identifierName) : base("") {
      NameExpression = identifierName;
    }

    public void Update(string newName) {
      NameExpression = newName;
    }

    internal override void Render(LuaRenderer renderer) {
      NameExpression.Render(renderer);
    }
  }

  /// <summary>The text of an anonymous object's shape ("X,end1=end,C:c"): written when the file is, as the keys' names are settled by then.</summary>
  public sealed class LuaAnonymousShapeNameSyntax : LuaIdentifierNameSyntax {
    private readonly List<(LuaIdentifierNameSyntax Key, string Name, string Kind)> parts_ = new();

    public LuaAnonymousShapeNameSyntax() : base("") {
    }

    public void Add(LuaIdentifierNameSyntax key, string name, string kind) {
      parts_.Add((key, name, kind));
    }

    internal override void Render(LuaRenderer renderer) {
      var text = new System.Text.StringBuilder();
      foreach (var (key, name, kind) in parts_) {
        if (text.Length > 0) {
          text.Append(',');
        }
        var keyText = key.TextOfName();
        text.Append(keyText);
        if (name != keyText) {
          text.Append('=').Append(name);
        }
        text.Append(kind);
      }
      renderer.Render((LuaIdentifierNameSyntax)text.ToString());
    }
  }

  public sealed class LuaImportNameSyntax : LuaIdentifierNameSyntax {
    public string TypeName { get; }

    public LuaImportNameSyntax(string shorName, string name) : base(shorName) {
      TypeName = name;
    }
  }
}
