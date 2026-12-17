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

using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;

using CSharpLua.LuaAst;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpLua {
  public sealed partial class LuaSyntaxNodeTransform {
    private sealed class FunctionUpValuesInfo {
      private readonly HashSet<string> strings_ = new();
      private readonly HashSet<ISymbol> symbols_ = new(SymbolEqualityComparer.Default);
      private readonly Dictionary<ISymbol, bool> maxSymbols_ = new(SymbolEqualityComparer.Default);

      public int Count { get; private set; }

      public void Add(object nameStringOrSymbol) {
        if (nameStringOrSymbol is string name) {
          if (strings_.Add(name)) {
            ++Count;
          }
        } else {
          var symbol = (ISymbol)nameStringOrSymbol;
          if (symbols_.Add(symbol.OriginalDefinition)) {
            Count += symbol.Kind is SymbolKind.Property or SymbolKind.Event ? 2 : 1;
          }
        }
      }

      internal bool Contains(object nameStringOrSymbol) {
        if (nameStringOrSymbol is string name) {
          return strings_.Contains(name);
        }
        return symbols_.Contains((ISymbol)nameStringOrSymbol);
      }

      internal void AddMaxSymbol(object nameStringOrSymbol) {
        if (nameStringOrSymbol is ISymbol symbol) {
          symbol = symbol.OriginalDefinition;
          if (!maxSymbols_.ContainsKey(symbol)) {
            maxSymbols_.Add(symbol, false);
          }
        }
      }

      internal bool ContainsMaxSymbol(ISymbol symbol, out bool isNeedImport) {
        isNeedImport = false;
        symbol = symbol.OriginalDefinition;
        if (maxSymbols_.TryGetValue(symbol, out bool isAssignment)) {
          if (!isAssignment) {
            isNeedImport = true;
            maxSymbols_[symbol] = true;
          }
          return true;
        }
        return false;
      }
    }

    private static readonly Regex codeTemplateRegex_ = new(@"(,?\s*)\{(\*?[\w|`]+)\}", RegexOptions.Compiled);
    private readonly Dictionary<ISymbol, LuaIdentifierNameSyntax> localReservedNames_ = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol, LuaPropertyAdapterExpressionSyntax> refElementLocals_ = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<LuaFunctionExpressionSyntax, FunctionUpValuesInfo> functionUpValues_ = new();
    private int localMappingCounter_;
    private readonly Stack<bool> checks_ = new();

    private abstract class LuaSyntaxSearcher : CSharpSyntaxWalker {
      private sealed class FoundException : Exception {
      }

      protected void Found() {
        throw new FoundException();
      }

      public bool Find(SyntaxNode root) {
        try {
          Visit(root);
        } catch (FoundException) {
          return true;
        }
        return false;
      }
    }

    // The names a parameter or variable declarator under a node declares, read once for the node: the name scans below ask the
    // same method for one name after another, which walked the whole method each time.
    private sealed class LocalVarCollector : CSharpSyntaxWalker {
      public readonly HashSet<string> Names = new();

      public override void VisitParameter(ParameterSyntax node) {
        Names.Add(node.Identifier.ValueText);
        base.VisitParameter(node);
      }

      public override void VisitVariableDeclarator(VariableDeclaratorSyntax node) {
        Names.Add(node.Identifier.ValueText);
        base.VisitVariableDeclarator(node);
      }
    }

    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<string>> localVarNames_ = new();
    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<string>> identifierNames_ = new();

    internal static bool IsLocalVarExists(string name, SyntaxNode root) {
      var names = localVarNames_.GetValue(root, node => {
        var collector = new LocalVarCollector();
        collector.Visit(node);
        return collector.Names;
      });
      return names.Contains(name);
    }

    // Every identifier token under a node.
    private static HashSet<string> GetIdentifierNames(SyntaxNode root) {
      return identifierNames_.GetValue(root, node =>
        node.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText).ToHashSet());
    }

    private static SyntaxNode FindParent(SyntaxNode node, Func<SyntaxNode, bool> match) {
      var parent = node.Parent;
      while (true) {
        if (match(parent)) {
          return parent;
        }
        parent = parent.Parent;
      }
    }

    private static SyntaxNode FindParent(SyntaxNode node, SyntaxKind kind) {
      return FindParent(node, i => i.IsKind(kind));
    }

    private static (SyntaxNode node, BlockSyntax body) FindParentMethodDeclaration(SyntaxNode node) {
      BlockSyntax body = null;
      var parent = FindParent(node, i => {
        switch (i.Kind()) {
          case SyntaxKind.ConstructorDeclaration:
          case SyntaxKind.MethodDeclaration:
          case SyntaxKind.OperatorDeclaration:
          case SyntaxKind.ConversionOperatorDeclaration: {
            var methodDeclaration = (BaseMethodDeclarationSyntax)i;
            body = methodDeclaration.Body;
            return true;
          }
          case SyntaxKind.LocalFunctionStatement: {
            var localFunction = (LocalFunctionStatementSyntax)i;
            body = localFunction.Body;
            return true;
          }
          case SyntaxKind.GetAccessorDeclaration:
          case SyntaxKind.SetAccessorDeclaration: {
            var accessorDeclaration = (AccessorDeclarationSyntax)i;
            body = accessorDeclaration.Body;
            return true;
          }
        }
        return false;
      });
      return (parent, body);
    }

    internal static BlockSyntax FindParentMethodBody(SyntaxNode node) {
      return FindParentMethodDeclaration(node).body;
    }

    private static bool IsLastStatement(StatementSyntax statement) {
      return FindParentMethodBody(statement)?.Statements.Last() == statement;
    }

    private static string GetUniqueIdentifier(string name, SyntaxNode node, int index = 0) {
      var (root, _) = FindParentMethodDeclaration(node);
      while (true) {
        string newName = Utility.GetNewIdentifierName(name, index);
        bool exists = IsLocalVarExists(newName, root);
        if (!exists) {
          return newName;
        }
        ++index;
      }
    }

    private static readonly Regex compilerLabelRegex_ = new(@"^_?(caseLabel\d+|defaultLabel)(_|\d+)?$", RegexOptions.Compiled);

    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<string>> labelNames_ = new();

    // The name a C# label has in Lua. A word Lua keeps for itself (end:), the label the compiler writes for a return inlined
    // from a function (out) and the labels it writes for goto case and goto default are no name for a label of the map's
    // code; it gets a prefix, and one more underscore for as long as another label of the method has the name. Labels and
    // locals are in two scopes in Lua, so a label named as a local needs no other name. The label and each goto to it ask
    // for the name the same way, and so get the same.
    private static string GetLabelName(string name, SyntaxNode node) {
      if (!LuaSyntaxNode.IsReservedWord(name) && name != LuaIdentifierNameSyntax.InlineReturnLabel.ValueText && !compilerLabelRegex_.IsMatch(name)) {
        return name;
      }
      var (root, _) = FindParentMethodDeclaration(node);
      var labels = root == null ? new HashSet<string>() : labelNames_.GetValue(root, method => {
        var names = new HashSet<string>();
        foreach (var label in method.DescendantNodes().OfType<LabeledStatementSyntax>()) {
          names.Add(label.Identifier.ValueText);
        }
        return names;
      });
      string newName = "label_" + name;
      while (labels.Contains(newName)) {
        newName += "_";
      }
      return newName;
    }

    private bool CheckLocalBadWord(ref string name, SyntaxNode node) {
      if (LuaSyntaxNode.IsReservedWord(name)) {
        name = GetUniqueIdentifier(name, node, 1);
        return true;
      }

      if (Utility.IsIdentifierIllegal(ref name)) {
        name = GetUniqueIdentifier(name, node);
        return true;
      }

      if (IsTypeChunkLocalName(name)) {
        name = GetUniqueLocalName(name, node);
        return true;
      }
      return false;
    }

    private readonly Dictionary<INamedTypeSymbol, HashSet<string>> typeChunkLocalNames_ = new(SymbolEqualityComparer.Default);

    // A type's methods, its static fields and static auto-properties or events, and the accessors of its other properties,
    // indexers and events are locals of the chunk the type is written in (LuaTypeDeclarationSyntax), which the types nested
    // in it see too. A C# local of one of these names would hide the member in Lua, so it is given another name.
    private bool IsTypeChunkLocalName(string name) {
      for (var type = CurTypeDeclaration?.TypeSymbol; type != null; type = type.ContainingType) {
        if (GetTypeChunkLocalNames(type).Contains(name)) {
          return true;
        }
      }
      return false;
    }

    private HashSet<string> GetTypeChunkLocalNames(INamedTypeSymbol type) {
      type = type.OriginalDefinition;
      if (!typeChunkLocalNames_.TryGetValue(type, out var names)) {
        names = new HashSet<string>();
        foreach (var member in type.GetMembers()) {
          if (member.IsImplicitlyDeclared || member.IsAbstract) {
            continue;
          }
          switch (member) {
            case IMethodSymbol method when method.MethodKind is MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion or MethodKind.ExplicitInterfaceImplementation:
              names.Add(method.ExplicitInterfaceImplementations.FirstOrDefault()?.Name ?? method.Name);
              break;
            case IFieldSymbol { IsStatic: true, IsConst: false } field:
              names.Add(field.Name);
              break;
            case IPropertySymbol property: {
              string name = property.IsIndexer ? string.Empty : property.ExplicitInterfaceImplementations.FirstOrDefault()?.Name ?? property.Name;
              if (property.IsStatic && !property.IsIndexer) {
                names.Add(name);  // an auto-property, or the field of one that uses the field keyword
              }
              if (property.IsIndexer || !IsPropertyField(property)) {
                names.Add(LuaSyntaxNode.Tokens.Get + name);
                names.Add(LuaSyntaxNode.Tokens.Set + name);
              }
              break;
            }
            case IEventSymbol eventSymbol: {
              string name = eventSymbol.ExplicitInterfaceImplementations.FirstOrDefault()?.Name ?? eventSymbol.Name;
              if (eventSymbol.IsStatic) {
                names.Add(name);
              }
              if (!IsEventField(eventSymbol)) {
                names.Add(LuaSyntaxNode.Tokens.Add + name);
                names.Add(LuaSyntaxNode.Tokens.Remove + name);
              }
              break;
            }
          }
        }
        typeChunkLocalNames_.Add(type, names);
      }
      return names;
    }

    // name_, _name, name1, ...: the first that is neither a name of the member's code nor one of the chunk's locals.
    private string GetUniqueLocalName(string name, SyntaxNode node) {
      var root = (SyntaxNode)node.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? node.SyntaxTree.GetRoot();
      var used = GetIdentifierNames(root);
      for (int index = 1; ; ++index) {
        string newName = Utility.GetNewIdentifierName(name, index);
        if (!used.Contains(newName) && !IsTypeChunkLocalName(newName)) {
          return newName;
        }
      }
    }

    // ref int r = ref a[i]: the array and the index are kept in locals where r is made, as C# takes them then, and r is
    // that element. Reading it once there throws for an index out of range where C# does.
    private void AddRefElementLocal(LuaPropertyAdapterExpressionSyntax element, VariableDeclaratorSyntax variable) {
      string name = variable.Identifier.ValueText;
      CheckLocalBadWord(ref name, variable);
      LuaIdentifierNameSyntax target = name;
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(target, element.Expression));
      element.Update(target);
      var arguments = element.ArgumentList.Arguments;
      for (int i = 0; i < arguments.Count; ++i) {
        if (arguments[i] is not LuaLiteralExpressionSyntax) {
          LuaIdentifierNameSyntax index = GetUniqueIdentifier(name + "Index" + (i > 0 ? i + 1 : ""), variable);
          CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(index, arguments[i]));
          arguments[i] = index;
        }
      }
      CurBlock.AddStatement(new LuaExpressionStatementSyntax(element.GetClone()));
      refElementLocals_.Add(semanticModel_.GetDeclaredSymbol(variable), element);
    }

    private void AddLocalVariableMapping(LuaIdentifierNameSyntax name, SyntaxNode node) {
      ISymbol symbol = semanticModel_.GetDeclaredSymbol(node);
      Contract.Assert(symbol != null);
      localReservedNames_.Add(symbol, name);
    }

    private bool CheckLocalVariableName(ref LuaIdentifierNameSyntax identifierName, SyntaxNode node) {
      string name = identifierName.ValueText;
      bool isReserved = CheckLocalBadWord(ref name, node);
      if (isReserved) {
        identifierName = name;
        AddLocalVariableMapping(identifierName, node);
        return true;
      }
      return false;
    }

    private void CheckLocalSymbolName(ISymbol symbol, ref LuaIdentifierNameSyntax name) {
      var newName = localReservedNames_.GetOrDefault(symbol);
      if (newName != null) {
        name = newName;
      }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<INamedTypeSymbol, object> staticLocalFunctionCounts_ = new();

    internal static bool IsStaticLocalMethodEnableAddToType(IMethodSymbol symbol) {
      const int kMaxMemberCountLimit = 150;
      // Each static local function added to its type is a local of the type's function beside the members, so the members
      // and the functions together stay below the limit of 200 locals.
      const int kMaxLocalCountLimit = 190;
      var type = symbol.ContainingType;
      int memberCount = type.GetMembers().Length;
      if (memberCount >= kMaxMemberCountLimit) {
        return false;
      }
      var functionCount = (int)staticLocalFunctionCounts_.GetValue(type, i => (object)i.DeclaringSyntaxReferences
        .SelectMany(reference => reference.GetSyntax().DescendantNodes(node => node is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) || node == reference.GetSyntax()))
        .Count(node => node is LocalFunctionStatementSyntax localFunction && localFunction.Modifiers.IsStatic()));
      return memberCount + functionCount < kMaxLocalCountLimit;
    }

    private LuaIdentifierNameSyntax GetLocalMethodName(IMethodSymbol symbol, SyntaxNode node) {
      Contract.Assert(symbol.MethodKind == MethodKind.LocalFunction);
      // A call of a generic local function names it with its type arguments (Pick<int>), which is another symbol than the
      // declaration's; both must get the one name, or a static one is given a second unique name at the call.
      symbol = symbol.OriginalDefinition;
      var identifierName = localReservedNames_.GetOrDefault(symbol);
      if (identifierName == null) {
        var localFunctionNode = (LocalFunctionStatementSyntax)symbol.GetDeclaringSyntaxNode();
        string name = symbol.Name;
        if (localFunctionNode.Modifiers.IsStatic() && IsStaticLocalMethodEnableAddToType(symbol)) {
          Utility.IsIdentifierIllegal(ref name);
          // The name DecideNamesInOrder gave it, or the first that is free now.
          name = generator_.GetStaticLocalFunctionName(symbol) ?? generator_.GetUniqueNameInType(symbol.ContainingType, name, newName => {
            if (LuaSyntaxNode.IsMethodReservedWord(newName)) {
              return false;
            }
            var body = FindParentMethodBody(node);
            Contract.Assert(body != null);
            return !IsLocalVarExists(newName, body);
          });
        } else {
          if (LuaSyntaxNode.IsReservedWord(name) || IsTypeChunkLocalName(name)) {
            CheckLocalBadWord(ref name, node);
          }
        }
        identifierName = name;
        localReservedNames_.Add(symbol, identifierName);
      }
      return identifierName;
    }

    private sealed class ContinueSearcher : LuaSyntaxSearcher {
      public override void VisitContinueStatement(ContinueStatementSyntax node) {
        Found();
      }
    }

    private static bool IsContinueExists(SyntaxNode node) {
      ContinueSearcher searcher = new ContinueSearcher();
      return searcher.Find(node);
    }

    private int GetCaseLabelIndex(GotoStatementSyntax node) {
      var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
      int index = 0;
      foreach (var section in switchStatement.Sections) {
        bool isFound = section.Labels.Any(i => {
          if (i.IsKind(SyntaxKind.CaseSwitchLabel)) {
            var label = (CaseSwitchLabelSyntax)i;
            if (label.Value.ToString() == node.Expression!.ToString()) {
              return true;
            }
          }
          return false;
        });
        if (isFound) {
          return index;
        }
        ++index;
      }
      throw new InvalidOperationException();
    }

    private LuaExpressionSyntax BuildCodeTemplateExpression(string codeTemplate, ExpressionSyntax targetExpression) {
      return InternalBuildCodeTemplateExpression(codeTemplate, targetExpression, null, null);
    }

    private LuaExpressionSyntax BuildCodeTemplateExpression(string codeTemplate, LuaIdentifierNameSyntax targetExpression) {
      return InternalBuildCodeTemplateExpression(codeTemplate, null, null, null, targetExpression);
    }

    private LuaExpressionSyntax BuildCodeTemplateExpression(string codeTemplate, IEnumerable<LuaExpressionSyntax> arguments, LuaIdentifierNameSyntax memberBindingIdentifier) {
      return InternalBuildCodeTemplateExpression(codeTemplate, null, arguments.Select<LuaExpressionSyntax, Func<LuaExpressionSyntax>>(i => () => i), null, memberBindingIdentifier);
    }

    private LuaExpressionSyntax BuildCodeTemplateExpression(string codeTemplate, ExpressionSyntax targetExpression, IEnumerable<LuaExpressionSyntax> arguments, IList<ITypeSymbol> typeArguments) {
      return InternalBuildCodeTemplateExpression(codeTemplate, targetExpression, arguments.Select<LuaExpressionSyntax, Func<LuaExpressionSyntax>>(i => () => i), typeArguments);
    }

    private LuaExpressionSyntax BuildCodeTemplateExpression(string codeTemplate, ExpressionSyntax targetExpression, IEnumerable<Func<LuaExpressionSyntax>> arguments, IList<ITypeSymbol> typeArguments) {
      return InternalBuildCodeTemplateExpression(codeTemplate, targetExpression, arguments, typeArguments);
    }

    private void AddCodeTemplateExpression(LuaExpressionSyntax expression, string comma, LuaCodeTemplateExpressionSyntax codeTemplateExpression) {
      if (!string.IsNullOrEmpty(comma)) {
        codeTemplateExpression.Expressions.Add(comma);
      }
      codeTemplateExpression.Expressions.Add(expression);
    }

    private LuaExpressionSyntax InternalBuildCodeTemplateExpression(
      string codeTemplate,
      ExpressionSyntax targetExpression,
      IEnumerable<Func<LuaExpressionSyntax>> arguments,
      IList<ITypeSymbol> typeArguments,
      LuaIdentifierNameSyntax memberBindingIdentifier = null) {
      LuaCodeTemplateExpressionSyntax codeTemplateExpression = new LuaCodeTemplateExpressionSyntax();

      var matches = codeTemplateRegex_.Matches(codeTemplate);
      int prevIndex = 0;
      foreach (Match match in matches) {
        if (match.Index > prevIndex) {
          string prevToken = codeTemplate[prevIndex..match.Index];
          codeTemplateExpression.Expressions.Add(prevToken);
        }
        string comma = match.Groups[1].Value;
        string key = match.Groups[2].Value;
        switch (key)
        {
          case "this":
            var thisExpression = memberBindingIdentifier ?? (targetExpression != null ? BuildMemberAccessTargetExpression(targetExpression) : LuaIdentifierNameSyntax.This);
            AddCodeTemplateExpression(thisExpression, comma, codeTemplateExpression);
            break;
          case "class":
          {
            var type = semanticModel_.GetTypeInfo(targetExpression).Type;
            var typeName = GetTypeName(type);
            AddCodeTemplateExpression(typeName, comma, codeTemplateExpression);
            break;
          }
          default: {
            switch (key[0])
            {
              case '`': {
                if (key.StartsWith("``", StringComparison.Ordinal)) {
                  if (int.TryParse(key[2..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int classTypeIndex)) {
                    var classType = (INamedTypeSymbol)semanticModel_.GetTypeInfo(targetExpression).Type;
                    var typeArgument = classType.TypeArguments.GetOrDefault(classTypeIndex);
                    if (typeArgument != null) {
                      var typeName = GetTypeName(typeArgument);
                      AddCodeTemplateExpression(typeName, comma, codeTemplateExpression);
                    }
                  }
                } else if (int.TryParse(key[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int typeIndex)) {
                  var typeArgument = typeArguments.GetOrDefault(typeIndex);
                  if (typeArgument != null) {
                    LuaExpressionSyntax typeName;
                    if (typeArgument.TypeKind == TypeKind.Enum && codeTemplate.StartsWith("System.Enum", StringComparison.Ordinal)) {
                      typeName = GetTypeShortName(typeArgument);
                      AddExportEnum(typeArgument);
                    } else {
                      typeName = GetTypeName(typeArgument);
                    }
                    AddCodeTemplateExpression(typeName, comma, codeTemplateExpression);
                  }
                }
                break;
              }
              case '*': {
                if (int.TryParse(key[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int paramsIndex)) {
                  LuaSequenceListExpressionSyntax sequenceList = new LuaSequenceListExpressionSyntax();
                  foreach (var argument in arguments.Skip(paramsIndex)) {
                    var argumentExpression = argument();
                    sequenceList.Expressions.Add(argumentExpression);
                  }
                  if (sequenceList.Expressions.Count > 0) {
                    AddCodeTemplateExpression(sequenceList, comma, codeTemplateExpression);
                  }
                }
                break;
              }
              default: {
                if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int argumentIndex)) {
                  var argument = arguments?.ElementAtOrDefault(argumentIndex);
                  if (argument != null) {
                    var argumentExpression = argument();
                    AddCodeTemplateExpression(argumentExpression, comma, codeTemplateExpression);
                  }
                }
                break;
              }
            }

            break;
          }
        }
        prevIndex = match.Index + match.Length;
      }

      if (prevIndex < codeTemplate.Length) {
        string last = codeTemplate[prevIndex..];
        codeTemplateExpression.Expressions.Add(last);
      }

      return codeTemplateExpression;
    }

    private void AddExportEnum(ITypeSymbol enumType) {
      generator_.AddExportEnum(enumType);
    }

    private bool IsPropertyTemplate(IPropertySymbol symbol) {
      return generator_.IsPropertyTemplate(symbol);
    }

    private bool IsPropertyField(IPropertySymbol symbol) {
      return generator_.IsPropertyField(symbol);
    }

    private bool IsEventField(IEventSymbol symbol) {
      return generator_.IsEventField(symbol);
    }

    private bool IsPropertyFieldOrEventField(ISymbol symbol) {
      return generator_.IsPropertyFieldOrEventField(symbol);
    }

    private bool IsMoreThanLocalVariables(ISymbol symbol) {
      return generator_.IsMoreThanLocalVariables(symbol);
    }

    private bool IsMoreThanUpValueStaticInitField(ISymbol symbol) {
      return generator_.IsMoreThanUpValueStaticCtorField(symbol);
    }

    private bool IsInternalMember(ISymbol symbol) {
      if (generator_.IsFromCode(symbol)) {
        bool isVirtual = symbol.IsOverridable() && !generator_.IsSealed(symbol.ContainingType);
        if (!isVirtual) {
          var typeSymbol = CurTypeSymbol;
          if (typeSymbol.IsContainsInternalSymbol(symbol) && !IsMoreThanLocalVariables(symbol) && !IsMoreThanUpValues(symbol)) {
            return true;
          }
        }
      }
      return false;
    }

    private LuaExpressionSyntax BuildArray(IArrayTypeSymbol symbol, params LuaExpressionSyntax[] elements) {
      return BuildArray(symbol.ElementType, elements);
    }

    private LuaExpressionSyntax BuildArray(ITypeSymbol elementType, params LuaExpressionSyntax[] elements) {
      var baseType = GetTypeName(elementType);
      var arrayType = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Array, baseType);
      return BuildArray(elementType, arrayType, elements);
    }

    private LuaExpressionSyntax BuildArray(ITypeSymbol elementType, LuaExpressionSyntax arrayType, IList<LuaExpressionSyntax> elements) {
      var invocation = new LuaInvocationExpressionSyntax(arrayType);
      var table = new LuaTableExpression(elements);
      bool isElementNotNull = (elementType.IsValueType && !elementType.IsNullableType()) 
        || elements.All(i => i is LuaLiteralExpressionSyntax && i != LuaIdentifierLiteralExpressionSyntax.Nil);
      if (isElementNotNull) {
        invocation.AddArgument(table);
        invocation.ArgumentList.IsCallSingleTable = true;
      } else {
        invocation.AddArgument(elements.Count);
        invocation.AddArgument(table);
      }
      table.IsSingleLine = elements.All(i => i is LuaLiteralExpressionSyntax || i is LuaIdentifierNameSyntax);
      return invocation;
    }

    private LuaExpressionSyntax BuildArray(LuaExpressionSyntax arrayType, LuaExpressionSyntax size) {
      return arrayType.Invocation(size);
    }

    private LuaExpressionSyntax BuildMultiArray(LuaExpressionSyntax arrayType, LuaExpressionSyntax rank, List<LuaExpressionSyntax> elements = null) {
      var invocation = new LuaInvocationExpressionSyntax(arrayType, rank);
      if (elements != null) {
        invocation.AddArgument(new LuaTableExpression(elements) { IsSingleLine = true });
      }
      return invocation;
    }

    // In the game's Lua, whose integers are 32-bit, the literal -2147483648 is a float: 2147483648 fits no integer.
    private static LuaIdentifierLiteralExpressionSyntax IntMinimumLiteral => new("(-2147483647 - 1)");

    private LuaLiteralExpressionSyntax GetLiteralExpression(object constantValue) {
      if (constantValue != null) {
        var code = Type.GetTypeCode(constantValue.GetType());
        switch (code) {
          case TypeCode.Char: {
            return new LuaCharacterLiteralExpression((char)constantValue);
          }
          case TypeCode.String: {
            return BuildStringLiteralExpression((string)constantValue);
          }
          case TypeCode.Boolean: {
            bool v = (bool)constantValue;
            return v ? LuaIdentifierLiteralExpressionSyntax.True : LuaIdentifierLiteralExpressionSyntax.False;
          }
          case TypeCode.Single: {
            float v = (float)constantValue;
            return new LuaFloatLiteralExpressionSyntax(v, true);
          }
          case TypeCode.Double: {
            double v = (double)constantValue;
            return new LuaDoubleLiteralExpressionSyntax(v, true);
          }
          case TypeCode.Int32: {
            if (constantValue is int.MinValue) {
              return IntMinimumLiteral;
            }
            break;
          }
          case TypeCode.Int64: {
            if (constantValue is long.MinValue) {
              const long kMinInteger = long.MinValue + 1;     // in lua5.4 long.MinValue will be float
              return new LuaIdentifierLiteralExpressionSyntax("(" + kMinInteger.ToString(CultureInfo.InvariantCulture) + " - 1)");
            }
            if (constantValue is (long)int.MinValue) {
              return IntMinimumLiteral;
            }
            break;
          }
        }
        return new LuaIdentifierLiteralExpressionSyntax(Convert.ToString(constantValue, CultureInfo.InvariantCulture));
      }

      return LuaIdentifierLiteralExpressionSyntax.Nil;
    }

    private LuaExpressionSyntax GetConstLiteralExpression(IFieldSymbol constField, TypedConstant? constValue = null) {
      Contract.Assert(constField.HasConstantValue);
      if (constField.Type.SpecialType == SpecialType.System_Char) {
        return new LuaCharacterLiteralExpression((char)constField.ConstantValue);
      }

      if (constField.Type.TypeKind == TypeKind.Enum && !generator_.IsConstantEnum(constField.Type)) {
        var typeName = GetTypeName(constField.Type);
        return typeName.MemberAccess(constField.Name);
      }

      var literalExpression = constValue.HasValue
        ? new LuaIdentifierLiteralExpressionSyntax(Convert.ToString(constValue.Value.Value, CultureInfo.InvariantCulture))
        : GetLiteralExpression(constField.ConstantValue);
      string identifierToken = constField.ContainingType.Name + '.' + constField.Name;
      return new LuaConstLiteralExpression(literalExpression, identifierToken);
    }

    private LuaLiteralExpressionSyntax GetConstLiteralExpression(ILocalSymbol constLocal) {
      Contract.Assert(constLocal.HasConstantValue);
      if (constLocal.Type.SpecialType == SpecialType.System_Char) {
        return new LuaCharacterLiteralExpression((char)constLocal.ConstantValue);
      }

      var literalExpression = GetLiteralExpression(constLocal.ConstantValue);
      string identifierToken = constLocal.Name;
      return new LuaConstLiteralExpression(literalExpression, identifierToken);
    }

    private LuaLiteralExpressionSyntax GetConstExpression(ExpressionSyntax node) {
      var constValue = semanticModel_.GetConstantValue(node);
      if (constValue.HasValue) {
        switch (constValue.Value) {
          case double d:
            switch (d) {
              case double.NegativeInfinity:
              case double.PositiveInfinity:
              case double.NaN:
                return null;
            }
            break;
          case float f:
            switch (f) {
              case float.NegativeInfinity:
              case float.PositiveInfinity:
              case float.NaN:
                return null;
            }
            break;
          case null:
            return LuaIdentifierLiteralExpressionSyntax.Nil;
        }

        var literalExpression = GetLiteralExpression(constValue.Value);
        return new LuaConstLiteralExpression(literalExpression, node.ToString());
      }
      return null;
    }

    private LuaLiteralExpressionSyntax BuildStringLiteralTokenExpression(SyntaxToken token) {
      if (token.Text.Length > 0 && (token.Text[0] == '@' || token.Text.StartsWith("\"\"\"", StringComparison.Ordinal))) {
        return BuildVerbatimStringExpression(token.ValueText);
      }

      return BuildQuotedStringExpression(token.ValueText);
    }

    // The string as Lua reads it, built from its value: the escapes of a C# literal (\e, \U, \x of one to four digits, \0 before a
    // digit) mean something else, or nothing, in Lua.
    private static LuaIdentifierLiteralExpressionSyntax BuildQuotedStringExpression(string value) {
      return new LuaIdentifierLiteralExpressionSyntax("\"" + Utility.EscapeLuaString(value) + "\"");
    }

    // A string the compiler writes by its value (a constant it folds, a caller's file path) is written for Lua as a literal is.
    private LuaIdentifierLiteralExpressionSyntax BuildStringLiteralExpression(string value) {
      return BuildQuotedStringExpression(value);
    }

    // Lua reads every line end in a long string as \n, so a value with a \r is written as a quoted string.
    private LuaLiteralExpressionSyntax BuildVerbatimStringExpression(string value) {
      if (value.Contains('\r')) {
        return BuildQuotedStringExpression(value);
      }

      return new LuaVerbatimStringLiteralExpressionSyntax(value);
    }

    private LuaExpressionSyntax BuildUtf8StringLiteralExpression(LiteralExpressionSyntax node) {
      string text = node.Token.Text;
      if (text.EndsWith("u8", StringComparison.OrdinalIgnoreCase)) {
        text = text[..^2];
      }

      if (text.Length > 0 && (text[0] == '@' || text.StartsWith("\"\"\"", StringComparison.Ordinal))) {
        return BuildVerbatimStringExpression(node.Token.ValueText);
      }

      return BuildQuotedStringExpression(node.Token.ValueText);
    }

    private enum CallerAttributeKind {
      None,
      Line,
      Member,
      FilePath,
      ArgumentExpression,
    }

    private CallerAttributeKind GetCallerAttributeKind(INamedTypeSymbol symbol) {
      if (symbol.ContainingNamespace.IsRuntimeCompilerServices()) {
        return symbol.Name switch
        {
          "CallerLineNumberAttribute" => CallerAttributeKind.Line,
          "CallerMemberNameAttribute" => CallerAttributeKind.Member,
          "CallerFilePathAttribute" => CallerAttributeKind.FilePath,
          "CallerArgumentExpressionAttribute" => CallerAttributeKind.ArgumentExpression,
          _ => CallerAttributeKind.None
        };
      }
      return CallerAttributeKind.None;
    }

    private CallerAttributeKind GetCallerAttributeKind(IParameterSymbol parameter) {
      foreach (var attribute in parameter.GetAttributes()) {
        var callerKind = GetCallerAttributeKind(attribute.AttributeClass);
        if (callerKind != CallerAttributeKind.None) {
          return callerKind;
        }
      }
      return CallerAttributeKind.None;
    }

    private LuaExpressionSyntax CheckCallerAttribute(IParameterSymbol parameter, SyntaxNode node) {
      var kind = GetCallerAttributeKind(parameter);
      switch (kind) {
        case CallerAttributeKind.Line: {
          var lineSpan = node.SyntaxTree.GetLineSpan(node.Span);
          return lineSpan.StartLinePosition.Line + 1;
        }
        case CallerAttributeKind.Member: {
          string memberName = null;
          FindParent(node, i => {
            switch (i.Kind()) {
              case SyntaxKind.MethodDeclaration: {
                var method = (MethodDeclarationSyntax)i;
                memberName = method.Identifier.ValueText;
                return true;
              }
              case SyntaxKind.PropertyDeclaration: {
                var property = (PropertyDeclarationSyntax)i;
                memberName = property.Identifier.ValueText;
                return true;
              }
              case SyntaxKind.EventDeclaration: {
                var @event = (EventDeclarationSyntax)i;
                memberName = @event.Identifier.ValueText;
                return true;
              }
            }
            return false;
          });
          Contract.Assert(memberName != null);
          return new LuaStringLiteralExpressionSyntax(memberName);
        }
        case CallerAttributeKind.FilePath: {
          return BuildStringLiteralExpression(generator_.RemoveBaseFolder(node.SyntaxTree.FilePath));
        }
        case CallerAttributeKind.ArgumentExpression: {
          var invocation = (InvocationExpressionSyntax)node;
          var text = invocation.ArgumentList.Arguments.FirstOrDefault()?.ToString() ?? string.Empty;
          return new LuaStringLiteralExpressionSyntax(text);
        }
        default:
          return null;
      }
    }

    private bool CheckUsingStaticNameSyntax(ISymbol symbol, NameSyntax node, LuaExpressionSyntax expression, out LuaExpressionSyntax outExpression) {
      bool isUsingStaticName = false;
      if (node.Parent.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
        var memberAccess = (MemberAccessExpressionSyntax)node.Parent;
        if (memberAccess.Expression == node) {
          isUsingStaticName = true;
        }
      } else {
        isUsingStaticName = true;
      }

      if (isUsingStaticName) {
        if (!CurTypeSymbol.IsContainsInternalSymbol(symbol)) {
          var usingStaticType = GetTypeName(symbol.ContainingType);
          // A property or an event keeps being the accessor call it is, with the type before it: an assignment, += or ++ on it
          // reaches its set, add or remove, which a member access around it would hide.
          if (expression is LuaPropertyAdapterExpressionSyntax adapter && adapter.Expression == null) {
            adapter.Update(usingStaticType, false);
            outExpression = adapter;
            return true;
          }
          outExpression = usingStaticType.MemberAccess(expression);
          return true;
        }
      }

      outExpression = null;
      return false;
    }

    private bool MayBeFalse(ExpressionSyntax expression, ITypeSymbol type) {
      bool mayBeFalse = false;
      if (type.IsValueType) {
        if (type.SpecialType == SpecialType.System_Boolean) {
          var constValue = semanticModel_.GetConstantValue(expression);
          if (constValue.HasValue && (bool)constValue.Value) {
            mayBeFalse = false;
          } else {
            mayBeFalse = true;
          }
        }
      }
      return mayBeFalse;
    }

    private bool MayBeNull(ExpressionSyntax expression, ITypeSymbol type) {
      if (expression.IsKind(SyntaxKind.ObjectInitializerExpression)) {
        return false;
      }

      Contract.Assert(type != null);
      bool mayBeNull;
      if (type.IsValueType) {
        // A nullable value is nil when it has none, and a value of a type parameter constrained to struct can be a bool: false.
        mayBeNull = type.IsNullableType() || type.TypeKind == TypeKind.TypeParameter;
      } else if (type.IsStringType()) {
        var constValue = semanticModel_.GetConstantValue(expression);
        if (constValue.HasValue) {
          mayBeNull = false;
        } else {
          if (expression.IsKind(SyntaxKind.InvocationExpression)) {
            var invocation = (InvocationExpressionSyntax)expression;
            if (invocation.Expression.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
              var memberAccess = (MemberAccessExpressionSyntax)invocation.Expression;
              if (memberAccess.Name.Identifier.ValueText == LuaIdentifierNameSyntax.ToStr.ValueText) {
                var typeInfo = semanticModel_.GetTypeInfo(memberAccess.Expression).Type;
                if (typeInfo.SpecialType > SpecialType.System_Object) {
                  return false;
                }
              }
            }
          } else if (expression.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
            var memberAccess = (MemberAccessExpressionSyntax)expression;
            var typeInfo = semanticModel_.GetTypeInfo(memberAccess.Expression).Type;
            if (typeInfo.SpecialType > SpecialType.System_Object) {
              return false;
            }
          }
          mayBeNull = true;
        }
      } else {
        switch (expression.Kind()) {
          case SyntaxKind.ObjectCreationExpression:
          case SyntaxKind.ArrayCreationExpression: {
            mayBeNull = false;
            break;
          }
          default: {
            mayBeNull = true;
            break;
          }
        }
      }
      return mayBeNull;
    }

    private bool MayBeNullOrFalse(ExpressionSyntax conditionalWhenTrue) {
      switch (conditionalWhenTrue.Kind()) {
        case SyntaxKind.NullLiteralExpression:
          return true;

        case SyntaxKind.ParenthesizedLambdaExpression:
        case SyntaxKind.SimpleLambdaExpression:
        case SyntaxKind.AnonymousMethodExpression:
          return false;

        // A method group, by its name or through its class or an object, is made a delegate, and has no type of its own.
        case SyntaxKind.IdentifierName:
        case SyntaxKind.GenericName:
        case SyntaxKind.SimpleMemberAccessExpression:
          var symbol = semanticModel_.GetSymbolInfo(conditionalWhenTrue).Symbol;
          if (symbol != null) {
            if (symbol.Kind == SymbolKind.Method) {
              return false;
            }
          }
          break;
      }

      var type = semanticModel_.GetTypeInfo(conditionalWhenTrue!).Type;
      return MayBeNull(conditionalWhenTrue, type) || MayBeFalse(conditionalWhenTrue, type);
    }

    private bool IsLocalVarExistsInCurMethod(string name) {
      var methodInfo = CurMethodInfoOrNull;
      if (methodInfo != null) {
        var root = methodInfo.Symbol.GetDeclaringSyntaxNode();
        if (IsLocalVarExists(name, root)) {
          return true;
        }
      }
      return false;
    }

    private static bool IsMethodTypeArgument(IMethodSymbol method, ITypeSymbol symbol) {
      if (method.TypeArguments.Length > 0) {
        return method.TypeArguments.Any(symbol.IsTypeParameterExists);
      }

      if (method.MethodKind is MethodKind.LambdaMethod or MethodKind.LocalFunction) {
        if (method.ContainingSymbol is IMethodSymbol containingMethod) {
          return IsMethodTypeArgument(containingMethod, symbol);
        }
      }
      return false;
    }

    private bool IsCurMethodTypeArgument(ITypeSymbol symbol) {
      var methodInfo = CurMethodInfoOrNull;
      if (methodInfo != null) {
        return IsMethodTypeArgument(methodInfo.Symbol, symbol);
      }
      return false;
    }

    private bool IsImportTypeNameEnable(INamedTypeSymbol symbol) {
      if (symbol.IsGenericType) {
        if (symbol.IsTypeParameterExists() && !IsCurMethodTypeArgument(symbol)) {
          return false;
        }
      }

      if (!IsNoneGenericTypeCounter && CurTypeDeclaration?.TypeSymbol?.IsGenericType == true) {
        return false;
      }
      
      return true;
    }

    private void CheckNewPrefix(ref string newPrefix, string prefix) {
      var usingDeclare = CurCompilationUnit.UsingDeclares.Find(i => i.Prefix == prefix);
      if (usingDeclare != null) {
        newPrefix = usingDeclare.NewPrefix;
        return;
      }

      string newName = newPrefix;
      const int kMaxNameLength = 25;
      if (newPrefix.Length > kMaxNameLength) {
        string[] names = prefix.Split('.');
        if (names.Length > 2) {
          string head = names.First();
          string tail = names.Last();
          newName = head + tail;
          if (newName.Length > kMaxNameLength) {
            newName = tail;
          }
        }
      }

      int index = 0;
      while (true) {
        string result = Utility.GetNewIdentifierName(newName, index);
        if (!CurCompilationUnit.UsingDeclares.Exists(i => i.NewPrefix == result)) {
          newPrefix = result;
          return;
        }
        ++index;
      }
    }

    private int MaxUpValueCount {
      get {
        return generator_.GetMethodMaxUpValueCount(CurMethodInfoOrNull?.Symbol);
      }
    }

    private bool IsMoreThanUpValues(object nameStringOrSymbol) {
      if (IsLuaNewest) {
        return false;
      }

      var current = CurFunctionOrNull;
      if (current != null) {
        var upValues = functionUpValues_.GetOrDefault(current);
        if (upValues != null) {
          if (!upValues.Contains(nameStringOrSymbol)) {
            if (upValues.Count >= MaxUpValueCount) {
              upValues.AddMaxSymbol(nameStringOrSymbol);
              return true;
            }
            upValues.Add(nameStringOrSymbol);
          }
        } else {
          upValues = new FunctionUpValuesInfo();
          functionUpValues_.Add(current, upValues);
          upValues.Add(nameStringOrSymbol);
        }
      }
      return false;
    }

    private bool IsMaxUpValues(ISymbol symbol, out bool isNeedImport) {
      isNeedImport = false;
      if (IsLuaNewest) {
        return false;
      }

      var current = CurFunctionOrNull;
      if (current != null) {
        var upValues = functionUpValues_.GetOrDefault(current);
        return upValues != null && upValues.ContainsMaxSymbol(symbol, out isNeedImport);
      }

      return false;
    }

    private bool IsImportFunctionUpValuesMax {
      get {
        const int kMaxCountUpValues = LuaSyntaxNode.kUpvaluesMaxCount - 1;  // System 
        int usingDeclaresCount = CurCompilationUnit.UsingDeclares.Count(i => i.IsFromCode);
        var genericDeclaresCount = CurCompilationUnit.GenericUsingDeclares.Count(i => i.IsFromCode);
        return usingDeclaresCount + genericDeclaresCount >= kMaxCountUpValues;
      }
    }

    private bool AddImport(string prefix, string newPrefix, bool isFromCode) {
      if (CurCompilationUnit.UsingDeclares.Exists(i => i.Prefix == prefix && i.IsFromCode == isFromCode)) {
        if (!IsLuaNewest && IsMoreThanUpValues(newPrefix)) {
          return false;
        }
        return true;
      }

      if (!IsLuaNewest) {
        if (IsImportFunctionUpValuesMax) {
          return false;
        }

        if (IsMoreThanUpValues(newPrefix)) {
          return false;
        }
      }

      CurCompilationUnit.UsingDeclares.Add(new UsingDeclare {
        Prefix = prefix,
        NewPrefix = newPrefix,
        IsFromCode = isFromCode,
      });
      return true;
    }

    internal LuaIdentifierNameSyntax ImportTypeName(string name, INamedTypeSymbol symbol) {
      if (IsImportTypeNameEnable(symbol)) {
        int pos = name.LastIndexOf('.');
        if (pos != -1) {
          string prefix = name[..pos];
          if (prefix != LuaIdentifierNameSyntax.System.ValueText && prefix != LuaIdentifierNameSyntax.Class.ValueText) {
            string newPrefix = prefix.Replace(".", "");
            CheckNewPrefix(ref newPrefix, prefix);
            if (!IsLocalVarExistsInCurMethod(newPrefix)) {
              bool success = AddImport(prefix, newPrefix, generator_.IsFromCode(symbol));
              if (success) {
                string newName = newPrefix + name[pos..];
                return new LuaImportNameSyntax(newName, name);
              }
            }
          }
        }
      }
      return null;
    }

    internal bool AddGenericImport(LuaInvocationExpressionSyntax invocationExpression, string name, List<string> argumentTypeNames, bool isFromCode) {
      if (CurCompilationUnit.GenericUsingDeclares.Exists(i => i.NewName == name)) {
        if (!IsLuaNewest && IsMoreThanUpValues(name)) {
          return false;
        }
        return true;
      }

      if (!IsLuaNewest) {
        if (IsImportFunctionUpValuesMax) {
          return false;
        }

        if (IsMoreThanUpValues(name)) {
          return false;
        }
      }

      CurCompilationUnit.GenericUsingDeclares.Add(new GenericUsingDeclare {
        InvocationExpression = invocationExpression,
        ArgumentTypeNames = argumentTypeNames,
        NewName = name,
        IsFromCode = isFromCode
      });
      return true;
    }

    // Whether a type names a class, struct, interface or enum of the code (Pool<T>, List<Pool<T>>, Pool<T>[]), which may name
    // back the generic type that names it; a library type of type parameters (KeyValuePair<K, V>) names none.
    private bool IsNamingCodeType(ITypeSymbol symbol) {
      switch (symbol) {
        case IArrayTypeSymbol array:
          return IsNamingCodeType(array.ElementType);
        case INamedTypeSymbol named:
          return generator_.IsFromCode(named.OriginalDefinition) || named.TypeArguments.Any(IsNamingCodeType);
        default:
          return false;
      }
    }

    // Whether a type names a generic type of the code with an argument built from type parameters (Pool<List<T>>,
    // Node<T[]>), anywhere in it: made with its type, that one names another such type, and so on without end (Pool<int>
    // names Pool<List<int>>, which names Pool<List<List<int>>>), so it is read where it is used, not set in __imports__.
    private bool IsNamingGrowingType(ITypeSymbol symbol) {
      switch (symbol) {
        case IArrayTypeSymbol array:
          return IsNamingGrowingType(array.ElementType);
        case INamedTypeSymbol named:
          if (generator_.IsFromCode(named.OriginalDefinition) && named.TypeArguments.Any(i => !(i is ITypeParameterSymbol) && i.IsTypeParameterExists())) {
            return true;
          }
          return named.TypeArguments.Any(IsNamingGrowingType) || (named.ContainingType != null && IsNamingGrowingType(named.ContainingType));
        default:
          return false;
      }
    }

    internal void ImportGenericTypeName(ref LuaExpressionSyntax luaExpression, ITypeSymbol symbol) {
      if (!IsNoImportTypeName && !CurTypeSymbol.EQ(symbol) && !IsCurMethodTypeArgument(symbol) && !IsNamingGrowingType(symbol)) {
        var invocationExpression = (LuaInvocationExpressionSyntax)luaExpression;
        string newName = GetGenericTypeImportName(invocationExpression, out var argumentTypeNames);
        bool success = false;
        if (!symbol.IsTypeParameterExists()) {
          if (!IsLocalVarExistsInCurMethod(newName)) {
            success = AddGenericImport(invocationExpression, newName, argumentTypeNames, generator_.IsAbsoluteFromCode(symbol));
          }
        } else {
          success = CurTypeDeclaration.TypeDeclaration.AddGenericImport(invocationExpression, newName, argumentTypeNames, generator_.IsAbsoluteFromCode(symbol), out var declare);
          if (declare != null) {
            declare.IsNamingCodeType = IsNamingCodeType(symbol);
            CheckGenericDeclareTypeArgument(declare, invocationExpression, symbol);
            var definition = symbol.OriginalDefinition as INamedTypeSymbol;
            bool hasAdd = generator_.AddGenericImportDepend(CurTypeDeclaration.TypeSymbol, definition);
            if (hasAdd && CurCompilationUnit.IsUsingDeclareConflict(invocationExpression)) {
              declare.IsFromGlobal = true;
              declare.InvocationExpression = new LuaInvocationExpressionSyntax(
                LuaIdentifierNameSyntax.Global.MemberAccess(invocationExpression.Expression),
                invocationExpression.ArgumentList.Arguments);
            } else if (generator_.IsGenericImportDependExists(CurTypeDeclaration.TypeSymbol, definition)) {
              // The file's local for its namespace may be added after this, by code below (see CheckGenericImportConflicts).
              pendingGenericDeclares_.Add((CurTypeDeclaration.TypeDeclaration, declare));
            }
            if (declare.IsFromGlobal) {
              CurTypeDeclaration.TypeDeclaration.AddGlobalParameter();
            }
          }
        }
        if (success) {
          luaExpression = newName;
        }
      }
    }

    // The generic types a class makes with its own type parameters (Lib.Pair_2(T, ...)), kept in locals of the class it
    // makes, which a class that inherits it makes while the types are defined: before the file's locals for namespaces
    // (local Lib) are set, which happens once every type is defined.
    private readonly List<(LuaTypeDeclarationSyntax TypeDeclaration, GenericUsingDeclare Declare)> pendingGenericDeclares_ = new();

    /// <summary>
    /// Once the whole file is written and its locals for namespaces are known, a generic type that one of them would name
    /// is read from the global table instead (out.Lib.Pair_2(T, ...)), as ImportGenericTypeName does for a local that
    /// already exists when the type is met.
    /// </summary>
    private void CheckGenericImportConflicts() {
      foreach (var (typeDeclaration, declare) in pendingGenericDeclares_) {
        var invocation = declare.InvocationExpression;
        if (CurCompilationUnit.IsUsingDeclareConflict(invocation)) {
          declare.IsFromGlobal = true;
          declare.InvocationExpression = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Global.MemberAccess(invocation.Expression), invocation.ArgumentList.Arguments);
          typeDeclaration.AddGlobalParameter();
        }
      }
      pendingGenericDeclares_.Clear();
    }

    private void CheckGenericDeclareTypeArgument(GenericUsingDeclare declare, LuaInvocationExpressionSyntax invocation, ITypeSymbol symbol) {
      if (declare.IsFromCode) {
        if (symbol is INamedTypeSymbol nameTypeSymbol) {
          int i = 0;
          foreach (var typeArgument in nameTypeSymbol.TypeArguments) {
            if (typeArgument.Kind != SymbolKind.TypeParameter && generator_.IsFromCode(typeArgument)) {
              var argumentExpression = invocation.ArgumentList.Arguments[i];
              if (argumentExpression is LuaIdentifierNameSyntax identifier) {
                string name = identifier.ValueText;
                int j = name.IndexOf('.');
                if (j != -1) {
                  name = name.Substring(0, j);
                }
                if (!CurTypeDeclaration.TypeDeclaration.IsGenericImportExists(name)) {
                  invocation.ArgumentList.Arguments[i] = LuaIdentifierNameSyntax.Global.MemberAccess(identifier);
                  declare.IsFromGlobal = true;
                }
              }
            }
            ++i;
          }
        }
      }
    }

    private static void FillGenericTypeImportName(StringBuilder sb, List<string> argumentTypeNames, LuaInvocationExpressionSyntax invocationExpression) {
      static string CheckLastName(string lastName) {
        return lastName == "Dictionary" ? "Dict" : lastName;
      }
      var identifierName = (LuaIdentifierNameSyntax)invocationExpression.Expression;
      sb.Append(CheckLastName(identifierName.ValueText.LastName()));
      foreach (var argument in invocationExpression.ArgumentList.Arguments) {
        if (argument is LuaIdentifierNameSyntax typeName) {
          string argumentTypeName = typeName.ValueText;
          sb.Append(CheckLastName(argumentTypeName.LastName()));
          argumentTypeNames.Add(argumentTypeName);
        } else {
          FillGenericTypeImportName(sb, argumentTypeNames, (LuaInvocationExpressionSyntax)argument);
        }
      }
    }

    private static string GetGenericTypeImportName(LuaInvocationExpressionSyntax invocationExpression, out List<string> argumentTypeNames) {
      StringBuilder sb = new StringBuilder();
      argumentTypeNames = new List<string>();
      FillGenericTypeImportName(sb, argumentTypeNames, invocationExpression);
      return sb.ToString();
    }

    private LuaIdentifierNameSyntax GetTypeShortName(ISymbol symbol) {
      return generator_.GetTypeShortName(symbol, this);
    }

    private LuaExpressionSyntax GetTypeName(ISymbol symbol) {
      return generator_.GetTypeName(symbol, this);
    }

    private LuaExpressionSyntax GetTypeNameWithoutImport(ISymbol symbol) {
      ++noImportTypeNameCounter_;
      var name = GetTypeName(symbol);
      --noImportTypeNameCounter_;
      return name;
    }

    private LuaExpressionSyntax GetTypeNameOfMetadata(ISymbol symbol) {
      ++metadataTypeNameCounter_;
      var name = GetTypeNameWithoutImport(symbol);
      --metadataTypeNameCounter_;
      return name;
    }

    private LuaExpressionSyntax BuildFieldOrPropertyMemberAccessExpression(LuaExpressionSyntax expression, LuaExpressionSyntax name, bool isStatic) {
      if (name is LuaPropertyTemplateExpressionSyntax propertyTemplate) {
        var getExpression = propertyTemplate.GetTemplate != null
          ? (LuaCodeTemplateExpressionSyntax)BuildCodeTemplateExpression(propertyTemplate.GetTemplate, new LuaSymbolNameSyntax(expression))
          : null;
        propertyTemplate.Update(expression, getExpression);
        return propertyTemplate;
      }

      if (name is LuaPropertyAdapterExpressionSyntax propertyMethod) {
        var arguments = propertyMethod.ArgumentList.Arguments;
        if (arguments.Count == 1) {
          if (arguments[0] == LuaIdentifierNameSyntax.This) {
            propertyMethod.ArgumentList.Arguments[0] = expression;
          }
        } else {
          propertyMethod.Update(expression, !isStatic);
        }
        return propertyMethod;
      }

      return expression.MemberAccess(name);
    }

    public override LuaSyntaxNode VisitAttributeList(AttributeListSyntax node) {
      throw new InvalidOperationException();
    }

    public override LuaSyntaxNode VisitAttributeArgument(AttributeArgumentSyntax node) {
      throw new InvalidOperationException();
    }

    public override LuaSyntaxNode VisitNameColon(NameColonSyntax node) {
      throw new InvalidOperationException();
    }

    public override LuaSyntaxNode VisitAttributeArgumentList(AttributeArgumentListSyntax node) {
      throw new InvalidOperationException();
    }

    public override LuaSyntaxNode VisitNameEquals(NameEqualsSyntax node) {
      return node.Name.Accept(this);
    }

    private LuaInvocationExpressionSyntax BuildObjectCreationInvocation(IMethodSymbol symbol, LuaExpressionSyntax expression) {
      int constructorIndex = GetConstructorIndex(symbol);
      if (constructorIndex > 1) {
        return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.SystemNew, expression, constructorIndex.ToString(CultureInfo.InvariantCulture));
      }
      return new LuaInvocationExpressionSyntax(expression);
    }

    public override LuaSyntaxNode VisitAttribute(AttributeSyntax node) {
      var symbol = (IMethodSymbol)semanticModel_.GetSymbolInfo(node.Name).Symbol;
      INamedTypeSymbol typeSymbol = symbol.ContainingType;
      if (!generator_.IsExportAttribute(typeSymbol)) {
        return null;
      }

      var expression = GetTypeNameWithoutImport(typeSymbol);
      LuaInvocationExpressionSyntax invocation = BuildObjectCreationInvocation(symbol, expression);

      if (node.ArgumentList != null) {
        List<LuaExpressionSyntax> arguments = new List<LuaExpressionSyntax>();
        var initializers = new List<(LuaExpressionSyntax Name, LuaExpressionSyntax Expression)>();
        var argumentNodeInfos = new List<(NameColonSyntax, ExpressionSyntax)>();

        foreach (var argumentNode in node.ArgumentList.Arguments) {
          var argumentExpression = argumentNode.Expression.AcceptExpression(this);
          if (argumentNode.NameEquals == null) {
            if (argumentNode.NameColon != null) {
              string name = argumentNode.NameColon.Name.Identifier.ValueText;
              int index = symbol.Parameters.IndexOf(i => i.Name == name);
              Contract.Assert(index != -1);
              arguments.AddAt(index, argumentExpression);
            } else {
              arguments.Add(argumentExpression);
            }
          } else {
            var name = argumentNode.NameEquals.AcceptExpression(this);
            initializers.Add((name, argumentExpression));
          }
        }

        CheckInvocationDefaultArguments(symbol, symbol.Parameters, arguments, argumentNodeInfos, node, false);
        invocation.AddArguments(arguments);

        if (initializers.Count == 0) {
          return invocation;
        }

        LuaFunctionExpressionSyntax function = new LuaFunctionExpressionSyntax();
        PushFunction(function);
        var temp = GetTempIdentifier();
        function.AddParameter(temp);

        foreach (var (name, initializerExpression) in initializers) {
          var memberAccess = BuildFieldOrPropertyMemberAccessExpression(temp, name, false);
          var assignmentExpression = BuildLuaSimpleAssignmentExpression(memberAccess, initializerExpression);
          function.AddStatement(assignmentExpression);
        }

        PopFunction();
        return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Apply, invocation, function);
      }

      return invocation;
    }

    private List<LuaExpressionSyntax> BuildAttributes(SyntaxList<AttributeListSyntax> attributeLists) {
      var expressions = new List<LuaExpressionSyntax>();
      var attributes = attributeLists.SelectMany(i => i.Attributes);
      foreach (var node in attributes) {
        // `MethodImplAttribute` is a compile-only hint with no runtime meaning in Lua and
        // is not defined by CoreSystem, so skip it to avoid emitting a reference to an
        // undefined symbol in the generated metadata.
        if (semanticModel_.GetTypeInfo(node.Name).Type is INamedTypeSymbol attributeType && attributeType.IsMethodImplAttribute()) {
          continue;
        }
        var expression = node.AcceptExpression(this);
        if (expression != null) {
          expressions.Add(expression);
        }
      }
      return expressions;
    }

    private static IParameterSymbol GetParameterSymbol(IMethodSymbol symbol, ArgumentSyntax argument) {
      IParameterSymbol parameter;
      if (argument.NameColon != null) {
        parameter = symbol.Parameters.First(i => i.Name == argument.NameColon.Name.Identifier.ValueText);
      } else {
        var argumentList = (ArgumentListSyntax)argument.Parent;
        int index = argumentList.Arguments.IndexOf(argument);
        parameter = symbol.Parameters.GetOrDefault(index);
      }
      return parameter;
    }

    // The expression whose value is stored where node is read: node itself, the member access it names (h.Value), and
    // what only passes that value on (parentheses, either result of ?: and ??, a switch expression's arm, a trailing !).
    private static SyntaxNode GetStoredValue(ExpressionSyntax node) {
      SyntaxNode value = node;
      if (value.Parent is MemberAccessExpressionSyntax memberAccess && memberAccess.Name == value) {
        value = memberAccess;
      }
      while (true) {
        var parent = value.Parent;
        bool passesOn = parent.Kind() switch {
          SyntaxKind.ParenthesizedExpression or SyntaxKind.SuppressNullableWarningExpression or SyntaxKind.CoalesceExpression => true,
          SyntaxKind.ConditionalExpression => ((ConditionalExpressionSyntax)parent).Condition != value,
          SyntaxKind.SwitchExpressionArm => ((SwitchExpressionArmSyntax)parent).Expression == value,
          _ => false,
        };
        if (!passesOn) {
          return value;
        }
        value = parent.IsKind(SyntaxKind.SwitchExpressionArm) ? parent.Parent : parent;
      }
    }

    // A type parameter that may be a struct (not held to a class) is copied where a struct is; the core copies only a struct.
    private void CheckValueTypeClone(ITypeSymbol typeSymbol, ExpressionSyntax node, ref LuaExpressionSyntax expression, bool isPropertyField = false) {
      bool isMaybeStruct = typeSymbol.IsCustomValueType() || typeSymbol is ITypeParameterSymbol { IsReferenceType: false };
      if (isMaybeStruct && !generator_.IsReadOnlyStruct(typeSymbol) && !typeSymbol.IsNullableWithBasicElementType() && expression is not LuaPropertyTemplateExpressionSyntax) {
        bool need = false;
        if (isPropertyField) {
          if (!node.Parent.IsKind(SyntaxKind.NameEquals)) {
            need = true;
            SyntaxNode current = node;
            while (true) {
              var parent = current.Parent;
              var kind = parent.Kind();
              if (kind.IsAssignment()) {
                var assignment = (AssignmentExpressionSyntax)parent;
                if (assignment.Left == current) {
                  need = false;
                }
                break;
              }

              if (kind == SyntaxKind.SimpleMemberAccessExpression) {
                current = parent;
              } else {
                break;
              }
            }
          }
        } else {
          var value = GetStoredValue(node);
          switch (value.Parent.Kind()) {
            case SyntaxKind.Argument: {
              var argument = (ArgumentSyntax)value.Parent;
              switch (argument.RefKindKeyword.Kind()) {
                case SyntaxKind.RefKeyword:
                case SyntaxKind.OutKeyword:
                case SyntaxKind.InKeyword: {
                  return;
                }
              }

              if (argument.Parent.IsKind(SyntaxKind.ArgumentList)) {
                if (semanticModel_.GetSymbolInfo(argument.Parent.Parent).Symbol is IMethodSymbol symbol) {
                  // A delegate's call is a call of the map's own code, whatever library declares the delegate.
                  if (generator_.IsFromAssembly(symbol) && !symbol.ContainingType.IsCollectionType() && symbol.MethodKind != MethodKind.DelegateInvoke) {
                    break;
                  }

                  var parameter = GetParameterSymbol(symbol, argument);
                  if (parameter is { RefKind: RefKind.In }) {
                    break;
                  }

                  // A value of a type parameter given to a method of the map's own that only reads its parameter needs no
                  // copy: where the method keeps or gives back the value, that is a copy site of its own.
                  if (typeSymbol is ITypeParameterSymbol && parameter != null && IsParameterOnlyRead(parameter.OriginalDefinition)) {
                    break;
                  }
                }
              }
              need = true;
              break;
            }
            case SyntaxKind.ReturnStatement when typeSymbol is ITypeParameterSymbol && IsFreshLocalOnlyRead(value): {
              break;
            }
            case SyntaxKind.AnonymousObjectMemberDeclarator:
            case SyntaxKind.ReturnStatement:
            case SyntaxKind.YieldReturnStatement:
            case SyntaxKind.ArrowExpressionClause:
            case SyntaxKind.CollectionInitializerExpression:
            case SyntaxKind.ComplexElementInitializerExpression:
            case SyntaxKind.ArrayInitializerExpression:
            case SyntaxKind.ExpressionElement: {
              need = true;
              break;
            }
            case SyntaxKind.SimpleLambdaExpression:
            case SyntaxKind.ParenthesizedLambdaExpression: {
              need = ((LambdaExpressionSyntax)value.Parent).Body == value;
              break;
            }
            case SyntaxKind.SimpleAssignmentExpression: {
              var assignment = (AssignmentExpressionSyntax)value.Parent;
              need = assignment.Right == value && !assignment.Left.Kind().IsTupleDeclaration();
              break;
            }
            case SyntaxKind.EqualsValueClause: {
              need = true;
              break;
            }
          }
        }

        if (need) {
          expression = typeSymbol is ITypeParameterSymbol { IsValueType: false } typeParameter
            ? BuildTypeParameterClone(typeParameter, node, expression)
            : BuildValueTypeClone(typeSymbol, expression);
        }
      }
    }

    // A value of a type parameter that may be a struct: the core copies it when it is a struct and its type argument is one
    // too (an interface or object as the type argument holds a struct by reference, as a box). Most values are numbers,
    // strings or objects, so a variable is tested where it stands, and only a struct pays a call:
    // (type(v) == "table" and v.class == "S") and System.Nullable.clone(v, T) or v. A value that is no plain name, or a
    // member whose code has a name type that could hide Lua's, keeps the call.
    private LuaExpressionSyntax BuildTypeParameterClone(ITypeParameterSymbol typeParameter, ExpressionSyntax node, LuaExpressionSyntax expression) {
      var copy = LuaIdentifierNameSyntax.NullableClone.Invocation(expression, GetTypeName(typeParameter));
      if (expression is not LuaIdentifierNameSyntax { ValueText: var name } || !SyntaxFacts.IsValidIdentifier(name) || !IsLuaTypeFunctionSeen(node)) {
        return copy;
      }
      var isStruct = new LuaInvocationExpressionSyntax((LuaIdentifierNameSyntax)"type", expression).EqualsEquals(new LuaStringLiteralExpressionSyntax("table"))
        .And(expression.MemberAccess(LuaIdentifierNameSyntax.Class).EqualsEquals(new LuaStringLiteralExpressionSyntax("S")));
      return isStruct.Parenthesized().And(copy).Or(expression).Parenthesized();
    }

    private readonly Dictionary<IParameterSymbol, bool> parameterOnlyRead_ = new(SymbolEqualityComparer.Default);

    // Whether the code of a method, local function or lambda of the map's own only reads a by-value parameter: each use of
    // it is an argument (not ref, out or in), a value returned, kept or compared, or a member read that is no call and no
    // assignment. A call of a method on it, a member set, ++, a pattern, a cast and every other use may change the value
    // (or keep it under another name), so the caller copies it.
    private bool IsParameterOnlyRead(IParameterSymbol parameter) {
      // An override, which another body may stand for, is not looked into.
      if (parameter.RefKind != RefKind.None || parameter.ContainingSymbol is IMethodSymbol { IsVirtual: true } or IMethodSymbol { IsAbstract: true } or IMethodSymbol { IsOverride: true }) {
        return false;
      }
      if (!parameterOnlyRead_.TryGetValue(parameter, out bool onlyRead)) {
        onlyRead = false;
        if (parameter.DeclaringSyntaxReferences.Length == 1 && parameter.DeclaringSyntaxReferences[0].GetSyntax() is ParameterSyntax declaration
          && (declaration.Parent is SimpleLambdaExpressionSyntax ? declaration.Parent : declaration.Parent?.Parent) is { } owner
          && owner is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or LambdaExpressionSyntax) {
          var model = semanticModel_.SyntaxTree == owner.SyntaxTree ? semanticModel_ : semanticModel_.Compilation.GetSemanticModel(owner.SyntaxTree);
          onlyRead = owner.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(i => i.Identifier.ValueText == parameter.Name && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(i).Symbol, parameter))
            .All(IsOnlyRead);
        }
        parameterOnlyRead_[parameter] = onlyRead;
      }
      return onlyRead;
    }

    // A local returned with no copy: it was given a value no one else holds (a new object, or what a method of the map's
    // own gives back, which that method copied), is never set again, is only read (see IsOnlyRead) and is not used in a
    // lambda or local function, so nothing holds it once the method returns.
    private bool IsFreshLocalOnlyRead(SyntaxNode value) {
      if (value is not IdentifierNameSyntax identifier || semanticModel_.GetSymbolInfo(identifier).Symbol is not ILocalSymbol local
        || local.DeclaringSyntaxReferences.Length != 1 || local.DeclaringSyntaxReferences[0].GetSyntax() is not VariableDeclaratorSyntax { Initializer.Value: var initializer }) {
        return false;
      }
      bool isFresh = initializer switch {
        BaseObjectCreationExpressionSyntax => true,
        InvocationExpressionSyntax invocation => semanticModel_.GetSymbolInfo(invocation).Symbol is IMethodSymbol { ReturnsByRef: false, ReturnsByRefReadonly: false } method
          && method.MethodKind is MethodKind.Ordinary or MethodKind.LocalFunction && generator_.IsFromCode(method),
        _ => false,
      };
      if (!isFresh) {
        return false;
      }
      var declarator = (VariableDeclaratorSyntax)local.DeclaringSyntaxReferences[0].GetSyntax();
      var owner = declarator.Ancestors().FirstOrDefault(i => i is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax);
      if (owner == null) {
        return false;
      }
      return owner.DescendantNodes().OfType<IdentifierNameSyntax>()
        .Where(i => i.Identifier.ValueText == local.Name && SymbolEqualityComparer.Default.Equals(semanticModel_.GetSymbolInfo(i).Symbol, local))
        .All(i => IsOnlyRead(i) && i.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax) == owner);
    }

    private static bool IsOnlyRead(ExpressionSyntax use) {
      while (use.Parent is ParenthesizedExpressionSyntax parenthesized) {
        use = parenthesized;
      }
      switch (use.Parent) {
        case ArgumentSyntax argument:
          return argument.RefKindKeyword.IsKind(SyntaxKind.None);
        case ReturnStatementSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax or InterpolationSyntax:
          return true;
        case AssignmentExpressionSyntax assignment:
          return assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) && assignment.Right == use;
        case BinaryExpressionSyntax binary:
          return binary.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression or SyntaxKind.AddExpression;
        case MemberAccessExpressionSyntax memberAccess when memberAccess.Expression == use:
          // A field or property read, not a method called on the value nor a member set or stepped.
          return memberAccess.Parent switch {
            InvocationExpressionSyntax invocation when invocation.Expression == memberAccess => false,
            AssignmentExpressionSyntax assignment when assignment.Left == memberAccess => false,
            PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax => false,
            MemberAccessExpressionSyntax or ElementAccessExpressionSyntax => false,
            ArgumentSyntax argument => argument.RefKindKeyword.IsKind(SyntaxKind.None),
            _ => true,
          };
        default:
          return false;
      }
    }

    // Whether Lua's type is seen where the node is: no member of the type (or of one it is nested in) and no name in the
    // member's code is called type.
    private bool IsLuaTypeFunctionSeen(SyntaxNode node) {
      const string kType = "type";
      if (IsTypeChunkLocalName(kType)) {
        return false;
      }
      var root = (SyntaxNode)node.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? node.SyntaxTree.GetRoot();
      return !GetIdentifierNames(root).Contains(kType);
    }

    // A type parameter held to struct may be a number, which has no copy to make; the core's clone gives it back.
    // The elements of a collection that is copied, copied as well, when they are structs the code changes in place: in Lua a copy of
    // the collection holds the same tables, where in C# each element is a value of its own. A struct nothing changes is left shared.
    private LuaExpressionSyntax CloneElements(LuaExpressionSyntax source, ITypeSymbol collectionType) {
      ITypeSymbol element = collectionType switch {
        IArrayTypeSymbol array => array.ElementType,
        INamedTypeSymbol named => (named.IsGenericIEnumerableType() ? named : named.AllInterfaces.FirstOrDefault(i => i.IsGenericIEnumerableType()))?.TypeArguments[0],
        _ => null,
      };
      if (element == null || !generator_.StructMutation.IsChanged(element)) {
        return source;
      }
      var function = new LuaFunctionExpressionSyntax();
      LuaIdentifierNameSyntax parameter = "x";
      function.AddParameter(parameter);
      function.AddStatement(new LuaReturnStatementSyntax(BuildValueTypeClone(element, parameter)));
      LuaExpressionSyntax copy = new LuaInvocationExpressionSyntax((LuaIdentifierNameSyntax)"System.Linq.Enumerable.Select", source, function, GetTypeName(element));
      // An array stays an array and a List a List, for the method called on it next.
      if (collectionType is IArrayTypeSymbol) {
        copy = new LuaInvocationExpressionSyntax((LuaIdentifierNameSyntax)"System.Linq.Enumerable.ToArray", copy);
      } else if (collectionType is INamedTypeSymbol { Name: "List", IsGenericType: true }) {
        copy = new LuaInvocationExpressionSyntax((LuaIdentifierNameSyntax)"System.Linq.Enumerable.ToList", copy);
      }
      return copy;
    }

    // The receiver of a call that copies the collection (ToArray, ToList, Clone, GetRange of the library) holds the copies of the elements.
    private LuaExpressionSyntax CloneElementsOfCopy(IMethodSymbol symbol, ExpressionSyntax receiver, LuaExpressionSyntax lua) {
      if (symbol.Name is "ToArray" or "ToList" or "Clone" or "GetRange" && !generator_.IsFromCode(symbol) && semanticModel_.GetTypeInfo(receiver).Type is { } receiverType) {
        return CloneElements(lua, receiverType);
      }
      return lua;
    }

    // A value C# gives as a copy that a method called on it changes only the copy of: what an indexer that is no array's, a property
    // or a call gives back, and a foreach variable. An array's element, a field and a local are variables.
    private bool IsStructTemporary(ExpressionSyntax expression) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      switch (expression) {
        case ElementAccessExpressionSyntax elementAccess:
          return semanticModel_.GetTypeInfo(elementAccess.Expression).Type is not IArrayTypeSymbol
            && semanticModel_.GetSymbolInfo(elementAccess).Symbol is IPropertySymbol { ReturnsByRef: false, ReturnsByRefReadonly: false };
        case InvocationExpressionSyntax invocation:
          return semanticModel_.GetSymbolInfo(invocation).Symbol is IMethodSymbol { ReturnsByRef: false, ReturnsByRefReadonly: false };
        case IdentifierNameSyntax identifier:
          return semanticModel_.GetSymbolInfo(identifier).Symbol is ILocalSymbol { DeclaringSyntaxReferences.Length: 1 } local
            && local.DeclaringSyntaxReferences[0].GetSyntax() is ForEachStatementSyntax;
        case MemberAccessExpressionSyntax memberAccess:
          return semanticModel_.GetSymbolInfo(memberAccess).Symbol is IPropertySymbol { ReturnsByRef: false, ReturnsByRefReadonly: false };
        default:
          return false;
      }
    }

    // A method group given as a delegate, of a method that takes a struct the code changes in place and changes or keeps it: the
    // caller of a delegate gives no copy, where a call of the method itself is given one.
    private LuaExpressionSyntax CloneStructParameters(IMethodSymbol symbol, LuaExpressionSyntax function) {
      if (!generator_.IsFromCode(symbol)) {
        return function;
      }
      var parameters = symbol.OriginalDefinition.Parameters;
      var cloned = parameters.Select(i => i.RefKind == RefKind.None && generator_.StructMutation.IsChanged(i.Type) && !IsParameterOnlyRead(i)).ToArray();
      if (!cloned.Contains(true)) {
        return function;
      }
      var inner = new LuaFunctionExpressionSyntax();
      LuaIdentifierNameSyntax target = "f";
      inner.AddParameter(target);
      var outer = new LuaFunctionExpressionSyntax();
      var names = parameters.Select((_, i) => (LuaIdentifierNameSyntax)("p" + (i + 1))).ToList();
      names.ForEach(outer.AddParameter);
      var call = new LuaInvocationExpressionSyntax(target);
      for (int i = 0; i < names.Count; ++i) {
        call.AddArgument(cloned[i] ? BuildValueTypeClone(parameters[i].Type, names[i]) : names[i]);
      }
      outer.AddStatement(new LuaReturnStatementSyntax(call));
      inner.AddStatement(new LuaReturnStatementSyntax(outer));
      return new LuaInvocationExpressionSyntax(inner.Parenthesized(), function);
    }

    private static LuaExpressionSyntax BuildValueTypeClone(ITypeSymbol typeSymbol, LuaExpressionSyntax expression) {
      return typeSymbol.IsNullableType() || typeSymbol.TypeKind == TypeKind.TypeParameter
        ? LuaIdentifierNameSyntax.NullableClone.Invocation(expression)
        : expression.MemberAccess(LuaIdentifierNameSyntax.Clone, true).Invocation();
    }

    private LuaDocumentStatement BuildDocumentationComment(CSharpSyntaxNode node) {
      foreach (var trivia in node.GetLeadingTrivia()) {
        if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)) {
          string triviaText = trivia.ToString();
          if (!string.IsNullOrWhiteSpace(triviaText)) {
            return new LuaDocumentStatement(triviaText);
          }
        }
      }
      return null;
    }

    private LuaExpressionSyntax BuildInheritTypeName(ITypeSymbol baseType) {
      return GetTypeNameWithoutImport(baseType);
    }

    private LuaExpressionSyntax GetRecordInterfaceTypeName(INamedTypeSymbol recordType) {
      return BuildInheritTypeName(recordType.Interfaces[0]);
    }

    public override LuaSyntaxNode VisitTypeParameterList(TypeParameterListSyntax node) {
      var parameterList = new LuaParameterListSyntax();
      foreach (var typeParameter in node.Parameters) {
        var typeIdentifier = typeParameter.Accept<LuaIdentifierNameSyntax>(this);
        parameterList.Parameters.Add(typeIdentifier);
      }
      return parameterList;
    }

    private void FillExternalTypeParameters(List<LuaIdentifierNameSyntax> typeParameters, INamedTypeSymbol typeSymbol) {
      var externalType = typeSymbol.ContainingType;
      if (externalType != null) {
        FillExternalTypeParameters(typeParameters, externalType);
        foreach (var typeParameterSymbol in externalType.TypeParameters) {
          LuaIdentifierNameSyntax identifierName = typeParameterSymbol.Name;
          typeParameters.Add(identifierName);
        }
      }
    }

    private void BuildTypeParameters(INamedTypeSymbol typeSymbol, TypeDeclarationSyntax node, LuaTypeDeclarationSyntax typeDeclaration) {
      var typeParameters = new List<LuaIdentifierNameSyntax>();
      FillExternalTypeParameters(typeParameters, typeSymbol);
      if (node.TypeParameterList != null) {
        var parameterList = node.TypeParameterList.Accept<LuaParameterListSyntax>(this);
        typeParameters.AddRange(parameterList.Parameters);
      }
      typeDeclaration.AddTypeParameters(typeParameters);
    }

    private LuaIdentifierNameSyntax GetMemberName(ISymbol symbol) {
      // A record's own Equals, == and != are the core's (System.RecordType), which every record inherits under their plain
      // names; a derived record's would be numbered as overloads (Equals1, op_Equality1), which nothing has.
      // So is its Deconstruct, which reads the record's own members (__members__): a derived record's is no Deconstruct1.
      if (symbol is IMethodSymbol { IsImplicitlyDeclared: true, Name: "Equals" or "op_Equality" or "op_Inequality" or "Deconstruct" } && symbol.ContainingType.IsRecord) {
        return symbol.Name;
      }
      return generator_.GetMemberName(symbol);
    }

    private LuaIdentifierNameSyntax AddInnerName(ISymbol symbol) {
      return generator_.AddInnerName(symbol);
    }

    private void TryRemoveNilArgumentsAtTail(ISymbol symbol, List<LuaExpressionSyntax> arguments) {
      if (arguments.Count > 0) {
        if (generator_.IsFromLuaModule(symbol)) {
          arguments.RemoveNilAtTail();
        }
      }
    }

    private void PushChecked(bool isChecked) {
      checks_.Push(isChecked);
    }

    private void PopChecked() {
      checks_.Pop();
    }

    private bool IsCurChecked {
      get {
        if (checks_.Count > 0) {
          return checks_.Peek();
        }
        return generator_.IsCheckedOverflow;
      }
    }

    private LuaExpressionSyntax VisitExpression(ExpressionSyntax node) {
      if (stableTargets_.Count > 0 && stableTargets_.TryGetValue(node, out var stableTarget)) {
        return CloneTarget(stableTarget);
      }

      var luaExpression = node.AcceptExpression(this);
      CheckConversion(node, ref luaExpression);
      return luaExpression;
    }

    private void CheckConversion(ExpressionSyntax node, ref LuaExpressionSyntax expression) {
      if (semanticModel_.IsUserConversion(node, out var methodSymbol)) {
        CheckUserConversionFloatArgument(node, methodSymbol, ref expression);
        expression = BuildConversionExpression(methodSymbol, expression);
        return;
      }
      CheckFloatConversion(node, ref expression);
      // Roslyn 5.x reclassified the implicit T[] -> Span<T>/ReadOnlySpan<T> conversion so that it
      // is no longer reported as a user-defined conversion. Emit an explicit span construction so
      // the generated code passes a real Span/ReadOnlySpan instead of a bare array, which would
      // otherwise crash the runtime (e.g. MemoryExtensions.Contains called on an array).
      var typeInfo = semanticModel_.GetTypeInfo(node);
      if (IsSpanConstructionConversion(typeInfo.Type, typeInfo.ConvertedType)) {
        expression = BuildSpanConstructionExpression(typeInfo.ConvertedType, expression);
      }
    }

    private static bool IsSpanConstructionConversion(ITypeSymbol originalType, ITypeSymbol convertedType) {
      return originalType is IArrayTypeSymbol && convertedType.IsSpanOrReadOnlySpan();
    }

    private LuaExpressionSyntax BuildSpanConstructionExpression(ITypeSymbol convertedType, LuaExpressionSyntax expression) {
      var typeExpression = GetTypeName(convertedType);
      var ctorArray = typeExpression.MemberAccess("ctorArray");
      return new LuaInvocationExpressionSyntax(ctorArray, expression);
    }

    // An integer made a float or double, as it is by being assigned, returned or given to a parameter of that type: Lua keeps an
    // integer value as an integer, and does integer arithmetic on it.
    private void CheckFloatConversion(ExpressionSyntax node, ref LuaExpressionSyntax expression) {
      var typeInfo = semanticModel_.GetTypeInfo(node);
      var type = typeInfo.Type;
      var convertedType = typeInfo.ConvertedType;
      if (type == null || convertedType == null || type.EQ(convertedType)) {
        return;
      }

      bool isNullable = type.IsNullableType() || convertedType.IsNullableType();
      var from = type.IsNullableType() ? type.NullableElementType() : type;
      var to = convertedType.IsNullableType() ? convertedType.NullableElementType() : convertedType;
      if (!from.IsCastIntegerType() || !to.IsDoubleOrFloatType(false)) {
        return;
      }

      // Beside a float in an arithmetic operator or a comparison, the integer is made a float by Lua.
      if (IsFloatOperand(node)) {
        return;
      }

      var constValue = semanticModel_.GetConstantValue(node);
      if (constValue.HasValue && constValue.Value != null) {
        expression = to.SpecialType == SpecialType.System_Single
          ? new LuaFloatLiteralExpressionSyntax(Convert.ToSingle(constValue.Value, CultureInfo.InvariantCulture), true)
          : new LuaDoubleLiteralExpressionSyntax(Convert.ToDouble(constValue.Value, CultureInfo.InvariantCulture), true);
        return;
      }

      if (isNullable) {
        expression = BuildNullableCastExpression(expression, type, convertedType) ?? expression;
      } else {
        expression = BuildFloatFromIntegerExpression(expression);
      }
    }

    // A user-defined operator is a call: its float parameter gets the integer as it is, so it is made a float as for any call.
    private bool IsFloatOperand(ExpressionSyntax node) {
      if (node.Parent is BinaryExpressionSyntax or AssignmentExpressionSyntax
        && semanticModel_.GetSymbolInfo(node.Parent).Symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator }) {
        return false;
      }

      switch (node.Parent) {
        case BinaryExpressionSyntax binary:
          return binary.Kind() is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.MultiplyExpression
            or SyntaxKind.DivideExpression or SyntaxKind.ModuloExpression or SyntaxKind.LessThanExpression
            or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression
            or SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression;
        case AssignmentExpressionSyntax assignment:
          return assignment.Right == node && assignment.Kind() is SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression
            or SyntaxKind.MultiplyAssignmentExpression or SyntaxKind.DivideAssignmentExpression or SyntaxKind.ModuloAssignmentExpression;
        default:
          return false;
      }
    }

    // A user-defined conversion that takes a float or double, given an integer (Metres m = 50000), gets it made a float
    // first, as C# converts it before the call.
    private void CheckUserConversionFloatArgument(ExpressionSyntax node, IMethodSymbol methodSymbol, ref LuaExpressionSyntax expression) {
      var from = semanticModel_.GetTypeInfo(node).Type;
      if (from == null || methodSymbol.Parameters.Length != 1 || !methodSymbol.Parameters[0].Type.IsDoubleOrFloatType(false)) {
        return;
      }
      if (from.TypeKind == TypeKind.Enum) {
        expression = BuildEnumCastExpression(expression, from, methodSymbol.Parameters[0].Type) ?? expression;
        return;
      }
      if (!from.IsCastIntegerType()) {
        return;
      }
      var constValue = semanticModel_.GetConstantValue(node);
      if (constValue.HasValue && constValue.Value != null) {
        expression = methodSymbol.Parameters[0].Type.SpecialType == SpecialType.System_Single
          ? new LuaFloatLiteralExpressionSyntax(Convert.ToSingle(constValue.Value, CultureInfo.InvariantCulture), true)
          : new LuaDoubleLiteralExpressionSyntax(Convert.ToDouble(constValue.Value, CultureInfo.InvariantCulture), true);
      } else {
        expression = BuildFloatFromIntegerExpression(expression);
      }
    }

    private static LuaExpressionSyntax BuildFloatFromIntegerExpression(LuaExpressionSyntax expression) {
      return expression.Binary(LuaSyntaxNode.Tokens.Plus, LuaNumberLiteralExpressionSyntax.ZeroFloat).Parenthesized();
    }

    private LuaExpressionSyntax GetOperatorMemberAccessExpression(IMethodSymbol methodSymbol) {
      var methodName = GetMemberName(methodSymbol);
      if (CurTypeSymbol.EQ(methodSymbol.ContainingType)) {
        return methodName;
      }

      if (CurTypeSymbol.IsContainsInternalSymbol(methodSymbol)) {
        if (CurTypeSymbol.GetMembers(methodSymbol.Name).IsEmpty) {
          return methodName;
        }
      }

      var typeName = GetTypeName(methodSymbol.ContainingType);
      return typeName.MemberAccess(methodName);
    }

    private LuaExpressionSyntax BuildConversionExpression(IMethodSymbol methodSymbol, LuaExpressionSyntax expression) {
      var codeTemplate = XmlMetaProvider.GetMethodCodeTemplate(methodSymbol);
      if (codeTemplate != null) {
        return BuildCodeTemplateExpression(codeTemplate, null, new[] { expression }, null);
      }

      var memberAccess = GetOperatorMemberAccessExpression(methodSymbol);
      return new LuaInvocationExpressionSyntax(memberAccess, expression);
    }

    private LuaExpressionSyntax GetUserDefinedOperatorExpression(IMethodSymbol methodSymbol, ExpressionSyntax argument) {
      return GetUserDefinedOperatorExpression(methodSymbol, new Func<LuaExpressionSyntax>[] {
        () => VisitExpression(argument),
      });
    }

    private LuaExpressionSyntax GetUserDefinedOperatorExpression(IMethodSymbol methodSymbol, ExpressionSyntax left, ExpressionSyntax right) {
      return GetUserDefinedOperatorExpression(methodSymbol, new Func<LuaExpressionSyntax>[] {
        () => VisitExpression(left),
        () => VisitExpression(right)
      });
    }

    private LuaExpressionSyntax GetUserDefinedOperatorExpression(ExpressionSyntax node, LuaExpressionSyntax left, LuaExpressionSyntax right) {
      return GetUserDefinedOperatorExpression(node, new Func<LuaExpressionSyntax>[] {
        () => left,
        () => right
      });
    }

    private bool IsUserDefinedOperator(ExpressionSyntax node, out IMethodSymbol methodSymbol) {
      methodSymbol = (IMethodSymbol)semanticModel_.GetSymbolInfo(node).Symbol;
      if (methodSymbol != null) {
        var typeSymbol = methodSymbol.ContainingType;
        if (typeSymbol != null) {
          if (typeSymbol.TypeKind != TypeKind.Enum
            && typeSymbol.TypeKind != TypeKind.Delegate
            && (typeSymbol.SpecialType is SpecialType.None or SpecialType.System_DateTime)) {
            return true;
          }
        }
      }
      return false;
    }

    private LuaExpressionSyntax GetUserDefinedOperatorExpression(IMethodSymbol methodSymbol, IEnumerable<Func<LuaExpressionSyntax>> arguments) {
      var codeTemplate = XmlMetaProvider.GetMethodCodeTemplate(methodSymbol);
      if (codeTemplate != null) {
        return InternalBuildCodeTemplateExpression(codeTemplate, null, arguments, null);
      }
      var memberAccess = GetOperatorMemberAccessExpression(methodSymbol);
      return new LuaInvocationExpressionSyntax(memberAccess, arguments.Select(i => i()));
    }

    private LuaExpressionSyntax GetUserDefinedOperatorExpression(ExpressionSyntax node, IEnumerable<Func<LuaExpressionSyntax>> arguments) {
      if (IsUserDefinedOperator(node, out var methodSymbol)) {
        return GetUserDefinedOperatorExpression(methodSymbol, arguments);
      }
      return null;
    }

    private bool IsNumericalForVariableMatch(ExpressionSyntax node, SyntaxToken identifier) {
      if (node.IsKind(SyntaxKind.IdentifierName)) {
        var identifierName = (IdentifierNameSyntax)node;
        return identifierName.Identifier.ValueText == identifier.ValueText;
      }
      return false;
    }

    private bool IsNumericalForLess(SyntaxKind kind) {
      switch (kind) {
        case SyntaxKind.NotEqualsExpression:
        case SyntaxKind.LessThanExpression:
        case SyntaxKind.LessThanOrEqualExpression:
          return true;
        default:
          return false;
      }
    }

    private bool IsNumericalForGreater(SyntaxKind kind) {
      switch (kind) {
        case SyntaxKind.NotEqualsExpression:
        case SyntaxKind.GreaterThanExpression:
        case SyntaxKind.GreaterThanOrEqualExpression:
          return true;
        default:
          return false;
      }
    }

    private sealed class SymbolAssignmentSearcher : LuaSyntaxSearcher {
      private readonly LuaSyntaxGenerator generator_;
      private readonly ISymbol symbol_;
      private readonly HashSet<IMethodSymbol> methods_ = new(SymbolEqualityComparer.Default);

      public SymbolAssignmentSearcher(LuaSyntaxGenerator generator, ISymbol symbol) {
        generator_ = generator;
        symbol_ = symbol;
      }

      public override void VisitAssignmentExpression(AssignmentExpressionSyntax node) {
        var semanticModel = generator_.GetSemanticModel(node.SyntaxTree);
        var symbol = semanticModel.GetSymbolInfo(node.Left).Symbol;
        if (symbol_.EQ(symbol)) {
          Found();
        }

        if (node.Right is AssignmentExpressionSyntax) {
          Visit(node.Right);
        }
      }

      public override void VisitInvocationExpression(InvocationExpressionSyntax node) {
        var semanticModel = generator_.GetSemanticModel(node.SyntaxTree);

        switch (symbol_.Kind) {
          case SymbolKind.Local:
          case SymbolKind.Parameter:
          case SymbolKind.Field: {
            foreach (var argument in node.ArgumentList.Arguments) {
              if (argument.RefKindKeyword.IsOutOrRef()) {
                var symbol = semanticModel.GetSymbolInfo(argument.Expression).Symbol;
                if (symbol.EQ(symbol_)) {
                  Found();
                }
              }
            }
            break;
          }
        }

        if (symbol_.Kind != SymbolKind.Local && symbol_.Kind != SymbolKind.Parameter) {
          var methodSymbol = (IMethodSymbol)semanticModel.GetSymbolInfo(node).Symbol;
          if (methodSymbol != null && !methods_.Contains(methodSymbol)) {
            methods_.Add(methodSymbol);
            var declaringNode = methodSymbol.GetDeclaringSyntaxNode();
            if (declaringNode != null) {
              Visit(declaringNode);
            }
          }
        }
      }
    }

    private bool IsSymbolAssignmentExists(ISymbol symbol, SyntaxNode root) {
      return new SymbolAssignmentSearcher(generator_, symbol).Find(root);
    }

    private bool IsMemberAccessExpressionAssignmentExists(MemberAccessExpressionSyntax memberAccess, SyntaxNode node) {
      bool isExists = false;
      ExpressionSyntax expression = memberAccess.Expression;
      var expressionSymbol = semanticModel_.GetSymbolInfo(expression).Symbol;
      if (expressionSymbol != null) {
        isExists = IsSymbolAssignmentExists(expressionSymbol, node);
        if (!isExists && expression.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
          isExists = IsMemberAccessExpressionAssignmentExists((MemberAccessExpressionSyntax)expression, node);
        }
      }
      return isExists;
    }

    private bool IsFixedValueSymbol(ISymbol symbol, ExpressionSyntax expression, ForStatementSyntax node) {
      bool isReadOnly;
      if (IsSymbolAssignmentExists(symbol, node)) {
        isReadOnly = false;
      } else if (expression.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
        var memberAccess = (MemberAccessExpressionSyntax)expression;
        isReadOnly = !IsMemberAccessExpressionAssignmentExists(memberAccess, node);
      } else {
        isReadOnly = false;
      }
      return isReadOnly;
    }

    private bool IsFixedValueExpression(ExpressionSyntax expression, ForStatementSyntax node, out Optional<object> limitConst) {
      limitConst = semanticModel_.GetConstantValue(expression);
      if (limitConst.HasValue) {
        return true;
      }

      if (expression is BinaryExpressionSyntax binaryExpression) {
        Optional<object> _ = default;
        return IsFixedValueExpression(binaryExpression.Right, node, out _) && IsFixedValueExpression(binaryExpression.Left, node, out _);
      }

      bool isReadOnly = false;
      var symbol = semanticModel_.GetSymbolInfo(expression).Symbol;
      if (symbol != null) {
        switch (symbol.Kind) {
          case SymbolKind.Local:
          case SymbolKind.Parameter: {
            isReadOnly = !IsSymbolAssignmentExists(symbol, node);
            break;
          }
          case SymbolKind.Field: {
            var fieldSymbol = (IFieldSymbol)symbol;
            isReadOnly = fieldSymbol.IsReadOnly || IsFixedValueSymbol(symbol, expression, node);
            break;
          }
          case SymbolKind.Property: {
            var propertySymbol = (IPropertySymbol)symbol;
            isReadOnly = (propertySymbol.IsReadOnly && IsPropertyField(propertySymbol)) || IsFixedValueSymbol(symbol, expression, node);
            break;
          }
        }
      }
      return isReadOnly;
    }

    private LuaExpressionSyntax GetFixedValueExpression(ExpressionSyntax expression, ForStatementSyntax node) {
      if (IsFixedValueExpression(expression, node, out var constantValue)) {
        if (constantValue.HasValue) {
          if (constantValue.Value is char c) {
            return c;
          }

          return new LuaDoubleLiteralExpressionSyntax(Convert.ToDouble(constantValue.Value, CultureInfo.InvariantCulture), constantValue.Value is float or double);
        }
        return expression.AcceptExpression(this);
      }

      return null;
    }

    private sealed class ClosureVariableSearcher : LuaSyntaxSearcher {
      private readonly ISymbol symbol_;
      private readonly LuaSyntaxGenerator generator_;
      private int closureCounter_;

      public ClosureVariableSearcher(ISymbol symbol, LuaSyntaxGenerator generator) {
        symbol_ = symbol;
        generator_ = generator;
      }

      public override void VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) {
        ++closureCounter_;
        base.VisitParenthesizedLambdaExpression(node);
        --closureCounter_;
      }

      public override void VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) {
        ++closureCounter_;
        base.VisitSimpleLambdaExpression(node);
        --closureCounter_;
      }

      public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) {
        ++closureCounter_;
        base.VisitLocalFunctionStatement(node);
        --closureCounter_;
      }

      public override void VisitIdentifierName(IdentifierNameSyntax node) {
        if (closureCounter_ > 0) {
          var semanticModel = generator_.GetSemanticModel(node.SyntaxTree);
          var symbol = semanticModel.GetSymbolInfo(node).Symbol;
          if (symbol_.EQ(symbol)) {
            Found();
          }
        }
      }
    }

    private bool IsClosureVariableExists(ISymbol symbol, SyntaxNode root) {
      return new ClosureVariableSearcher(symbol, generator_).Find(root);
    }

    private static readonly HashSet<string> collectionSizeChangingMethods_ = new() {
      "Add", "AddRange", "AddFirst", "AddLast", "Insert", "InsertRange", "Remove", "RemoveAt", "RemoveAll", "RemoveRange", "RemoveFirst", "RemoveLast",
      "RemoveWhere", "Clear", "Enqueue", "Dequeue", "TryDequeue", "Push", "Pop", "TryPop", "TryAdd", "TryRemove", "UnionWith", "ExceptWith",
      "IntersectWith", "SymmetricExceptWith",
    };

    /// <summary>
    /// A numeric Lua for reads its bound once, and C# reads it on every pass. When the bound reads the size of a collection
    /// (x.Count, but not the Length of an array or a string, which cannot change) and the body, not counting a lambda or a
    /// local function that is only declared, calls a member that changes the size of that same collection (Add, Remove,
    /// Clear, Enqueue and the like) or sets a key of a dictionary of it, the loop must stay a while. A call that is followed
    /// directly by a return, a throw or a break out of the loop does not read the bound again and is left out.
    /// </summary>
    private bool IsLoopBoundResized(ForStatementSyntax node, params ExpressionSyntax[] bounds) {
      List<ExpressionSyntax> receivers = null;
      foreach (var bound in bounds) {
        if (bound == null) {
          continue;
        }
        foreach (var access in bound.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>()) {
          if (access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && access.Name.Identifier.ValueText is "Count" or "Length"
            && semanticModel_.GetSymbolInfo(access).Symbol is IPropertySymbol { IsStatic: false }) {
            var type = semanticModel_.GetTypeInfo(access.Expression).Type;
            if (type != null && type.TypeKind != TypeKind.Array && type.SpecialType != SpecialType.System_String) {
              (receivers ??= new List<ExpressionSyntax>()).Add(access.Expression);
            }
          }
        }
      }

      if (receivers == null) {
        return false;
      }
      return generator_.ResizeAnalysis.IsResized(node, receivers, semanticModel_);
    }
    private bool IsSameCollection(ExpressionSyntax left, ExpressionSyntax right) {
      var leftSymbol = GetPlainReadSymbol(left);
      var rightSymbol = GetPlainReadSymbol(right);
      if (leftSymbol != null && rightSymbol != null) {
        return leftSymbol.EQ(rightSymbol);
      }
      return SyntaxFactory.AreEquivalent(left, right);
    }

    // The symbol of a local, a parameter, a field or a property read by its name or through this.
    private ISymbol GetPlainReadSymbol(ExpressionSyntax expression) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      if (expression is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } thisAccess && thisAccess.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
        expression = thisAccess.Name;
      }
      if (expression is IdentifierNameSyntax) {
        var symbol = semanticModel_.GetSymbolInfo(expression).Symbol;
        if (symbol is ILocalSymbol or IParameterSymbol or IFieldSymbol or IPropertySymbol) {
          return symbol;
        }
      }
      return null;
    }

    internal static bool IsLeavingLoopAfter(InvocationExpressionSyntax invocation, ForStatementSyntax loop) {
      var statement = invocation.Ancestors().OfType<StatementSyntax>().First();
      if (statement is ReturnStatementSyntax) {
        return true;
      }
      if (statement is ThrowStatementSyntax) {
        return !IsInsideTryOf(statement, loop);
      }
      if (statement is not ExpressionStatementSyntax expressionStatement || expressionStatement.Expression != invocation) {
        return false;
      }
      var following = statement.Parent switch {
        BlockSyntax block => block.Statements,
        SwitchSectionSyntax section => section.Statements,
        _ => default,
      };
      int index = following.IndexOf(statement);
      if (index < 0 || index + 1 >= following.Count) {
        return false;
      }
      var next = following[index + 1];
      return next switch {
        ReturnStatementSyntax => true,
        ThrowStatementSyntax => !IsInsideTryOf(next, loop),
        BreakStatementSyntax => !next.Ancestors().TakeWhile(i => i != loop).Any(i => i is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax),
        _ => false,
      };
    }

    // A throw inside a try block of the loop may be caught there, and the loop goes on.
    private static bool IsInsideTryOf(StatementSyntax statement, ForStatementSyntax loop) {
      return statement.Ancestors().TakeWhile(i => i != loop).OfType<TryStatementSyntax>().Any();
    }

    private LuaNumericalForStatementSyntax GetNumericalForStatement(ForStatementSyntax node) {
      if (node.Declaration == null || node.Declaration.Variables.Count > 1) {
        goto Fail;
      }

      if (node.Condition == null) {
        goto Fail;
      }

      if (node.Incrementors.Count != 1) {
        goto Fail;
      }

      var variable = node.Declaration.Variables.First();
      if (variable.Initializer == null) {
        goto Fail;
      }

      var conditionKind = node.Condition.Kind();
      if (conditionKind is < SyntaxKind.NotEqualsExpression or > SyntaxKind.GreaterThanOrEqualExpression) {
        goto Fail;
      }

      if (conditionKind is SyntaxKind.GreaterThanExpression or SyntaxKind.LessThanExpression) {
        var typeInfo = semanticModel_.GetTypeInfo(node.Declaration.Type);
        if (!Utility.IsCastIntegerType(typeInfo.Type))
          goto Fail;
      }

      foreach (var descendant in node.Statement.DescendantNodesAndSelf()) {
        if (descendant is PrefixUnaryExpressionSyntax prefix) {
          if (prefix.Kind() is SyntaxKind.PreDecrementExpression or SyntaxKind.PreIncrementExpression &&
            prefix.Operand is IdentifierNameSyntax name && variable.Identifier.ValueText == name.Identifier.ValueText)
            goto Fail;
        } else if (descendant is PostfixUnaryExpressionSyntax postfix) {
          if (postfix.Kind() is SyntaxKind.PostDecrementExpression or SyntaxKind.PostIncrementExpression &&
            postfix.Operand is IdentifierNameSyntax name && variable.Identifier.ValueText == name.Identifier.ValueText)
            goto Fail;
        } else if (descendant is AssignmentExpressionSyntax assignment) {
          if (assignment.Left is IdentifierNameSyntax name && variable.Identifier.ValueText == name.Identifier.ValueText)
            goto Fail;
        } else if (descendant is ArgumentSyntax argument) {
          if (argument.RefKindKeyword != default && argument.Expression is IdentifierNameSyntax name && variable.Identifier.ValueText == name.Identifier.ValueText)
            goto Fail;
        }
      }

      var condition = (BinaryExpressionSyntax)node.Condition;
      if (!IsNumericalForVariableMatch(condition.Left, variable.Identifier)) {
        goto Fail;
      }

      if (IsLoopBoundResized(node, condition.Right, (node.Incrementors.First() as AssignmentExpressionSyntax)?.Right)) {
        goto Fail;
      }

      var limitExpression = GetFixedValueExpression(condition.Right, node);
      if (limitExpression == null) {
        goto Fail;
      }

      LuaExpressionSyntax stepExpression;
      var increment = node.Incrementors.First();
      switch (increment.Kind()) {
        case SyntaxKind.PreIncrementExpression:
        case SyntaxKind.PreDecrementExpression:
        case SyntaxKind.PostIncrementExpression:
        case SyntaxKind.PostDecrementExpression: {
          ExpressionSyntax operand;
          if (increment is PrefixUnaryExpressionSyntax prefixUnaryExpression) {
            operand = prefixUnaryExpression.Operand;
          } else {
            operand = ((PostfixUnaryExpressionSyntax)increment).Operand;
          }
          if (!IsNumericalForVariableMatch(operand, variable.Identifier)) {
            goto Fail;
          }
          if (increment.IsKind(SyntaxKind.PreIncrementExpression) || increment.IsKind(SyntaxKind.PostIncrementExpression)) {
            if (!IsNumericalForLess(conditionKind)) {
              goto Fail;
            }
            stepExpression = 1;
          } else {
            if (!IsNumericalForGreater(conditionKind)) {
              goto Fail;
            }
            stepExpression = -1;
          }
          break;
        }
        case SyntaxKind.AddAssignmentExpression:
        case SyntaxKind.SubtractAssignmentExpression: {
          var assignment = (AssignmentExpressionSyntax)increment;
          if (!IsNumericalForVariableMatch(assignment.Left, variable.Identifier)) {
            goto Fail;
          }

          stepExpression = GetFixedValueExpression(assignment.Right, node);
          if (stepExpression == null) {
            goto Fail;
          }

          if (increment.IsKind(SyntaxKind.AddAssignmentExpression)) {
            if (!IsNumericalForLess(conditionKind)) {
              goto Fail;
            }
          } else {
            if (!IsNumericalForGreater(conditionKind)) {
              goto Fail;
            }
            if (stepExpression is LuaNumberLiteralExpressionSyntax numberLiteral) {
              stepExpression = -numberLiteral.Number;
            }
          }
          break;
        }
        default:
          goto Fail;
      }

      var declaredSymbol = (ILocalSymbol)semanticModel_.GetDeclaredSymbol(variable);
      if (IsClosureVariableExists(declaredSymbol, node.Statement)) {
        goto Fail;
      }

      LuaIdentifierNameSyntax identifier = variable.Identifier.ValueText;
      CheckLocalVariableName(ref identifier, variable);

      var startExpression = variable.Initializer.Value.AcceptExpression(this);

      if (conditionKind == SyntaxKind.GreaterThanExpression) {
        if (limitExpression is LuaNumberLiteralExpressionSyntax limitLiteral) {
          limitExpression = limitLiteral.Number + 1;
        } else {
          limitExpression = limitExpression.Plus(1);
        }
      } else if (conditionKind == SyntaxKind.LessThanExpression) {
        if (limitExpression is LuaNumberLiteralExpressionSyntax limitLiteral) {
          limitExpression = limitLiteral.Number - 1;
        } else {
          limitExpression = limitExpression.Sub(1);
        }
      }

      if (stepExpression is LuaNumberLiteralExpressionSyntax {Number: 1}) {
        stepExpression = null;
      }

      var numericalForStatement = new LuaNumericalForStatementSyntax(identifier, startExpression, limitExpression, stepExpression);
      VisitLoopBody(node.Statement, numericalForStatement.Body);
      return numericalForStatement;

    Fail:
      return null;
    }

    private LuaExpressionSyntax GetValueTupleDefaultExpression(ITypeSymbol typeSymbol) {
      var elementTypes = typeSymbol.GetTupleElementTypes();
      return BuildValueTupleCreateExpression(typeSymbol, elementTypes.Select(GetDefaultValueExpression));
    }

    private LuaExpressionSyntax GetDefaultValueExpression(ITypeSymbol typeSymbol) {
      if (typeSymbol.IsReferenceType) {
        return LuaIdentifierLiteralExpressionSyntax.Nil;
      }

      if (typeSymbol.IsValueType) {
        if (typeSymbol.IsNullableType()) {
          return LuaIdentifierLiteralExpressionSyntax.Nil;
        }

        if (typeSymbol.IsTupleType) {
          return GetValueTupleDefaultExpression(typeSymbol);
        }

        var predefinedValueType = GetPredefinedValueTypeDefaultValue(typeSymbol);
        if (predefinedValueType != null) {
          return predefinedValueType;
        }
      }

      var typeName = GetTypeName(typeSymbol);
      return BuildDefaultValue(typeName);
    }

    private LuaExpressionSyntax BuildDeconstructExpression(LuaExpressionSyntax expression, LuaExpressionSyntax methodName) {
      return expression.MemberAccess(methodName, true).Invocation();
    }

    private LuaExpressionSyntax BuildDeconstructExpression(ITypeSymbol typeSymbol, LuaExpressionSyntax expression, SyntaxNode node) {
      if (expression is LuaBinaryExpressionSyntax) {
        expression = expression.Parenthesized();
      }

      if (!typeSymbol.IsTupleType && !typeSymbol.IsSystemTuple()) {
        if (node.Parent is AssignmentExpressionSyntax assignment) {
          var methodSymbol = semanticModel_.GetDeconstructionInfo(assignment).Method;
          if (methodSymbol.IsExtensionMethod) {
            return BuildExtensionMethodInvocation(methodSymbol, expression);
          }

          var methodName = GetMemberName(methodSymbol);
          return BuildDeconstructExpression(expression, methodName);
        }
      }
      return BuildDeconstructExpression(expression, LuaIdentifierNameSyntax.Deconstruct);
    }

    private LuaExpressionSyntax BuildDeconstructExpression(ExpressionSyntax node, LuaExpressionSyntax expression) {
      var typeSymbol = semanticModel_.GetTypeInfo(node).Type;
      return BuildDeconstructExpression(typeSymbol, expression, node);
    }

    public int GetConstructorIndex(IMethodSymbol symbol) {
      Contract.Assert(symbol.MethodKind == MethodKind.Constructor);
      if (generator_.IsFromLuaModule(symbol.ContainingType)) {
        var typeSymbol = (INamedTypeSymbol)symbol.ReceiverType;
        if (typeSymbol.InstanceConstructors.Length > 1) {
          var ctors = typeSymbol.InstanceConstructors.ToList();
          int firstCtorIndex;
          if (typeSymbol.IsValueType) {
            Contract.Assert(ctors.Last().IsImplicitlyDeclared);
            firstCtorIndex = ctors.IndexOf(i => i.IsNotNullParameterExists());
            if (firstCtorIndex == -1) {
              firstCtorIndex = ctors.Count - 1;
            } else if (symbol.IsImplicitlyDeclared) {
              return 1;
            }
          } else {
            if (typeSymbol.IsRecord) {
              int posIndex = ctors.FindIndex(i => i.Parameters.Length == 1 && i.Parameters[0].Type.EQ(typeSymbol));
              Contract.Assert(posIndex != -1);
              ctors.RemoveAt(posIndex);
              if (ctors.Count <= 1) {
                return 0;
              }
            }
            firstCtorIndex = ctors.IndexOf(i => i.Parameters.IsEmpty);
          }
          if (firstCtorIndex != -1 && firstCtorIndex != 0) {
            var firstCtor = ctors[firstCtorIndex];
            ctors.Remove(firstCtor);
            ctors.Insert(0, firstCtor);
          }
          int index = ctors.IndexOf(symbol);
          Contract.Assert(index != -1);
          int ctorCounter = index + 1;
          return ctorCounter;
        }
      }
      return 0;
    }

    private sealed class YieldStatementSearcher : LuaSyntaxSearcher {
      public override void VisitYieldStatement(YieldStatementSyntax node) {
        Found();
      }
    }

    private bool IsYieldStatementExists(SyntaxNode root) {
      return new YieldStatementSearcher().Find(root);
    }

    private bool IsGotoStatementExists(LuaBlockSyntax block, string label) {
      return block.Statements.Exists(i => IsGotoStatementExists(i, label));
    }

    private bool IsGotoStatementExists(LuaStatementSyntax statement, string label) {
      if (statement is LuaGotoStatement labeledStatement && labeledStatement.Identifier.ValueText == label) {
        return true;
      }

      if (statement is LuaIfStatementSyntax ifStatement) {
        if (IsGotoStatementExists(ifStatement.Body, label)) {
          return true;
        }

        if (ifStatement.Else != null && IsGotoStatementExists(ifStatement.Else.Body, label)) {
          return true;
        }
      }

      if (statement is LuaWhileStatementSyntax whileStatement) {
        if (IsGotoStatementExists(whileStatement.Body, label)) {
          return true;
        }
      }

      return false;
    }

    private sealed class RecursionCallSearcher : LuaSyntaxSearcher {
      private readonly LuaSyntaxGenerator generator_;
      private readonly IMethodSymbol symbol_;

      public RecursionCallSearcher(LuaSyntaxGenerator generator, IMethodSymbol symbol) {
        generator_ = generator;
        symbol_ = symbol;
      }

      public override void VisitInvocationExpression(InvocationExpressionSyntax node) {
        var semanticModel = generator_.GetSemanticModel(node.SyntaxTree);

        var methodSymbol = (IMethodSymbol)semanticModel.GetSymbolInfo(node).Symbol;
        if (methodSymbol != null) {
          if (methodSymbol.EQ(symbol_)) {
            Found();
          }
        }
      }
    }

    private bool IsRecursionExists(IMethodSymbol symbol, SyntaxNode root) {
      return new RecursionCallSearcher(generator_, symbol).Find(root);
    }

    private bool InliningInvocationExpression(SyntaxNode root, IMethodSymbol symbol, Func<LuaInvocationExpressionSyntax> invocationFn, out LuaExpressionSyntax inlineExpression) {
      if (symbol.IsOverridable()) {
        goto Fail;
      }

      if (symbol.IsAsync) {
        goto Fail;
      }

      SyntaxNode declarationNode;
      ParameterListSyntax parameterList;
      BlockSyntax bodyNode;
      ArrowExpressionClauseSyntax expressionBodyNode;
      if (symbol.MethodKind == MethodKind.PropertyGet) {
        if (symbol.AssociatedSymbol.GetDeclaringSyntaxNode() is not PropertyDeclarationSyntax propertyDeclaration) {
          goto Fail;
        }

        if (propertyDeclaration.AccessorList != null) {
          var accessor = propertyDeclaration.AccessorList.Accessors.First(i => i.IsKind(SyntaxKind.GetAccessorDeclaration));
          declarationNode = accessor;
          bodyNode = accessor.Body;
          expressionBodyNode = accessor.ExpressionBody;
        } else if (propertyDeclaration.ExpressionBody != null) {
          declarationNode = propertyDeclaration.ExpressionBody;
          bodyNode = null;
          expressionBodyNode = propertyDeclaration.ExpressionBody;
        } else {
          goto Fail;
        }
        parameterList = null;
      } else {
        if (symbol.GetDeclaringSyntaxNode() is not MethodDeclarationSyntax methodDeclaration) {
          goto Fail;
        }

        declarationNode = methodDeclaration;
        bodyNode = methodDeclaration.Body;
        expressionBodyNode = methodDeclaration.ExpressionBody;
        parameterList = methodDeclaration.ParameterList;
      }

      if (IsYieldStatementExists(declarationNode)) {
        goto Fail;
      }

      if (IsRecursionExists(symbol, declarationNode)) {
        goto Fail;
      }

      var prevMethodInfo = CurMethodInfoOrNull;
      var invocation = invocationFn();
      List<LuaExpressionSyntax> refOrOutParameters = new List<LuaExpressionSyntax>();
      MethodInfo methodInfo = new MethodInfo(symbol, refOrOutParameters) {
        InliningReturnVars = new List<LuaIdentifierNameSyntax>(),
      };
      int prevFunctionTempCount = CurFunction.TempCount;
      int prevBlockTempCount = CurBlock.TempCount;
      if (!symbol.ReturnsVoid) {
        methodInfo.InliningReturnVars.Add(GetTempIdentifier());
      }
      methodInfos_.Push(methodInfo);

      bool isThisMemberAccess = false;
      var block = new LuaBlockStatementSyntax();
      PushBlock(block);
      if (invocation.Expression is LuaMemberAccessExpressionSyntax {IsObjectColon: true} memberAccess) {
        var thisLocal = new LuaLocalVariableDeclaratorSyntax(LuaIdentifierNameSyntax.This, memberAccess.Expression);
        block.AddStatement(thisLocal);
        isThisMemberAccess = true;
      }

      if (parameterList?.Parameters.Count > 0) {
        var parameters = new List<LuaIdentifierNameSyntax>();
        if (symbol.IsStatic) {
          // A static method has no `this` receiver, so do not bind one.
        } else if (invocation.Expression is LuaInternalMethodExpressionSyntax && prevMethodInfo.Symbol.IsStatic) {
          parameters.Add(LuaIdentifierNameSyntax.This);
        }
        foreach (var parameterNode in parameterList.Parameters) {
          var parameter = parameterNode.Accept<LuaIdentifierNameSyntax>(this);
          if (parameter != LuaIdentifierNameSyntax.This) {
            parameters.Add(parameter);
            if (parameterNode.Modifiers.IsOutOrRef()) {
              refOrOutParameters.Add(parameter);
              methodInfo.InliningReturnVars.Add(GetTempIdentifier());
            }
          }
        }
        // Bind the formal parameters to the actual arguments. Trailing `nil` arguments
        // may have been trimmed (TryRemoveNilArgumentsAtTail) for an ordinary call, but
        // here they are local initializers and must be present, so pad with `nil`.
        var parameterValues = invocation.ArgumentList.Arguments.Where(i => i != LuaIdentifierNameSyntax.This).ToList();
        while (parameterValues.Count < parameters.Count) {
          parameterValues.Add(LuaIdentifierLiteralExpressionSyntax.Nil);
        }
        block.AddStatement(new LuaLocalVariablesSyntax(parameters, parameterValues));
      }

      var prevSemanticModel = semanticModel_;
      semanticModel_ = generator_.GetSemanticModel(declarationNode.SyntaxTree);
      if (bodyNode != null) {
        var body = (LuaBlockSyntax)Visit(bodyNode);
        block.Statements.AddRange(body!.Statements);
      } else {
        var assignment = new LuaMultipleAssignmentExpressionSyntax();
        assignment.Lefts.AddRange(methodInfo.InliningReturnVars);
        var expression = expressionBodyNode.AcceptExpression(this);
        if (symbol.ReturnsVoid) {
          block.AddStatement(expression);
        } else {
          assignment.Rights.Add(expression);
        }
        assignment.Rights.AddRange(refOrOutParameters);
        if (assignment.Lefts.Count > 0) {
          if (assignment.Lefts.Count == 1) {
            Contract.Assert(assignment.Rights.Count == 1);
            block.AddStatement(assignment.Lefts.First().Assignment(assignment.Rights.First()));
          } else {
            block.AddStatement(assignment);
          }
        }
      }
      semanticModel_ = prevSemanticModel;

      PopBlock();
      methodInfos_.Pop();
      generator_.AddInlineSymbol(symbol);

      CurBlock.AddStatement(new LuaShortCommentStatement($" inline {symbol}"));
      inlineExpression = CompressionInliningBlock(root, block, methodInfo, isThisMemberAccess);
      if (inlineExpression != null) {
        CurFunction.TempCount = prevFunctionTempCount;
        CurBlock.TempCount = prevBlockTempCount;
        return true;
      }

      if (methodInfo.InliningReturnVars.Count > 0) {
        CurBlock.AddStatement(new LuaLocalVariablesSyntax(methodInfo.InliningReturnVars));
      }

      if (methodInfo.HasInlineGoto) {
        if (IsLuaClassic) {
          // Lua 5.1 / LuaJIT does not support `goto`. Wrap the inline body in
          // `repeat … until true` so the early-return `break` jumps to its end.
          var repeatStatement = new LuaRepeatStatementSyntax(LuaIdentifierNameSyntax.One);
          repeatStatement.Body.Statements.AddRange(block.Statements);
          CurBlock.AddStatement(repeatStatement);
        } else {
          block.Statements.Add(new LuaLabeledStatement(LuaIdentifierNameSyntax.InlineReturnLabel));
          CurBlock.AddStatement(block.Statements.Count == 1 ? block.Statements.First() : block);
        }
      } else {
        CurBlock.AddStatement(block.Statements.Count == 1 ? block.Statements.First() : block);
      }
      if (methodInfo.InliningReturnVars.Count > 0) {
        inlineExpression = new LuaSequenceListExpressionSyntax(methodInfo.InliningReturnVars);
        if (refOrOutParameters.Count == 0 && root.Parent.IsKind(SyntaxKind.ExpressionStatement)) {
          inlineExpression = LuaExpressionSyntax.EmptyExpression;
        }
      } else {
        inlineExpression = LuaExpressionSyntax.EmptyExpression;
      }
      return true;

    Fail:
      inlineExpression = null;
      return false;
    }

    private static bool InliningMemberAccessUpdateTarget(LuaMemberAccessExpressionSyntax memberAccess, LuaExpressionSyntax target) {
      if (memberAccess.Expression == LuaIdentifierNameSyntax.This) {
        memberAccess.UpdateExpression(target);
        return true;
      }

      return memberAccess.Expression switch {
        LuaMemberAccessExpressionSyntax accessExpression =>
          InliningMemberAccessUpdateTarget(accessExpression, target),

        LuaPropertyAdapterExpressionSyntax {IsProperty: true} propertyAdapter =>
          InlinePropertyAdapterUpdateTarget(propertyAdapter, target),

        _ => false
      };
    }

    private static bool InlinePropertyAdapterUpdateTarget(LuaPropertyAdapterExpressionSyntax propertyAdapter, LuaExpressionSyntax target) {
      if (propertyAdapter.Expression == LuaIdentifierNameSyntax.This) {
        propertyAdapter.Update(target);
        return true;
      }

      if (propertyAdapter.Expression is LuaMemberAccessExpressionSyntax propertyExpression) {
        return InliningMemberAccessUpdateTarget(propertyExpression, target);
      }
      return false;
    }

    private LuaExpressionSyntax CompressionInliningBlock(SyntaxNode root, LuaBlockStatementSyntax block, MethodInfo methodInfo, bool isThisMemberAccess) {
      if (methodInfo.InliningReturnVars.Count != 1) {
        return null;
      }

      if (isThisMemberAccess) {
        if (block.Statements.Count != 2) {
          return null;
        }
      } else {
        if (block.Statements.Count != 1) {
          return null;
        }
      }

      if (block.Statements.Last() is not LuaExpressionStatementSyntax expressionStatement) {
        return null;
      }

      if (expressionStatement.Expression is not LuaAssignmentExpressionSyntax assignment) {
        return null;
      }

      if (assignment.Left != methodInfo.InliningReturnVars.First()) {
        return null;
      }

      var expression = assignment.Right;
      if (isThisMemberAccess) {
        if (expression is LuaLiteralExpressionSyntax) {
          expression = expression.Parenthesized();
        } else {
          var thisLocal = (LuaLocalVariableDeclaratorSyntax)block.Statements.First();
          var target = thisLocal.Declarator.Initializer.Value;
          switch (expression) {
            case LuaMemberAccessExpressionSyntax memberAccess: {
              if (!InliningMemberAccessUpdateTarget(memberAccess, target)) {
                return null;
              }
              break;
            }
            case LuaPropertyAdapterExpressionSyntax { IsProperty: true } propertyAdapter: {
              if (!InlinePropertyAdapterUpdateTarget(propertyAdapter, target)) {
                return null;
              }
              break;
            }
            default:
              return null;
          }
        }
      } else {
        if (expression is LuaBinaryExpressionSyntax) {
          if (!root.Parent.IsKind(SyntaxKind.ExpressionStatement)) {
            if (!root.Parent.IsKind(SyntaxKind.Argument) && root.Parent is not AssignmentExpressionSyntax) {
              expression = expression.Parenthesized();
            }
          }
        }
      }
      if (root.Parent.IsKind(SyntaxKind.ExpressionStatement)) {
        expression = LuaIdentifierNameSyntax.Placeholder.Assignment(expression);
      }
      return expression;
    }

    private bool InliningInvocationExpression(SyntaxNode root, IMethodSymbol symbol, LuaInvocationExpressionSyntax invocation, out LuaExpressionSyntax inlineExpression) {
      return InliningInvocationExpression(root, symbol, () => invocation, out inlineExpression);
    }

    private bool InliningPropertyGetExpression(IdentifierNameSyntax root, IMethodSymbol symbol, out LuaExpressionSyntax inlineExpression) {
      return InliningInvocationExpression(root, symbol, () => {
        LuaExpressionSyntax expression = symbol.Name;
        if (root.Parent.IsKind(SyntaxKind.SimpleMemberAccessExpression)) {
          var memberAccess = (MemberAccessExpressionSyntax)root.Parent;
          if (memberAccess.Name == root) {
            var target = memberAccess.Expression.AcceptExpression(this);
            expression = target.MemberAccess(symbol.Name, !symbol.IsStatic);
          }
        }
        var invocation = new LuaInvocationExpressionSyntax(expression);
        return invocation;
      }, out inlineExpression);
    }

    private bool IsWantInline(IPropertySymbol symbol) {
      if (symbol.SetMethod != null) {
        return false;
      }

      if (symbol.GetMethod == null) {
        return false;
      }

      if (symbol.IsOverridable()) {
        return false;
      }

      var get = symbol.GetMethod;
      if (get.HasNoInliningAttribute()) {
        return false;
      }

      if (get.HasAggressiveInliningAttribute()) {
        return true;
      }

      if (!generator_.Setting.IsInlineSimpleProperty) {
        return false;
      }

      if (symbol.GetDeclaringSyntaxNode() is not PropertyDeclarationSyntax propertyDeclaration) {
        return false;
      }

      ExpressionSyntax expressionBody;
      if (propertyDeclaration.AccessorList != null) {
        var accessor = propertyDeclaration.AccessorList.Accessors.First(i => i.IsKind(SyntaxKind.GetAccessorDeclaration));
        if (accessor.Body != null) {
          if (accessor.Body.Statements.Count > 1) {
            return false;
          }

          if (accessor.Body.Statements.First() is not ReturnStatementSyntax returnStatement) {
            return false;
          }
          expressionBody = returnStatement.Expression;
        } else {
          expressionBody = accessor.ExpressionBody?.Expression;
          if (expressionBody == null) {
            return false;
          }
        }
      } else if (propertyDeclaration.ExpressionBody != null) {
        expressionBody = propertyDeclaration.ExpressionBody.Expression;
      } else {
        return false;
      }

      var kind = expressionBody.Kind();
      switch (kind) {
        case SyntaxKind.IdentifierName: {
          var semanticModel = generator_.GetSemanticModel(expressionBody.SyntaxTree);
          var identifierSymbol = semanticModel.GetSymbolInfo(expressionBody).Symbol;
          if (identifierSymbol is IParameterSymbol) {
            return false;
          }
          if (identifierSymbol is {IsStatic: true} && identifierSymbol.IsPrivate()) {
            return false;
          }
          break;
        }
        case SyntaxKind.SimpleMemberAccessExpression: {
          break;
        }
        default: {
          if (kind is >= SyntaxKind.NumericLiteralExpression and <= SyntaxKind.DefaultLiteralExpression) {
            break;
          }
          return false;
        }
      }

      return true;
    }

    private void AddRefInvocationVariableMapping(InvocationExpressionSyntax expression, LuaInvocationExpressionSyntax invocation, VariableDeclaratorSyntax node) {
      var symbol = (IMethodSymbol)semanticModel_.GetSymbolInfo(expression).Symbol;
      var methodDeclaration = (MethodDeclarationSyntax)symbol.GetDeclaringSyntaxNode();
      RefExpressionSyntax refExpression;
      if (methodDeclaration.Body != null) {
        var lastReturn = (ReturnStatementSyntax)methodDeclaration.Body.Statements.Last();
        refExpression = (RefExpressionSyntax)lastReturn.Expression;
      } else {
        refExpression = (RefExpressionSyntax)methodDeclaration.ExpressionBody!.Expression;
      }
      var fieldSymbol = (IFieldSymbol)semanticModel_.GetSymbolInfo(refExpression!.Expression).Symbol;
      if (fieldSymbol == null) {
        return;
      }

      var name = GetMemberName(fieldSymbol);
      LuaIdentifierNameSyntax target;
      if (invocation.Expression is LuaMemberAccessExpressionSyntax memberAccess) {
        if (memberAccess.Expression is LuaIdentifierNameSyntax targetName) {
          target = targetName;
        } else {
          var temp = GetTempIdentifier();
          CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp, memberAccess.Expression));
          memberAccess.UpdateExpression(temp);
          target = temp;
        }
      } else {
        target = LuaIdentifierNameSyntax.This;
      }

      AddLocalVariableMapping(new LuaSymbolNameSyntax(target.MemberAccess(name)), node);
    }

    private static void CheckBinaryParenthesized(ref LuaExpressionSyntax binary) {
      if (binary is LuaBinaryExpressionSyntax i && i.IsLogic) {
        binary = binary.Parenthesized();
      }
    }
  }
}
