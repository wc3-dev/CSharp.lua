using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpLua {
  /// <summary>
  /// Whether the body of a for loop bounded by the Count of a collection can change the size of that collection, which a
  /// numeric Lua for would not see (it reads its bound once, C# reads it on every pass).
  /// <para>
  /// A collection is known by how it is held. A local of the loop's method that is made there and given away to nothing
  /// (it may be returned; it is not passed on, stored or put in another variable), and a field or an auto-property that
  /// is only ever set to a collection made new and given away to nothing, hold a collection that nothing else can reach:
  /// it is changed only by the calls on that local, field or property. Any other collection (a parameter, a local that is
  /// given away, a member that is) is changed by a call on any collection of the same type arguments that is not itself
  /// held that way.
  /// </para>
  /// <para>
  /// The body is searched through what it calls: the methods and constructors of the code, the properties and indexers with
  /// bodies, operators, every override and every implementation of an interface method (all of them in the code), a method
  /// group or lambda it passes on, and for a call of a delegate every lambda and method group of the code that is made into
  /// a delegate of that type.
  /// </para>
  /// <para>
  /// Not followed: what the libraries call of the code on their own (a comparer, Equals or ToString, a Dispose of a using),
  /// and the code of another assembly a call goes to, except that a call of its methods with a collection in the
  /// arguments counts as a change of that collection.
  /// </para>
  /// </summary>
  internal sealed class CollectionResizeAnalysis {
    private static readonly HashSet<string> sizeChangingMethods_ = new() {
      "Add", "AddRange", "AddFirst", "AddLast", "Insert", "InsertRange", "Remove", "RemoveAt", "RemoveAll", "RemoveRange", "RemoveFirst", "RemoveLast",
      "RemoveWhere", "Clear", "Enqueue", "Dequeue", "TryDequeue", "Push", "Pop", "TryPop", "TryAdd", "TryRemove", "UnionWith", "ExceptWith",
      "IntersectWith", "SymmetricExceptWith",
    };

    private static readonly HashSet<string> freshMethods_ = new() { "ToList", "ToArray", "ToDictionary", "ToHashSet" };

    // The type arguments a collection type is read through; two collections may be one object when their keys meet.
    private sealed class Key {
      public readonly HashSet<string> Names = new();
      public bool HasTypeParameter;

      public bool Meets(Key other) {
        if (HasTypeParameter || other.HasTypeParameter) {
          return true;
        }
        return Names.Overlaps(other.Names);
      }
    }

    private sealed class Op {
      public Key Key;
      // The local or the field or property the call is made on, when it is one, and whether that holds a collection nothing else reaches.
      public ISymbol Held;
      public bool IsHeld;
      public HeldInfo Info;
    }

    private sealed class Facts {
      public readonly List<Op> Ops = new();
      public readonly HashSet<ISymbol> Callees = new(SymbolEqualityComparer.Default);
      public readonly HashSet<string> DelegateCalls = new();
      public bool Unknown;
      // The body calls something the game marks as one that changes its state, which runs the map's own handlers (a trigger's
      // action, a death reaction) before it returns.
      public bool ReachesGame;
    }

    private sealed class HeldInfo {
      public bool IsHeld;
      // For a local that holds only collections made in its method: where it is given away, and that nothing else keeps a hold of it.
      public bool IsMadeHere;
      public readonly List<SyntaxNode> Escapes = new();
      public readonly List<SyntaxNode> ClosureUses = new();
    }

    private sealed class Index {
      public readonly Dictionary<string, List<(IdentifierNameSyntax Node, SemanticModel Model)>> Names = new();
      public readonly Dictionary<string, List<ISymbol>> DelegateTargets = new();
      // The delegate types that the code gives to such a call (an Action given to a trigger or a timer).
      public readonly HashSet<string> GameHandlerTypes = new();
    }

    private readonly LuaSyntaxGenerator generator_;
    private readonly ConcurrentDictionary<ISymbol, Facts> facts_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, HeldInfo> held_ = new(SymbolEqualityComparer.Default);
    private readonly Lazy<Dictionary<ISymbol, List<ISymbol>>> implementors_;
    private readonly Lazy<Index> index_;

    public CollectionResizeAnalysis(LuaSyntaxGenerator generator) {
      generator_ = generator;
      implementors_ = new Lazy<Dictionary<ISymbol, List<ISymbol>>>(BuildImplementors, true);
      index_ = new Lazy<Index>(BuildIndex, true);
    }

    /// <summary>Whether the body of <paramref name="loop"/> may change the size of one of the collections read for its bound.</summary>
    public bool IsResized(ForStatementSyntax loop, IReadOnlyList<ExpressionSyntax> receivers, SemanticModel model) {
      var body = Collect(loop.Statement, model, loop);
      return receivers.Any(receiver => IsResized(loop, receiver, model, body));
    }

    private bool IsResized(ForStatementSyntax loop, ExpressionSyntax receiver, SemanticModel model, Facts body) {
      var key = GetKey(model.GetTypeInfo(receiver).Type);
      var held = GetHolder(receiver, model);
      var info = held != null ? GetHeldInfo(held, model) : null;
      if (info is { IsHeld: true }) {
        return IsHeldResized(held, info, body, loop);
      }
      return IsSharedResized(key, body, loop, held is IParameterSymbol || receiver is IdentifierNameSyntax && model.GetSymbolInfo(receiver).Symbol is IParameterSymbol);
    }

    // Only the calls on the one local, field or property change what it holds; a call from outside the loop reaches a local
    // through a lambda or local function that reads it, and a field or a property through any method of the code.
    private bool IsHeldResized(ISymbol held, HeldInfo info, Facts body, ForStatementSyntax loop) {
      bool isLocal = held is ILocalSymbol;
      return Walk(body, (op, _) => op.Held.EQ(held), facts => facts.Unknown,
        callee => !isLocal || callee is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction },
        _ => !isLocal || info.ClosureUses.Exists(i => !loop.Statement.Span.Contains(i.Span) || i.SyntaxTree != loop.SyntaxTree));
    }

    private bool IsSharedResized(Key key, Facts body, ForStatementSyntax loop, bool isParameter) {
      return Walk(body, (op, inBody) => !op.IsHeld && !IsMadeLater(op, inBody, loop, isParameter) && op.Key.Meets(key), facts => facts.Unknown, _ => true, _ => true);
    }

    // A call on a local that holds only collections made in its method: such a collection is not the one the loop reads when it was made after
    // the loop began (in a method the loop calls, or in the loop's own body), or after the collection was handed to the method (a parameter),
    // or when it is given away only after the loop and no outer loop comes back to it.
    private static bool IsMadeLater(Op op, bool inBody, ForStatementSyntax loop, bool isParameter) {
      if (op.Held is not ILocalSymbol local || op.Info is not { IsMadeHere: true } info) {
        return false;
      }
      if (isParameter || !inBody) {
        return true;
      }
      var declaration = local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
      if (declaration != null && declaration.SyntaxTree == loop.SyntaxTree && loop.Statement.Span.Contains(declaration.Span)) {
        return true;
      }
      if (info.ClosureUses.Count > 0) {
        return false;
      }
      foreach (var escape in info.Escapes) {
        if (escape.SyntaxTree != loop.SyntaxTree || escape.SpanStart < loop.Span.End) {
          return false;
        }
        foreach (var outer in escape.Ancestors()) {
          if (outer is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax && outer.Span.Contains(loop.Span) && !outer.Span.Contains(declaration.Span)) {
            return false;
          }
        }
      }
      return true;
    }
    private const string GameHandlers = "#game";
    private static readonly ConcurrentDictionary<INamedTypeSymbol, bool> markedTypes_ = new(SymbolEqualityComparer.Default);

    // A member the game marks, by the name of the attribute: the compiler holds no list of the game's functions.
    private static bool ReachesGame(IMethodSymbol method) {
      foreach (var attribute in method.GetAttributes()) {
        if (attribute.AttributeClass?.Name == "ChangesStateAttribute") {
          return true;
        }
      }
      return false;
    }

    // A handler is given to the game by a function that carries no mark of its own (Condition(F) makes a handle of F, and the marked
    // TriggerAddCondition takes the handle): the other functions of a type that holds marked ones are the game's too.
    private static bool HoldsMarked(INamedTypeSymbol type) {
      return type != null && markedTypes_.GetOrAdd(type, t => t.GetMembers().OfType<IMethodSymbol>().Any(ReachesGame));
    }

    private bool Walk(Facts body, Func<Op, bool, bool> match, Func<Facts, bool> unknown, Func<ISymbol, bool> followCallee, Func<string, bool> followDelegates) {
      var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
      var visitedDelegates = new HashSet<string>();
      var queue = new Queue<Facts>();
      queue.Enqueue(body);
      while (queue.Count > 0) {
        var facts = queue.Dequeue();
        if (unknown(facts)) {
          return true;
        }
        foreach (var op in facts.Ops) {
          if (match(op, facts == body)) {
            return true;
          }
        }
        foreach (var callee in facts.Callees) {
          if (followCallee(callee)) {
            foreach (var unit in Expand(callee)) {
              if (visited.Add(unit)) {
                queue.Enqueue(GetFacts(unit));
              }
            }
          }
        }
        if (facts.ReachesGame && followDelegates(GameHandlers) && visitedDelegates.Add(GameHandlers)) {
          foreach (var delegateType in index_.Value.GameHandlerTypes) {
            if (index_.Value.DelegateTargets.TryGetValue(delegateType, out var targets)) {
              foreach (var target in targets) {
                foreach (var unit in Expand(target)) {
                  if (visited.Add(unit)) {
                    queue.Enqueue(GetFacts(unit));
                  }
                }
              }
            }
          }
        }
        foreach (var delegateType in facts.DelegateCalls) {
          if (followDelegates(delegateType) && visitedDelegates.Add(delegateType) && index_.Value.DelegateTargets.TryGetValue(delegateType, out var targets)) {
            foreach (var target in targets) {
              foreach (var unit in Expand(target)) {
                if (visited.Add(unit)) {
                  queue.Enqueue(GetFacts(unit));
                }
              }
            }
          }
        }
      }
      return false;
    }

    // The callee and everything that may run in its place.
    private IEnumerable<ISymbol> Expand(ISymbol callee) {
      yield return callee;
      if (implementors_.Value.TryGetValue(callee, out var list)) {
        foreach (var item in list) {
          yield return item;
        }
      }
    }

    private Dictionary<ISymbol, List<ISymbol>> BuildImplementors() {
      var result = new Dictionary<ISymbol, List<ISymbol>>(SymbolEqualityComparer.Default);
      void Add(ISymbol baseSymbol, ISymbol implementation) {
        baseSymbol = baseSymbol.OriginalDefinition;
        implementation = implementation.OriginalDefinition;
        if (!result.TryGetValue(baseSymbol, out var list)) {
          result.Add(baseSymbol, list = new List<ISymbol>());
        }
        list.Add(implementation);
      }

      foreach (var type in generator_.GetSourceTypes()) {
        foreach (var member in type.GetMembers()) {
          switch (member) {
            case IMethodSymbol { IsOverride: true } method:
              for (var overridden = method.OverriddenMethod; overridden != null; overridden = overridden.OverriddenMethod) {
                Add(overridden, method);
              }
              break;
            case IPropertySymbol { IsOverride: true } property:
              for (var overridden = property.OverriddenProperty; overridden != null; overridden = overridden.OverriddenProperty) {
                Add(overridden, property);
              }
              break;
          }
        }
        if (type.TypeKind is TypeKind.Class or TypeKind.Struct) {
          foreach (var contract in type.AllInterfaces) {
            foreach (var member in contract.GetMembers()) {
              if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol) {
                var implementation = type.FindImplementationForInterfaceMember(member);
                if (implementation != null && !implementation.OriginalDefinition.Equals(member.OriginalDefinition, SymbolEqualityComparer.Default)) {
                  Add(member, implementation);
                }
              }
            }
          }
        }
      }
      return result;
    }

    // The identifiers of the code that name a field or an auto-property holding a library collection, by their text, and the lambdas and method
    // groups of the code by the delegate type they are made into.
    private Index BuildIndex() {
      var index = new Index();
      var memberNames = new HashSet<string>();
      var methodNames = new HashSet<string>();
      foreach (var type in generator_.GetSourceTypes()) {
        foreach (var member in type.GetMembers()) {
          switch (member) {
            case IFieldSymbol field when IsLibraryCollection(field.Type):
              memberNames.Add(field.Name);
              break;
            case IPropertySymbol property when IsLibraryCollection(property.Type):
              memberNames.Add(property.Name);
              break;
            case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
              methodNames.Add(method.Name);
              break;
          }
        }
      }
      foreach (var tree in generator_.GetSyntaxTrees()) {
        foreach (var local in tree.GetRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>()) {
          methodNames.Add(local.Identifier.ValueText);
        }
      }
      foreach (var tree in generator_.GetSyntaxTrees()) {
        var model = generator_.GetSemanticModel(tree);
        foreach (var node in tree.GetRoot().DescendantNodes()) {
          switch (node) {
            case IdentifierNameSyntax identifier:
              var text = identifier.Identifier.ValueText;
              if (memberNames.Contains(text)) {
                if (!index.Names.TryGetValue(text, out var list)) {
                  index.Names.Add(text, list = new List<(IdentifierNameSyntax, SemanticModel)>());
                }
                list.Add((identifier, model));
              }
              if (methodNames.Contains(text) && !IsInvoked(identifier) && model.GetSymbolInfo(identifier).Symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction } method
                && generator_.IsFromCode(method)) {
                var converted = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier ? access : (ExpressionSyntax)identifier;
                AddDelegateTarget(index, model.GetTypeInfo(converted).ConvertedType, method.OriginalDefinition);
                AddGameHandler(index, converted, model);
              }
              break;
            case AnonymousFunctionExpressionSyntax lambda:
              if (model.GetSymbolInfo(lambda).Symbol is IMethodSymbol lambdaSymbol) {
                AddDelegateTarget(index, model.GetTypeInfo(lambda).ConvertedType, lambdaSymbol);
                AddGameHandler(index, lambda, model);
              }
              break;
          }
        }
      }
      return index;
    }

    // A lambda or method group given straight to a call the game marks is a handler of the game.
    private static void AddGameHandler(Index index, ExpressionSyntax function, SemanticModel model) {
      if (function.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } }
        && model.GetSymbolInfo(invocation).Symbol is IMethodSymbol callee && (ReachesGame(callee) || HoldsMarked(callee.ContainingType))) {
        var key = GetDelegateKey(model.GetTypeInfo(function).ConvertedType);
        if (key != null) {
          index.GameHandlerTypes.Add(key);
        }
      }
    }

    private static bool IsInvoked(IdentifierNameSyntax identifier) {
      SyntaxNode node = identifier;
      if (node.Parent is MemberAccessExpressionSyntax access && access.Name == node) {
        node = access;
      }
      return node.Parent is InvocationExpressionSyntax invocation && invocation.Expression == node;
    }

    private static void AddDelegateTarget(Index index, ITypeSymbol type, ISymbol target) {
      var key = GetDelegateKey(type);
      if (key != null) {
        if (!index.DelegateTargets.TryGetValue(key, out var list)) {
          index.DelegateTargets.Add(key, list = new List<ISymbol>());
        }
        list.Add(target);
      }
    }

    // A delegate type by its definition: a lambda made into an Action<object> may be called as an Action<string>.
    private static string GetDelegateKey(ITypeSymbol type) {
      return type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } named ? named.OriginalDefinition.ToDisplayString() : null;
    }

    private Facts GetFacts(ISymbol unit) {
      if (!facts_.TryGetValue(unit, out var facts)) {
        facts = ComputeFacts(unit);
        facts_.TryAdd(unit, facts);
      }
      return facts;
    }

    private Facts ComputeFacts(ISymbol unit) {
      var facts = new Facts();
      foreach (var reference in unit.DeclaringSyntaxReferences) {
        var node = reference.GetSyntax();
        var model = generator_.GetSemanticModel(node.SyntaxTree);
        Collect(node, model, null, facts);
      }
      if (unit is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor) {
        // The initializers of the fields and properties run with the constructor, and the base type's constructor before it.
        foreach (var reference in constructor.ContainingType.DeclaringSyntaxReferences) {
          if (reference.GetSyntax() is TypeDeclarationSyntax declaration) {
            var model = generator_.GetSemanticModel(declaration.SyntaxTree);
            foreach (var member in declaration.Members) {
              switch (member) {
                case FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) && !field.Modifiers.Any(SyntaxKind.ConstKeyword):
                  foreach (var variable in field.Declaration.Variables) {
                    if (variable.Initializer != null) {
                      Collect(variable.Initializer, model, null, facts);
                    }
                  }
                  break;
                case PropertyDeclarationSyntax { Initializer: not null } property when !property.Modifiers.Any(SyntaxKind.StaticKeyword):
                  Collect(property.Initializer, model, null, facts);
                  break;
              }
            }
          }
        }
        var baseType = constructor.ContainingType.BaseType;
        if (baseType != null && baseType.SpecialType != SpecialType.System_Object && !generator_.IsFromAssembly(baseType)) {
          var hasInitializer = unit.DeclaringSyntaxReferences.Any(i => i.GetSyntax() is ConstructorDeclarationSyntax { Initializer: not null });
          if (!hasInitializer) {
            foreach (var other in baseType.InstanceConstructors) {
              if (other.Parameters.Length == 0) {
                facts.Callees.Add(other.OriginalDefinition);
              }
            }
          }
        }
      }
      return facts;
    }

    private Facts Collect(SyntaxNode root, SemanticModel model, ForStatementSyntax loop) {
      var facts = new Facts();
      Collect(root, model, loop, facts);
      return facts;
    }

    // A lambda or a local function that is only declared runs only when called: a call of a delegate runs every lambda of its type (see Index), and a call
    // of a local function is a call of its unit. A lambda handed to a call or called where it stands runs with the code around it.
    private static bool IsOnlyDeclared(SyntaxNode node) {
      switch (node) {
        case LocalFunctionStatementSyntax:
          return true;
        case AnonymousFunctionExpressionSyntax:
          var parent = node.Parent;
          while (parent is ParenthesizedExpressionSyntax or CastExpressionSyntax) {
            parent = parent.Parent;
          }
          return parent is not (ArgumentSyntax or InvocationExpressionSyntax);
      }
      return false;
    }

    private void Collect(SyntaxNode root, SemanticModel model, ForStatementSyntax loop, Facts facts) {
      foreach (var node in root.DescendantNodesAndSelf(i => i == root || !IsOnlyDeclared(i))) {
        if (node != root && IsOnlyDeclared(node)) {
          continue;
        }
        switch (node) {
          case InvocationExpressionSyntax invocation:
            VisitInvocation(invocation, model, loop, facts);
            break;
          case ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax:
            if (model.GetSymbolInfo(node).Symbol is IMethodSymbol constructor) {
              if (generator_.IsFromCode(constructor)) {
                facts.Callees.Add(constructor.OriginalDefinition);
              } else if (constructor.IsImplicitlyDeclared && constructor.ContainingType.TypeKind is TypeKind.Class or TypeKind.Struct && generator_.IsFromCode(constructor.ContainingType)) {
                facts.Callees.Add(constructor.OriginalDefinition);
              }
            }
            break;
          case ConstructorInitializerSyntax initializer:
            if (model.GetSymbolInfo(initializer).Symbol is IMethodSymbol chained && generator_.IsFromCode(chained)) {
              facts.Callees.Add(chained.OriginalDefinition);
            }
            break;
          case IdentifierNameSyntax or GenericNameSyntax:
            VisitName(node, model, facts);
            break;
          case ElementAccessExpressionSyntax element:
            if (model.GetSymbolInfo(element).Symbol is IPropertySymbol indexer && generator_.IsFromCode(indexer)) {
              facts.Callees.Add(indexer.OriginalDefinition);
            }
            break;
          case AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax target } assignment:
            VisitDictionaryAssignment(target, assignment, model, facts);
            break;
          case BinaryExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax:
            if (model.GetSymbolInfo(node).Symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } op && generator_.IsFromCode(op)) {
              facts.Callees.Add(op.OriginalDefinition);
            }
            break;
          case CastExpressionSyntax cast:
            if (model.GetConversion(cast).MethodSymbol is { } conversion && generator_.IsFromCode(conversion)) {
              facts.Callees.Add(conversion.OriginalDefinition);
            }
            break;
          case ForEachStatementSyntax forEach:
            var info = model.GetForEachStatementInfo(forEach);
            foreach (var method in new[] { info.GetEnumeratorMethod, info.MoveNextMethod, info.DisposeMethod }) {
              if (method != null && !generator_.IsFromAssembly(method)) {
                facts.Callees.Add(method.OriginalDefinition);
              }
            }
            if (info.CurrentProperty != null && !generator_.IsFromAssembly(info.CurrentProperty)) {
              facts.Callees.Add(info.CurrentProperty.OriginalDefinition);
            }
            break;
        }
      }
    }

    private void VisitName(SyntaxNode node, SemanticModel model, Facts facts) {
      var symbol = model.GetSymbolInfo(node).Symbol;
      switch (symbol) {
        // A property with a body, or a method named without a call (a method group, which is called by whoever is given it).
        case IPropertySymbol property when generator_.IsFromCode(property):
          facts.Callees.Add(property.OriginalDefinition);
          break;
        case IMethodSymbol method when generator_.IsFromCode(method) && method.MethodKind is MethodKind.Ordinary or MethodKind.LocalFunction:
          facts.Callees.Add(method.OriginalDefinition);
          break;
      }
    }

    private void VisitInvocation(InvocationExpressionSyntax invocation, SemanticModel model, ForStatementSyntax loop, Facts facts) {
      if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method) {
        // nameof reads no value and calls nothing.
        if (model.GetConstantValue(invocation).HasValue) {
          return;
        }
        facts.Unknown = true;
        return;
      }
      if (ReachesGame(method)) {
        facts.ReachesGame = true;
      }
      if (method.MethodKind is MethodKind.DelegateInvoke) {
        var key = GetDelegateKey(method.ContainingType);
        if (key != null) {
          facts.DelegateCalls.Add(key);
        } else {
          facts.Unknown = true;
        }
        return;
      }
      if (method.MethodKind is MethodKind.FunctionPointerSignature) {
        facts.Unknown = true;
        return;
      }

      if (generator_.IsFromCode(method)) {
        facts.Callees.Add(method.OriginalDefinition);
        return;
      }

      // A library method that is handed a delegate in a variable may call it.
      foreach (var argument in invocation.ArgumentList.Arguments) {
        if (argument.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax
          && model.GetTypeInfo(argument.Expression).Type is { TypeKind: TypeKind.Delegate } delegateType
          && model.GetSymbolInfo(argument.Expression).Symbol is not IMethodSymbol) {
          var key = GetDelegateKey(delegateType);
          if (key != null) {
            facts.DelegateCalls.Add(key);
          } else {
            facts.Unknown = true;
          }
        }
      }
      if (sizeChangingMethods_.Contains(method.Name) && (!method.IsStatic || method.ReducedFrom != null)) {
        var receiver = GetReceiver(invocation);
        if (receiver != null && !IsLeavingLoopAfterCall(invocation, loop)) {
          facts.Ops.Add(MakeOp(receiver, model));
        }
      } else if (!IsSystemAssembly(method.ContainingAssembly)) {
        // A method of another assembly may change a collection it is given.
        foreach (var argument in invocation.ArgumentList.Arguments) {
          if (model.GetTypeInfo(argument.Expression).Type is INamedTypeSymbol { IsGenericType: true } type && !type.IsValueType) {
            facts.Ops.Add(MakeOp(argument.Expression, model));
          }
        }
      }
    }

    private static bool IsSystemAssembly(IAssemblySymbol assembly) {
      var name = assembly?.Name ?? "";
      return name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft", StringComparison.Ordinal)
        || name is "mscorlib" or "netstandard" or "CSharp.lua.CoreSystem";
    }

    // The call is the last thing the loop does, so it never reads the bound again.
    private static bool IsLeavingLoopAfterCall(InvocationExpressionSyntax invocation, ForStatementSyntax loop) {
      if (loop == null || invocation.Ancestors().TakeWhile(i => i != loop).Any(i => i is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)) {
        return false;
      }
      return LuaSyntaxNodeTransform.IsLeavingLoopAfter(invocation, loop);
    }

    private void VisitDictionaryAssignment(ElementAccessExpressionSyntax target, AssignmentExpressionSyntax assignment, SemanticModel model, Facts facts) {
      if (model.GetSymbolInfo(target).Symbol is IPropertySymbol property && generator_.IsFromAssembly(property)
        && model.GetTypeInfo(target.Expression).Type is { } type
        && (type.Name == "IDictionary" || type.AllInterfaces.Any(i => i.Name == "IDictionary"))) {
        facts.Ops.Add(MakeOp(target.Expression, model));
      }
    }

    private static ExpressionSyntax GetReceiver(InvocationExpressionSyntax invocation) {
      switch (invocation.Expression) {
        case MemberAccessExpressionSyntax memberAccess:
          return memberAccess.Expression;
        case MemberBindingExpressionSyntax:
          return invocation.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()?.Expression;
      }
      return null;
    }

    private Op MakeOp(ExpressionSyntax receiver, SemanticModel model) {
      var held = GetHolder(receiver, model);
      var info = held != null ? GetHeldInfo(held, model) : null;
      return new Op {
        Key = GetKey(model.GetTypeInfo(receiver).Type),
        Held = held,
        IsHeld = info is { IsHeld: true },
        Info = info,
      };
    }

    // The local, field or property that an expression reads, as a name or through this.
    private static ISymbol GetHolder(ExpressionSyntax expression, SemanticModel model) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      // this.items, other.items and Type.items are the member items read through something.
      if (expression is MemberAccessExpressionSyntax access && (access.Expression is ThisExpressionSyntax || model.GetSymbolInfo(access).Symbol is IFieldSymbol or IPropertySymbol)) {
        expression = access.Name;
      }
      if (expression is IdentifierNameSyntax) {
        var symbol = model.GetSymbolInfo(expression).Symbol;
        if (symbol is ILocalSymbol or IFieldSymbol or IPropertySymbol) {
          return symbol.OriginalDefinition;
        }
      }
      return null;
    }

    private static Key GetKey(ITypeSymbol type) {
      var key = new Key();
      void Add(INamedTypeSymbol named) {
        if (named.IsGenericType) {
          foreach (var argument in named.TypeArguments) {
            if (ContainsTypeParameter(argument)) {
              key.HasTypeParameter = true;
            }
          }
          key.Names.Add(string.Join(",", named.TypeArguments.Select(i => i.ToDisplayString())));
        }
      }

      if (type is ITypeParameterSymbol or null) {
        key.HasTypeParameter = true;
        return key;
      }
      if (type is IArrayTypeSymbol) {
        return key;
      }
      if (type is INamedTypeSymbol named) {
        for (var current = named; current != null; current = current.BaseType) {
          Add(current);
        }
        foreach (var contract in named.AllInterfaces) {
          Add(contract);
        }
      }
      // A type that is no generic collection is told by its name.
      if (key.Names.Count == 0) {
        key.Names.Add("#" + type.OriginalDefinition.ToDisplayString());
      }
      return key;
    }

    private static bool ContainsTypeParameter(ITypeSymbol type) {
      switch (type) {
        case ITypeParameterSymbol:
          return true;
        case INamedTypeSymbol { IsGenericType: true } named:
          return named.TypeArguments.Any(ContainsTypeParameter);
        case IArrayTypeSymbol array:
          return ContainsTypeParameter(array.ElementType);
      }
      return false;
    }

    private HeldInfo GetHeldInfo(ISymbol symbol, SemanticModel model) {
      if (!held_.TryGetValue(symbol, out var info)) {
        info = symbol is ILocalSymbol local ? ComputeLocalInfo(local, model) : ComputeMemberInfo(symbol);
        held_.TryAdd(symbol, info);
      }
      return info;
    }

    // A local that holds only collections made in its method and is given away to nothing.
    private HeldInfo ComputeLocalInfo(ILocalSymbol local, SemanticModel model) {
      var info = new HeldInfo();
      if (local.RefKind != RefKind.None || local.IsConst || !IsLibraryCollection(local.Type)
        || local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not VariableDeclaratorSyntax declarator
        || declarator.Parent?.Parent is not (LocalDeclarationStatementSyntax or ForStatementSyntax)) {
        return info;
      }
      if (declarator.Initializer != null && !IsFresh(declarator.Initializer.Value, model)) {
        return info;
      }

      var scope = declarator.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
      if (scope == null) {
        return info;
      }
      var isMadeHere = true;
      foreach (var identifier in scope.DescendantNodes().OfType<IdentifierNameSyntax>()) {
        if (identifier.Identifier.ValueText != local.Name || !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier).Symbol, local)) {
          continue;
        }
        if (!IsKeptUse(identifier, model, true)) {
          info.Escapes.Add(identifier);
          // A value that is not made new is set to it, or it is handed to a call that gives no way to tell where: no longer known to be the one made here.
          if (identifier.Parent is AssignmentExpressionSyntax assignment && assignment.Left == identifier) {
            isMadeHere = false;
          }
        }
        if (identifier.Ancestors().TakeWhile(i => i != scope).Any(i => i is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)) {
          info.ClosureUses.Add(identifier);
        }
      }
      info.IsHeld = info.Escapes.Count == 0;
      info.IsMadeHere = isMadeHere;
      return info;
    }

    // A field, or an auto-property that nothing can override, that is only ever set to a collection made new and given away to nothing.
    private HeldInfo ComputeMemberInfo(ISymbol member) {
      var info = new HeldInfo();
      ITypeSymbol type;
      switch (member) {
        case IFieldSymbol { IsConst: false } field:
          type = field.Type;
          break;
        case IPropertySymbol { IsAbstract: false, IsVirtual: false, IsOverride: false, IsIndexer: false } property when generator_.IsAutoProperty(property):
          type = property.Type;
          break;
        default:
          return info;
      }
      if (!IsLibraryCollection(type) || member.DeclaringSyntaxReferences.IsEmpty || !generator_.IsFromCode(member)) {
        return info;
      }
      foreach (var reference in member.DeclaringSyntaxReferences) {
        var declaration = reference.GetSyntax();
        var model = generator_.GetSemanticModel(declaration.SyntaxTree);
        var initializer = declaration switch {
          VariableDeclaratorSyntax declarator => declarator.Initializer,
          PropertyDeclarationSyntax property => property.Initializer,
          _ => null,
        };
        if (initializer != null && !IsFresh(initializer.Value, model)) {
          return info;
        }
      }
      if (index_.Value.Names.TryGetValue(member.Name, out var uses)) {
        foreach (var (identifier, model) in uses) {
          if (SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier).Symbol?.OriginalDefinition, member.OriginalDefinition) && !IsKeptUse(identifier, model, false)) {
            return info;
          }
        }
      }
      info.IsHeld = true;
      return info;
    }

    private bool IsLibraryCollection(ITypeSymbol type) {
      return type is INamedTypeSymbol { IsValueType: false, IsGenericType: true } named && generator_.IsFromAssembly(named);
    }

    private bool IsKeptUse(IdentifierNameSyntax identifier, SemanticModel model, bool isLocal) {
      SyntaxNode node = identifier;
      // this.field, other.field and Type.field are the same member read through something.
      if (node.Parent is MemberAccessExpressionSyntax access && access.Name == node) {
        node = access;
      }
      var parent = node.Parent;
      switch (parent) {
        case MemberAccessExpressionSyntax memberAccess when memberAccess.Expression == node:
          return model.GetSymbolInfo(memberAccess).Symbol is { } member && generator_.IsFromAssembly(member);
        case ConditionalAccessExpressionSyntax conditional when conditional.Expression == node:
          return true;
        case ElementAccessExpressionSyntax element when element.Expression == node:
          return true;
        case ForEachStatementSyntax forEach when forEach.Expression == node:
          return true;
        case AssignmentExpressionSyntax assignment when assignment.Left == node:
          return assignment.Kind() is SyntaxKind.SimpleAssignmentExpression or SyntaxKind.CoalesceAssignmentExpression && IsFresh(assignment.Right, model);
        case BinaryExpressionSyntax binary when binary.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression:
          return binary.Left.IsKind(SyntaxKind.NullLiteralExpression) || binary.Right.IsKind(SyntaxKind.NullLiteralExpression);
        case ReturnStatementSyntax when isLocal:
          // The activation is over once the local is given back, and it was given to nothing else.
          return !node.Ancestors().TakeWhile(i => i is not MemberDeclarationSyntax).Any(i => i is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
        case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.None):
          // Handed to a library method that takes it as a sequence to read, as AddRange and a copying constructor do; nameof reads no value.
          if (argument.Parent?.Parent is InvocationExpressionSyntax nameOf && model.GetConstantValue(nameOf).HasValue) {
            return true;
          }
          if (argument.Parent?.Parent is InvocationExpressionSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax
            && model.GetOperation(argument) is Microsoft.CodeAnalysis.Operations.IArgumentOperation { Parameter: { } parameter }
            && generator_.IsFromAssembly(parameter)) {
            var original = parameter.OriginalDefinition.Type;
            return original is INamedTypeSymbol { IsGenericType: true } generic
              ? generic.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
              : original.SpecialType == SpecialType.System_Collections_IEnumerable;
          }
          return false;
      }
      return false;
    }

    private bool IsFresh(ExpressionSyntax expression, SemanticModel model) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      switch (expression) {
        case ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or CollectionExpressionSyntax or ArrayCreationExpressionSyntax
          or ImplicitArrayCreationExpressionSyntax or LiteralExpressionSyntax or DefaultExpressionSyntax:
          return true;
        case InvocationExpressionSyntax invocation:
          return model.GetSymbolInfo(invocation).Symbol is IMethodSymbol method && generator_.IsFromAssembly(method) && freshMethods_.Contains(method.Name);
      }
      return false;
    }
  }
}
