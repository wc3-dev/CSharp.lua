/*
Copyright 2017 YANG Huan (sy.yanghuan@gmail.com).

Licensed under the Apache License, Version 2.0 (the "License");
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
using System.Linq;

using CSharpLua.LuaAst;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpLua {
  public sealed partial class LuaSyntaxNodeTransform {
    // The targets of ++, -- and compound assignments whose receiver or index was put in a local, kept for what reads the target
    // again (the value of an assignment used as one, a chain a = b = c), so that the receiver and the index are not evaluated again.
    private readonly Dictionary<ExpressionSyntax, LuaExpressionSyntax> stableTargets_ = new();

    // The locals made for a receiver or an index, which need no local of their own where ++ and -- keep the receiver.
    private readonly HashSet<LuaIdentifierNameSyntax> targetTemps_ = new();

    // Whether the Lua expression can be written twice, once to read and once to write, and mean the same both times: a name,
    // a literal, a field of one, arithmetic on them. A call, a getter, an element read and the like are not.
    private static bool IsRepeatable(LuaExpressionSyntax expression) {
      switch (expression) {
        case LuaPropertyOrEventIdentifierNameSyntax:
          return false;
        case LuaIdentifierNameSyntax:
        case LuaLiteralExpressionSyntax:
          return true;
        case LuaMemberAccessExpressionSyntax memberAccess:
          return !memberAccess.IsObjectColon && memberAccess.Name is LuaIdentifierNameSyntax and not LuaPropertyOrEventIdentifierNameSyntax && IsRepeatable(memberAccess.Expression);
        case LuaParenthesizedExpressionSyntax parenthesized:
          return IsRepeatable(parenthesized.Expression);
        case LuaPrefixUnaryExpressionSyntax prefixUnary:
          return IsRepeatable(prefixUnary.Operand);
        case LuaBinaryExpressionSyntax binary:
          return IsRepeatable(binary.Left) && IsRepeatable(binary.Right);
        case LuaTableIndexAccessExpressionSyntax tableIndex:
          return IsRepeatable(tableIndex.Expression) && IsRepeatable(tableIndex.Index);
        default:
          return false;
      }
    }

    // The receiver and the indexes of a target as written in C#, in the order the Lua has them, or null when the Lua may order
    // them otherwise (named arguments, defaults).
    private static IReadOnlyList<ExpressionSyntax> GetTargetNodes(ExpressionSyntax node) {
      switch (node) {
        case ElementAccessExpressionSyntax elementAccess when elementAccess.ArgumentList.Arguments.All(i => i.NameColon == null): {
          var nodes = new List<ExpressionSyntax> { elementAccess.Expression };
          nodes.AddRange(elementAccess.ArgumentList.Arguments.Select(i => i.Expression));
          return nodes;
        }
        case MemberAccessExpressionSyntax memberAccess:
          return new[] { memberAccess.Expression };
        default:
          return null;
      }
    }

    // Whether the C# expression can be evaluated twice with the same result and no effect: names, constants, fields, auto-
    // properties, and reads of an array, a string, a List or a Dictionary, with arithmetic on them. A call, a getter that is
    // not an auto-property, an object creation, an assignment, ++ and the like are not.
    private bool IsRepeatableNode(ExpressionSyntax node) {
      switch (node) {
        case ParenthesizedExpressionSyntax parenthesized:
          return IsRepeatableNode(parenthesized.Expression);
        case LiteralExpressionSyntax:
        case ThisExpressionSyntax:
        case BaseExpressionSyntax:
        case DefaultExpressionSyntax:
        case TypeOfExpressionSyntax:
          return true;
        case IdentifierNameSyntax:
          return IsRepeatableSymbol(semanticModel_.GetSymbolInfo(node).Symbol);
        case MemberAccessExpressionSyntax memberAccess: {
          var symbol = semanticModel_.GetSymbolInfo(memberAccess).Symbol;
          return IsRepeatableSymbol(symbol) && (symbol is ITypeSymbol or INamespaceSymbol || symbol.IsStatic && semanticModel_.GetSymbolInfo(memberAccess.Expression).Symbol is ITypeSymbol or INamespaceSymbol || IsRepeatableNode(memberAccess.Expression));
        }
        case ElementAccessExpressionSyntax elementAccess: {
          var type = semanticModel_.GetTypeInfo(elementAccess.Expression).Type;
          return IsPureIndexedType(type) && IsRepeatableNode(elementAccess.Expression) && elementAccess.ArgumentList.Arguments.All(i => IsRepeatableNode(i.Expression));
        }
        case PrefixUnaryExpressionSyntax prefix:
          return prefix.Kind() is SyntaxKind.UnaryMinusExpression or SyntaxKind.UnaryPlusExpression or SyntaxKind.LogicalNotExpression or SyntaxKind.BitwiseNotExpression && IsRepeatableNode(prefix.Operand);
        case BinaryExpressionSyntax binary:
          return semanticModel_.GetSymbolInfo(binary).Symbol is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator } && IsRepeatableNode(binary.Left) && IsRepeatableNode(binary.Right);
        case CastExpressionSyntax cast:
          return semanticModel_.GetSymbolInfo(cast).Symbol is not IMethodSymbol && IsRepeatableNode(cast.Expression);
        default:
          return false;
      }
    }

    private bool IsRepeatableSymbol(ISymbol symbol) {
      switch (symbol) {
        case ILocalSymbol or IParameterSymbol or IFieldSymbol or ITypeSymbol or INamespaceSymbol:
          return true;
        case IPropertySymbol property:
          // An auto-property that nothing can override reads its field, as the generator reads it.
          return !property.IsOverridable() && !property.IsAbstract && !property.IsExtern && property.ContainingType.TypeKind != TypeKind.Interface
            && generator_.IsAutoProperty(property);
        default:
          return false;
      }
    }

    private static bool IsPureIndexedType(ITypeSymbol type) {
      return type switch {
        IArrayTypeSymbol => true,
        { SpecialType: SpecialType.System_String } => true,
        INamedTypeSymbol { Name: "List" or "Dictionary", ContainingNamespace: { Name: "Generic", ContainingNamespace: { Name: "Collections", ContainingNamespace: { Name: "System" } } } } => true,
        _ => false,
      };
    }

    // A name that no call can change from behind: this, a parameter or local that is not named by a later part.
    private static bool IsFixedName(LuaExpressionSyntax expression) {
      return expression is LuaIdentifierNameSyntax and not LuaPropertyOrEventIdentifierNameSyntax || expression is LuaLiteralExpressionSyntax;
    }

    // A lambda, an anonymous method or a local function in an expression runs when it is called, not with the expression.
    private static bool RunsWithTheExpression(SyntaxNode node) {
      return node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
    }

    // Whether the right side of a compound assignment changes a variable that the receiver or an index of the left side reads:
    // a[i] += i++ takes the index before the right side runs.
    private bool IsTargetWrittenByRight(ExpressionSyntax leftNode, ExpressionSyntax rightNode) {
      if (rightNode == null) {
        return false;
      }

      HashSet<ISymbol> written = null;
      foreach (var node in rightNode.DescendantNodesAndSelf(RunsWithTheExpression)) {
        ExpressionSyntax target = node switch {
          AssignmentExpressionSyntax assignment when assignment.Parent is not InitializerExpressionSyntax => assignment.Left,
          PrefixUnaryExpressionSyntax prefix when prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression => prefix.Operand,
          PostfixUnaryExpressionSyntax postfix when postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression => postfix.Operand,
          ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) => argument.Expression,
          _ => null,
        };
        if (target != null && semanticModel_.GetSymbolInfo(target).Symbol is { } symbol) {
          (written ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default)).Add(symbol);
        }
      }

      return written != null && leftNode.DescendantNodesAndSelf().Any(i => i is IdentifierNameSyntax && semanticModel_.GetSymbolInfo(i).Symbol is { } symbol && written.Contains(symbol));
    }

    // Puts into locals, in order, the parts of a target that cannot be written twice. Those before the last of them go too,
    // unless they are names no call can change, so that all are taken left to right before the right side. With
    // rightWrites, every part that is not a literal or this goes, as the right side changes a variable one of them reads.
    // Returns null when all stay as they are.
    private LuaExpressionSyntax[] HoistTargetParts(IReadOnlyList<LuaExpressionSyntax> parts, bool rightWrites, IReadOnlyList<ExpressionSyntax> nodes) {
      int last = -1;
      for (int i = 0; i < parts.Count; ++i) {
        if (!IsRepeatable(parts[i]) && !(nodes != null && nodes.Count == parts.Count && IsRepeatableNode(nodes[i]))) {
          last = i;
        }
      }

      LuaExpressionSyntax[] result = null;
      for (int i = 0; i < parts.Count; ++i) {
        var part = parts[i];
        bool hoist;
        if (part is LuaLiteralExpressionSyntax || part == LuaIdentifierNameSyntax.This) {
          hoist = false;
        } else if (rightWrites) {
          hoist = true;
        } else if (i <= last) {
          hoist = !IsFixedName(part);
        } else {
          hoist = false;
        }

        if (hoist) {
          var temp = GetTempIdentifier();
          CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp, part));
          targetTemps_.Add(temp);
          result ??= parts.ToArray();
          result[i] = temp;
        }
      }
      return result;
    }

    // The target of ++, -- or a compound assignment with its receiver and its indexes in locals where they cannot be
    // written twice. The target is read and written, so it is written twice, and C# evaluates each of them once.
    private LuaExpressionSyntax StabilizeTarget(LuaExpressionSyntax target, bool rightWrites, IReadOnlyList<ExpressionSyntax> nodes, out bool changed) {
      changed = false;
      switch (target) {
        case LuaPropertyAdapterExpressionSyntax adapter: {
          var parts = new List<LuaExpressionSyntax>();
          if (adapter.Expression != null) {
            parts.Add(adapter.Expression);
          }
          parts.AddRange(adapter.ArgumentList.Arguments);
          var hoisted = HoistTargetParts(parts, rightWrites, nodes);
          if (hoisted != null) {
            int index = 0;
            if (adapter.Expression != null) {
              adapter.Update(hoisted[index++]);
            }
            for (int i = 0; i < adapter.ArgumentList.Arguments.Count; ++i) {
              adapter.ArgumentList.Arguments[i] = hoisted[index++];
            }
            changed = true;
          }
          return adapter;
        }
        case LuaMemberAccessExpressionSyntax memberAccess: {
          var hoisted = HoistTargetParts(new[] { memberAccess.Expression }, rightWrites, nodes);
          if (hoisted != null) {
            memberAccess.UpdateExpression(hoisted[0]);
            changed = true;
          }
          return memberAccess;
        }
        case LuaTableIndexAccessExpressionSyntax tableIndex: {
          var hoisted = HoistTargetParts(new[] { tableIndex.Expression, tableIndex.Index }, rightWrites, null);
          if (hoisted != null) {
            changed = true;
            return new LuaTableIndexAccessExpressionSyntax(hoisted[0], hoisted[1]);
          }
          return tableIndex;
        }
        default:
          return target;
      }
    }

    // The Lua of a target that was made stable, as a copy: an adapter is changed into its getter or setter.
    private static LuaExpressionSyntax CloneTarget(LuaExpressionSyntax target) {
      return target is LuaPropertyAdapterExpressionSyntax adapter ? adapter.GetClone() : target;
    }

    /// <param name="right">The right side of the assignment, which may change what the target reads.</param>
    /// <param name="convert">Whether the target is visited with its conversion, as the left of a compound assignment is.</param>
    /// <param name="always">Whether the Lua of the target is kept for what reads it again, whether or not anything was put in a local.</param>
    private LuaExpressionSyntax VisitTarget(ExpressionSyntax node, ExpressionSyntax right, bool convert = true, bool always = false) {
      if (stableTargets_.TryGetValue(node, out var known)) {
        return CloneTarget(known);
      }

      // (x)++ and (x) += 1 write x.
      var visited = node;
      while (visited is ParenthesizedExpressionSyntax parenthesized) {
        visited = parenthesized.Expression;
      }
      var target = convert ? VisitExpression(visited) : visited.AcceptExpression(this);
      target = StabilizeTarget(target, IsTargetWrittenByRight(node, right), GetTargetNodes(visited), out bool changed);
      if (changed || always) {
        stableTargets_[node] = CloneTarget(target);
      }
      return target;
    }

    // A compound assignment reads its target before it runs the right side. When the right side changes something and puts
    // statements before the assignment (d[k] += d[k]++), the value is read into a local ahead of them. The local's name is
    // taken before the right side is visited, as what that puts in locals gives its names back as it goes.
    private (LuaIdentifierNameSyntax Temp, int Index)? BeginReadBeforeRight(LuaExpressionSyntax target, ExpressionSyntax rightNode) {
      if (target is not (LuaPropertyAdapterExpressionSyntax { IsProperty: true } or LuaMemberAccessExpressionSyntax or LuaTableIndexAccessExpressionSyntax or LuaIdentifierNameSyntax and not LuaPropertyOrEventIdentifierNameSyntax) || !HasWrite(rightNode)) {
        return null;
      }

      int index = CurFunction.TempCount;
      return (GetTempIdentifier(), index);
    }

    /// <returns>The local that holds the value read, or null when the expression reads it in time.</returns>
    private LuaExpressionSyntax EndReadBeforeRight((LuaIdentifierNameSyntax Temp, int Index)? pending, LuaExpressionSyntax target, int statementCount) {
      if (pending == null) {
        return null;
      }

      if (CurBlock.Statements.Count == statementCount) {
        if (CurFunction.TempCount == pending.Value.Index + 1) {
          PopTempCount(1);
        }
        return null;
      }

      var read = target is LuaPropertyAdapterExpressionSyntax adapter ? adapter.GetClone() : target;
      CurBlock.Statements.Insert(statementCount, new LuaLocalVariableDeclaratorSyntax(pending.Value.Temp, read));
      return pending.Value.Temp;
    }

    // Whether the expression changes a variable, a field or an element, not counting what an object initializer sets in a new object.
    private static bool HasWrite(ExpressionSyntax node) {
      return node.DescendantNodesAndSelf(RunsWithTheExpression).Any(i => i switch {
        AssignmentExpressionSyntax assignment => assignment.Parent is not InitializerExpressionSyntax,
        PrefixUnaryExpressionSyntax prefix => prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression,
        PostfixUnaryExpressionSyntax postfix => postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression,
        // out _ and out var x write nothing that was there.
        ArgumentSyntax argument => argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
          || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && argument.Expression is not DeclarationExpressionSyntax and not IdentifierNameSyntax { Identifier.ValueText: "_" },
        _ => false,
      });
    }

    private bool IsTargetTemp(LuaExpressionSyntax expression) {
      return expression is LuaIdentifierNameSyntax identifier && targetTemps_.Contains(identifier);
    }
  }
}
