using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpLua {
  /// <summary>
  /// Which structs of the code are changed in place. In Lua a struct is a table, so a copy of it that is not made is the same struct under
  /// two names; the compiler copies where C# does, but not where the library or C# makes a copy by itself: the elements of a collection
  /// that is copied (ToArray, ToList, Clone, new List&lt;S&gt;(list), [.. list]), and the value an indexer, a property, a call or a foreach
  /// variable gives, which a method that changes it changes only the copy of. A struct that nothing changes after it is made (a readonly
  /// struct, or one with no assignment to its members outside its constructors and no method that sets them) cannot tell the two apart, so
  /// it is left as it is and its Lua is the same as without this analysis.
  /// A struct is changed in place by: an assignment, ++, -- or a deconstruction to one of its fields or settable properties; a field given by
  /// ref or out, or a ref to it; this = ..., in a method of its own. A struct that holds a changed struct (or a tuple that is changed) in a
  /// field or an auto-property is changed through it, at every level. The elements of a tuple are changed as a struct's are.
  /// </summary>
  internal sealed class StructMutationAnalysis {
    private sealed class Result {
      public readonly HashSet<ITypeSymbol> Types = new(SymbolEqualityComparer.Default);
      public bool Tuples;
    }

    private readonly LuaSyntaxGenerator generator_;
    private readonly Lazy<Result> changed_;
    private readonly ConcurrentDictionary<IMethodSymbol, bool> changesThis_ = new(SymbolEqualityComparer.Default);

    public StructMutationAnalysis(LuaSyntaxGenerator generator) {
      generator_ = generator;
      changed_ = new Lazy<Result>(FindChanged);
    }

    /// <summary>Whether the code changes a value of the struct type in place somewhere.</summary>
    public bool IsChanged(ITypeSymbol type) {
      return IsChanged(type, changed_.Value);
    }

    private static bool IsTuple(INamedTypeSymbol type) {
      return type.IsTupleType || type.OriginalDefinition.Name.StartsWith("ValueTuple", StringComparison.Ordinal) && type.ContainingNamespace?.Name == "System";
    }

    private static bool IsChanged(ITypeSymbol type, Result result) {
      if (type is INamedTypeSymbol { IsGenericType: true, OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) {
        type = nullable.TypeArguments[0];
      }
      if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named) {
        return false;
      }
      return IsTuple(named) ? result.Tuples : result.Types.Contains(named.OriginalDefinition);
    }

    // The expressions that a node changes in place: what an assignment, ++, a deconstruction, a ref or out argument and a ref reads give.
    private static IEnumerable<ExpressionSyntax> GetTargets(SyntaxNode node) {
      switch (node) {
        case AssignmentExpressionSyntax assignment:
          foreach (var target in Expand(assignment.Left)) {
            yield return target;
          }
          break;
        case PrefixUnaryExpressionSyntax prefix when prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
          yield return prefix.Operand;
          break;
        case PostfixUnaryExpressionSyntax postfix when postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
          yield return postfix.Operand;
          break;
        case ArgumentSyntax argument when argument.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword:
          yield return argument.Expression;
          break;
        case RefExpressionSyntax reference:
          yield return reference.Expression;
          break;
      }
    }

    private static IEnumerable<ExpressionSyntax> Expand(ExpressionSyntax target) {
      while (target is ParenthesizedExpressionSyntax parenthesized) {
        target = parenthesized.Expression;
      }
      if (target is TupleExpressionSyntax tuple) {
        foreach (var argument in tuple.Arguments) {
          foreach (var item in Expand(argument.Expression)) {
            yield return item;
          }
        }
      } else {
        yield return target;
      }
    }

    private static IdentifierNameSyntax GetName(ExpressionSyntax target) {
      while (target is ParenthesizedExpressionSyntax parenthesized) {
        target = parenthesized.Expression;
      }
      return target switch {
        IdentifierNameSyntax identifier => identifier,
        MemberAccessExpressionSyntax { Name: IdentifierNameSyntax identifier } => identifier,
        _ => null,
      };
    }

    private Result FindChanged() {
      var result = new Result();
      var names = new HashSet<string>();
      foreach (var type in generator_.GetSourceTypes()) {
        if (type.TypeKind != TypeKind.Struct || type.IsReadOnly || type.IsRefLikeType) {
          continue;
        }
        foreach (var member in type.GetMembers()) {
          if (member is IFieldSymbol { IsStatic: false, IsConst: false, IsReadOnly: false, IsImplicitlyDeclared: false } field) {
            names.Add(field.Name);
          } else if (member is IPropertySymbol { IsStatic: false, SetMethod: { IsInitOnly: false } } property) {
            names.Add(property.Name);
          }
        }
      }
      var trees = generator_.GetSyntaxTrees().ToList();
      // The elements of a tuple are Item1 to Item8 or the names the code gives them.
      for (int i = 1; i <= 8; ++i) {
        names.Add("Item" + i);
      }
      foreach (var tree in trees) {
        foreach (var node in tree.GetRoot().DescendantNodes()) {
          if (node is TupleElementSyntax { Identifier.ValueText: { Length: > 0 } element }) {
            names.Add(element);
          } else if (node is ArgumentSyntax { NameColon: { } colon, Parent: TupleExpressionSyntax }) {
            names.Add(colon.Name.Identifier.ValueText);
          }
        }
      }
      foreach (var tree in trees) {
        SemanticModel model = null;
        foreach (var node in tree.GetRoot().DescendantNodes()) {
          foreach (var target in GetTargets(node)) {
            // new S { X = 1 } makes a value: it changes none in place.
            if (node.Parent is InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or WithExpressionSyntax }) {
              continue;
            }
            model ??= generator_.GetSemanticModel(tree);
            if (target is ThisExpressionSyntax) {
              // this = new S(): the struct is set whole, in place.
              if (model.GetEnclosingSymbol(node.SpanStart)?.ContainingType is { TypeKind: TypeKind.Struct, IsReadOnly: false } whole) {
                result.Types.Add(whole.OriginalDefinition);
              }
              continue;
            }
            var name = GetName(target);
            if (name == null || !names.Contains(name.Identifier.ValueText)) {
              continue;
            }
            var symbol = model.GetSymbolInfo(name).Symbol;
            if (symbol is not (IFieldSymbol or IPropertySymbol) || symbol.IsStatic || symbol.ContainingType is not { TypeKind: TypeKind.Struct } owner) {
              continue;
            }
            if (IsTuple(owner)) {
              result.Tuples = true;
            } else if (!owner.IsReadOnly && !IsInConstructorOf(node, owner, model)) {
              result.Types.Add(owner.OriginalDefinition);
            }
          }
        }
      }
      // A struct that holds a changed struct is changed through it, at every level.
      bool grew;
      do {
        grew = false;
        foreach (var type in generator_.GetSourceTypes()) {
          if (type.TypeKind != TypeKind.Struct || type.IsReadOnly || type.IsRefLikeType || result.Types.Contains(type.OriginalDefinition)) {
            continue;
          }
          if (type.GetMembers().Any(member => member switch {
            IFieldSymbol { IsStatic: false, IsConst: false, IsReadOnly: false } field => IsChanged(field.Type, result),
            IPropertySymbol { IsStatic: false, SetMethod: { IsInitOnly: false } } property => IsChanged(property.Type, result),
            _ => false,
          })) {
            result.Types.Add(type.OriginalDefinition);
            grew = true;
          }
        }
      } while (grew);
      return result;
    }

    private static bool IsInConstructorOf(SyntaxNode node, INamedTypeSymbol owner, SemanticModel model) {
      var constructor = node.Ancestors().OfType<ConstructorDeclarationSyntax>().FirstOrDefault();
      return constructor != null && SymbolEqualityComparer.Default.Equals(model.GetDeclaredSymbol(constructor)?.ContainingType, owner);
    }

    /// <summary>Whether calling the method on a struct changes that struct (it sets a member of this, or calls a method of the struct that does).</summary>
    public bool ChangesThis(IMethodSymbol method) {
      method = method.OriginalDefinition;
      if (method.IsStatic || method.ContainingType is not { TypeKind: TypeKind.Struct, IsReadOnly: false } || method.IsReadOnly || !IsChanged(method.ContainingType)) {
        return false;
      }
      if (!changesThis_.TryGetValue(method, out var changes)) {
        changes = ComputeChangesThis(method, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));
        changesThis_.TryAdd(method, changes);
      }
      return changes;
    }

    private bool ComputeChangesThis(IMethodSymbol method, HashSet<IMethodSymbol> visited) {
      if (!visited.Add(method) || method.IsStatic || method.IsReadOnly || method.ContainingType is not { TypeKind: TypeKind.Struct, IsReadOnly: false } owner) {
        return false;
      }
      foreach (var reference in method.DeclaringSyntaxReferences) {
        var declaration = reference.GetSyntax();
        var model = generator_.GetSemanticModel(declaration.SyntaxTree);
        foreach (var node in declaration.DescendantNodes()) {
          foreach (var target in GetTargets(node)) {
            if (target is ThisExpressionSyntax || IsInsideThisMember(target, model, owner)) {
              return true;
            }
          }
          if (node is InvocationExpressionSyntax invocation) {
            var callee = invocation.Expression switch {
              IdentifierNameSyntax => model.GetSymbolInfo(invocation).Symbol as IMethodSymbol,
              MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } => model.GetSymbolInfo(invocation).Symbol as IMethodSymbol,
              _ => null,
            };
            if (callee != null && SymbolEqualityComparer.Default.Equals(callee.ContainingType.OriginalDefinition, owner.OriginalDefinition) && ComputeChangesThis(callee.OriginalDefinition, visited)) {
              return true;
            }
          }
        }
      }
      return false;
    }

    // x or this.x, where x is an instance field or property of the struct.
    private static bool IsThisMember(ExpressionSyntax expression, SemanticModel model, INamedTypeSymbol owner) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      IdentifierNameSyntax name = expression switch {
        IdentifierNameSyntax identifier => identifier,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax identifier } => identifier,
        _ => null,
      };
      if (name == null) {
        return false;
      }
      var member = model.GetSymbolInfo(name).Symbol;
      return member is IFieldSymbol or IPropertySymbol && !member.IsStatic && SymbolEqualityComparer.Default.Equals(member.ContainingType.OriginalDefinition, owner.OriginalDefinition);
    }

    // this.a, or this.a.b.c where a is a field of the struct: what is changed is this, or inside it.
    private static bool IsInsideThisMember(ExpressionSyntax expression, SemanticModel model, INamedTypeSymbol owner) {
      while (true) {
        if (IsThisMember(expression, model, owner)) {
          return true;
        }
        if (expression is MemberAccessExpressionSyntax access) {
          expression = access.Expression;
        } else {
          return false;
        }
      }
    }
  }
}
