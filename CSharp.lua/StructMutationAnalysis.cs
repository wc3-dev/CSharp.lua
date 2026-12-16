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
  /// </summary>
  internal sealed class StructMutationAnalysis {
    private readonly LuaSyntaxGenerator generator_;
    private readonly Lazy<HashSet<ITypeSymbol>> changed_;
    private readonly ConcurrentDictionary<IMethodSymbol, bool> changesThis_ = new(SymbolEqualityComparer.Default);

    public StructMutationAnalysis(LuaSyntaxGenerator generator) {
      generator_ = generator;
      changed_ = new Lazy<HashSet<ITypeSymbol>>(FindChanged);
    }

    /// <summary>Whether the code changes a value of the struct type in place somewhere.</summary>
    public bool IsChanged(ITypeSymbol type) {
      if (type is INamedTypeSymbol { IsGenericType: true, OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) {
        type = nullable.TypeArguments[0];
      }
      return type is INamedTypeSymbol { TypeKind: TypeKind.Struct } named && changed_.Value.Contains(named.OriginalDefinition);
    }

    private HashSet<ITypeSymbol> FindChanged() {
      var result = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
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
      if (names.Count == 0) {
        return result;
      }
      foreach (var tree in generator_.GetSyntaxTrees()) {
        SemanticModel model = null;
        foreach (var node in tree.GetRoot().DescendantNodes()) {
          ExpressionSyntax target;
          switch (node) {
            case AssignmentExpressionSyntax assignment:
              target = assignment.Left;
              break;
            case PrefixUnaryExpressionSyntax prefix when prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
              target = prefix.Operand;
              break;
            case PostfixUnaryExpressionSyntax postfix when postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
              target = postfix.Operand;
              break;
            default:
              continue;
          }
          while (target is ParenthesizedExpressionSyntax parenthesized) {
            target = parenthesized.Expression;
          }
          var name = target switch {
            IdentifierNameSyntax identifier => identifier,
            MemberAccessExpressionSyntax { Name: IdentifierNameSyntax identifier } => identifier,
            _ => null,
          };
          if (name == null || !names.Contains(name.Identifier.ValueText)) {
            continue;
          }
          // new S { X = 1 } makes a value: it changes none in place.
          if (node.Parent is InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or WithExpressionSyntax }) {
            continue;
          }
          model ??= generator_.GetSemanticModel(tree);
          var symbol = model.GetSymbolInfo(name).Symbol;
          if (symbol is IFieldSymbol or IPropertySymbol && !symbol.IsStatic && symbol.ContainingType is { TypeKind: TypeKind.Struct, IsReadOnly: false } owner
            && !IsInConstructorOf(node, owner, model)) {
            result.Add(owner.OriginalDefinition);
          }
        }
      }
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
          ExpressionSyntax target = node switch {
            AssignmentExpressionSyntax assignment => assignment.Left,
            PrefixUnaryExpressionSyntax prefix when prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression => prefix.Operand,
            PostfixUnaryExpressionSyntax postfix when postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression => postfix.Operand,
            _ => null,
          };
          if (target != null && IsThisMember(target, model, owner, out _)) {
            return true;
          }
          if (target is ThisExpressionSyntax) {
            return true;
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
    private static bool IsThisMember(ExpressionSyntax expression, SemanticModel model, INamedTypeSymbol owner, out ISymbol member) {
      member = null;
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
      member = model.GetSymbolInfo(name).Symbol;
      return member is IFieldSymbol or IPropertySymbol && !member.IsStatic && SymbolEqualityComparer.Default.Equals(member.ContainingType.OriginalDefinition, owner.OriginalDefinition);
    }
  }
}
