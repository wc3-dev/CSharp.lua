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

using CSharpLua.LuaAst;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Linq;

namespace CSharpLua {
  public sealed partial class LuaSyntaxNodeTransform : CSharpSyntaxVisitor<LuaSyntaxNode> {
    public const int kStringConstInlineCount = 27;

    private sealed class MethodInfo {
      public IMethodSymbol Symbol { get; }
      public IList<LuaExpressionSyntax> RefOrOutParameters { get; }
      public List<LuaIdentifierNameSyntax> InliningReturnVars { get; set; }
      public bool IsInlining => InliningReturnVars != null;
      public bool HasInlineGoto;
      public bool HasYield;

      public MethodInfo(IMethodSymbol symbol) {
        Symbol = symbol;
        RefOrOutParameters = Array.Empty<LuaExpressionSyntax>();
      }

      public MethodInfo(IMethodSymbol symbol, IList<LuaExpressionSyntax> refOrOutParameters) {
        Symbol = symbol;
        RefOrOutParameters = refOrOutParameters;
      }
    }

    internal sealed class TypeDeclarationInfo {
      public INamedTypeSymbol TypeSymbol { get; }
      public LuaTypeDeclarationSyntax TypeDeclaration { get; }

      public TypeDeclarationInfo(INamedTypeSymbol typeSymbol, LuaTypeDeclarationSyntax luaTypeDeclarationSyntax) {
        TypeSymbol = typeSymbol;
        TypeDeclaration = luaTypeDeclarationSyntax;
      }

      public bool CheckTypeName(INamedTypeSymbol getNameTypeSymbol, out LuaIdentifierNameSyntax name) {
        if (getNameTypeSymbol.EQ(TypeSymbol)) {
          TypeDeclaration.IsClassUsed = true;
          name = LuaIdentifierNameSyntax.Class;
          return true;
        }
        name = null;
        return false;
      }
    }

    private readonly LuaSyntaxGenerator generator_;
    private SemanticModel semanticModel_;

    private readonly Stack<LuaCompilationUnitSyntax> compilationUnits_ = new();
    private readonly Stack<TypeDeclarationInfo> typeDeclarations_ = new();
    private readonly Stack<LuaFunctionExpressionSyntax> functions_ = new();
    private readonly Stack<MethodInfo> methodInfos_ = new();
    private readonly Stack<(MethodInfo Method, LuaIdentifierNameSyntax Enumerator)> foreachEnumerators_ = new();
    private readonly Stack<LuaBlockSyntax> blocks_ = new();
    private readonly Stack<LuaIfStatementSyntax> ifStatements_ = new();
    private readonly Stack<LuaSwitchAdapterStatementSyntax> switches_ = new();

    private int noImportTypeNameCounter_;
    public bool IsNoImportTypeName => noImportTypeNameCounter_ > 0;
    private int genericTypeCounter_;
    public bool IsNoneGenericTypeCounter => genericTypeCounter_ == 0;
    public void AddGenericTypeCounter() => ++genericTypeCounter_;
    public void SubGenericTypeCounter() => --genericTypeCounter_;
    private int metadataTypeNameCounter_;
    public bool IsMetadataTypeName => metadataTypeNameCounter_ > 0;

    private static readonly Dictionary<string, string> operatorTokenMap_ = new() {
      ["!="] = LuaSyntaxNode.Tokens.NotEquals,
      ["!"] = LuaSyntaxNode.Tokens.Not,
      ["&&"] = LuaSyntaxNode.Tokens.And,
      ["||"] = LuaSyntaxNode.Tokens.Or,
      ["??"] = LuaSyntaxNode.Tokens.Or,
      ["^"] = LuaSyntaxNode.Tokens.BitXor,
    };

    public LuaSyntaxNodeTransform(LuaSyntaxGenerator generator, SemanticModel semanticModel) {
      generator_ = generator;
      semanticModel_ = semanticModel;
    }

    private XmlMetaProvider XmlMetaProvider {
      get {
        return generator_.XmlMetaProvider;
      }
    }

    private static string GetOperatorToken(SyntaxToken operatorToken) {
      string token = operatorToken.ValueText;
      return GetOperatorToken(token);
    }

    private static string GetOperatorToken(string token) {
      return operatorTokenMap_.GetOrDefault(token, token);
    }

    private bool IsLuaClassic => generator_.Setting.IsClassic;
    private bool IsLuaNewest => !IsLuaClassic;
    private bool IsPreventDebug => generator_.Setting.IsPreventDebugObject;

    private LuaCompilationUnitSyntax CurCompilationUnit {
      get {
        return compilationUnits_.Peek();
      }
    }

    private LuaTypeDeclarationSyntax CurType {
      get {
        return typeDeclarations_.Peek().TypeDeclaration;
      }
    }

    private INamedTypeSymbol CurTypeSymbol {
      get {
        return typeDeclarations_.Peek().TypeSymbol;
      }
    }

    internal TypeDeclarationInfo CurTypeDeclaration {
      get {
        return typeDeclarations_.Count > 0 ? typeDeclarations_.Peek() : null;
      }
    }

    private LuaFunctionExpressionSyntax CurFunction {
      get {
        return functions_.Peek();
      }
    }

    private LuaFunctionExpressionSyntax CurFunctionOrNull {
      get {
        return functions_.Count > 0 ? functions_.Peek() : null;
      }
    }

    private MethodInfo CurMethodInfoOrNull {
      get {
        return methodInfos_.Count > 0 ? methodInfos_.Peek() : null;
      }
    }

    private void PushFunction(LuaFunctionExpressionSyntax function) {
      functions_.Push(function);
      ++localMappingCounter_;

      PushBlock(function.Body);
    }

    private void PopFunction() {
      PopBlock();

      var function = functions_.Pop();
      --localMappingCounter_;
      if (localMappingCounter_ == 0) {
        localReservedNames_.Clear();
        refElementLocals_.Clear();
      }
      functionUpValues_.Remove(function);
      Contract.Assert(function.TempCount == 0);
    }

    public void PushBlock(LuaBlockSyntax block) {
      blocks_.Push(block);
    }

    public void PopBlock() {
      var block = blocks_.Pop();
      if (block.TempCount > 0) {
        Contract.Assert(CurFunction.TempCount >= block.TempCount);
        CurFunction.TempCount -= block.TempCount;
        block.TempCount = 0;
      }
    }

    private LuaBlockSyntax CurBlock {
      get {
        return blocks_.Peek();
      }
    }

    private LuaBlockSyntax CurBlockOrNull {
      get {
        return blocks_.Count > 0 ? blocks_.Peek() : null;
      }
    }

    private LuaBlockSyntax GetBlock(int index) {
      if (index == 0) {
        return CurBlock;
      } else {
        var en = blocks_.GetEnumerator();
        while (index-- > 0) {
          en.MoveNext();
        }
        return en.Current;
      }
    }

    private LuaIdentifierNameSyntax GetTempIdentifier() {
      int index = CurFunction.TempCount++;
      string name = LuaSyntaxNode.TempIdentifiers.GetOrDefault(index) ?? $"__temp{index - LuaSyntaxNode.TempIdentifiers.Length}__";
      ++CurBlock.TempCount;
      return name;
    }

    private void ReleaseTempIdentifiers(int prevTempCount, int prevReleaseCount) {
      int count = CurFunction.TempCount - prevTempCount;
      PopTempCount(count);
      CurBlock.ReleaseCount = prevReleaseCount;
    }

    private void PopTempCount(int count) {
      Contract.Assert(CurBlock.TempCount >= count && CurFunction.TempCount >= count);
      CurBlock.TempCount -= count;
      CurFunction.TempCount -= count;
    }

    private void AddReleaseTempIdentifier() {
      CurBlock.ReleaseCount++;
    }

    private void ReleaseTempIdentifiers() {
      if (CurBlock.ReleaseCount > 0) {
        PopTempCount(CurBlock.ReleaseCount);
        CurBlock.ReleaseCount = 0;
      }
    }

    public LuaCompilationUnitSyntax VisitCompilationUnit(CompilationUnitSyntax node, bool isSingleFile = false) {
      LuaCompilationUnitSyntax compilationUnit = new LuaCompilationUnitSyntax(node.SyntaxTree.FilePath, !isSingleFile);
      compilationUnits_.Push(compilationUnit);

      var statements = VisitTriviaAndNode(node, node.Members, false);
      foreach (var statement in statements) {
        if (statement is LuaTypeDeclarationSyntax typeDeclaration) {
          var ns = new LuaNamespaceDeclarationSyntax(LuaIdentifierNameSyntax.Empty);
          ns.AddStatement(typeDeclaration);
          compilationUnit.AddStatement(ns);
        } else {
          compilationUnit.AddStatement(statement);
        }
      }

      var attributes = BuildAttributes(node.AttributeLists);
      generator_.WithAssemblyAttributes(node.SyntaxTree, attributes);

      CheckGenericImportConflicts();
      compilationUnits_.Pop();
      return compilationUnit;
    }

    public override LuaSyntaxNode VisitNamespaceDeclaration(NamespaceDeclarationSyntax node) {
      return BuildNamespaceDeclaration(node);
    }

    public override LuaSyntaxNode VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node) {
      return BuildNamespaceDeclaration(node);
    }

    private LuaNamespaceDeclarationSyntax BuildNamespaceDeclaration(BaseNamespaceDeclarationSyntax node) {
      var symbol = (INamespaceSymbol)semanticModel_.GetDeclaredSymbol(node);
      bool isContained = node.Parent.IsKind(SyntaxKind.NamespaceDeclaration);
      string name = generator_.GetNamespaceDefineName(symbol, node);
      var namespaceDeclaration = new LuaNamespaceDeclarationSyntax(name, isContained);
      var statements = VisitTriviaAndNode(node, node.Members);
      namespaceDeclaration.AddStatements(statements);
      return namespaceDeclaration;
    }

    private void BuildTypeMembers(LuaTypeDeclarationSyntax typeDeclaration, TypeDeclarationSyntax node) {
      foreach (var nestedTypeDeclaration in node.Members.Where(i => i.Kind().IsTypeDeclaration())) {
        var luaNestedTypeDeclaration = nestedTypeDeclaration.Accept<LuaTypeDeclarationSyntax>(this);
        typeDeclaration.AddNestedTypeDeclaration(luaNestedTypeDeclaration);
      }

      foreach (var member in node.Members.Where(i => !i.Kind().IsTypeDeclaration())) {
        member.Accept(this);
      }
    }

    private void CheckBaseTypeGenericKind(ref bool hasExtendSelf, INamedTypeSymbol typeSymbol, BaseTypeSyntax baseType) {
      if (!hasExtendSelf) {
        if (baseType.IsKind(SyntaxKind.SimpleBaseType)) {
          var baseNode = (SimpleBaseTypeSyntax)baseType;
          if (baseNode.Type.IsKind(SyntaxKind.GenericName)) {
            var baseGenericNameNode = (GenericNameSyntax)baseNode.Type;
            var baseTypeSymbol = (INamedTypeSymbol)semanticModel_.GetTypeInfo(baseGenericNameNode).Type;
            hasExtendSelf = Utility.IsExtendSelf(typeSymbol, baseTypeSymbol);
          }
        }
      }
    }

    private LuaSpecialGenericType CheckSpecialGenericArgument(INamedTypeSymbol typeSymbol) {
      var interfaceType = typeSymbol.AllInterfaces.FirstOrDefault(i => i.IsGenericIEnumerableType());
      if (interfaceType != null) {
        bool isBaseImplementation = typeSymbol.BaseType != null && typeSymbol.BaseType.AllInterfaces.Any(i => i.IsGenericIEnumerableType());
        if (!isBaseImplementation) {
          var argumentType = interfaceType.TypeArguments.First();
          // In a generic type, an item type that names a type of the code inside a library one (List<Pool<T>>) is an import
          // set only once the type is kept (IsNamingCodeType), so it is read then too, as a type of the code is.
          bool isLazy = argumentType.Kind != SymbolKind.TypeParameter
            && (generator_.IsFromCode(argumentType) || (typeSymbol.IsGenericType && IsNamingCodeType(argumentType)));
          var typeName = isLazy ? GetTypeNameWithoutImport(argumentType) : GetTypeName(argumentType);
          return new LuaSpecialGenericType {
            Name = LuaIdentifierNameSyntax.GenericT,
            Value = typeName,
            IsLazy = isLazy
          };
        }
      }
      return null;
    }

    private List<LuaIdentifierNameSyntax> GetBaseCopyFields(BaseTypeSyntax baseType) {
      if (baseType != null) {
        var fields = new List<LuaIdentifierNameSyntax>();
        var semanticModel = generator_.GetSemanticModel(baseType.SyntaxTree);
        var baseTypeSymbol = semanticModel.GetTypeInfo(baseType.Type).Type;
        if (baseTypeSymbol.TypeKind == TypeKind.Class && baseTypeSymbol.SpecialType != SpecialType.System_Object) {
          if (baseTypeSymbol.IsMemberExists("Finalize", true)) {
            fields.Add(LuaIdentifierNameSyntax.__GC);
          }
          if (baseTypeSymbol.Is(generator_.SystemExceptionTypeSymbol)) {
            fields.Add(LuaIdentifierNameSyntax.__ToString);
          }
        }
        return fields;
      }
      return null;
    }

    private bool IsBaseTypeIgnore(ITypeSymbol symbol) {
      if (symbol.SpecialType == SpecialType.System_Object) {
        return true;
      }

      if (symbol.ContainingNamespace.IsRuntimeCompilerServices()) {
        return true;
      }

      return false;
    }

    private void BuildBaseTypes(INamedTypeSymbol typeSymbol, LuaTypeDeclarationSyntax typeDeclaration, IEnumerable<BaseTypeSyntax> types, bool isPartial) {
      bool hasExtendSelf = false;
      var baseTypes = new List<LuaExpressionSyntax>();
      foreach (var baseType in types) {
        if (isPartial) {
          semanticModel_ = generator_.GetSemanticModel(baseType.SyntaxTree);
        }
        var baseTypeSymbol = semanticModel_.GetTypeInfo(baseType.Type).Type;
        if (!IsBaseTypeIgnore(baseTypeSymbol)) {
          var baseTypeName = BuildInheritTypeName(baseTypeSymbol);
          baseTypes.Add(baseTypeName);
          CheckBaseTypeGenericKind(ref hasExtendSelf, typeSymbol, baseType);
        }
      }

      if (baseTypes.Count > 0) {
        if (typeSymbol.IsRecord) {
          baseTypes.Add(GetRecordInterfaceTypeName(typeSymbol));
        }
        var genericArgument = CheckSpecialGenericArgument(typeSymbol);
        var baseCopyFields = GetBaseCopyFields(types.FirstOrDefault());
        typeDeclaration.AddBaseTypes(baseTypes, genericArgument, baseCopyFields);
        if (hasExtendSelf && !generator_.IsExplicitStaticCtorExists(typeSymbol)) {
          typeDeclaration.IsForceStaticCtor = true;
        }
      }
    }

    private void BuildTypeDeclaration(INamedTypeSymbol typeSymbol, TypeDeclarationSyntax node, LuaTypeDeclarationSyntax typeDeclaration) {
      typeDeclarations_.Push(new TypeDeclarationInfo(typeSymbol, typeDeclaration));

      var comments = BuildDocumentationComment(node);
      typeDeclaration.AddDocument(comments);

      var attributes = BuildAttributes(node.AttributeLists);
      BuildTypeParameters(typeSymbol, node, typeDeclaration);
      if (node.BaseList != null) {
        BuildBaseTypes(typeSymbol, typeDeclaration, node.BaseList.Types, false);
      }

      CheckParameterCtor(typeSymbol, node, typeDeclaration);
      BuildTypeMembers(typeDeclaration, node);
      CheckTypeDeclaration(typeSymbol, typeDeclaration, attributes);
  
      typeDeclarations_.Pop();
      CurCompilationUnit.AddTypeDeclarationCount();
    }

    private void CheckTypeDeclaration(INamedTypeSymbol typeSymbol, LuaTypeDeclarationSyntax typeDeclaration, List<LuaExpressionSyntax> attributes) {
      if (typeDeclaration.IsNoneCtors) {
        var baseTypeSymbol = typeSymbol.BaseType;
        if (baseTypeSymbol != null) {
          var isNeedCallBase = (typeDeclaration.IsInitStatementExists
            ? generator_.IsBaseExplicitCtorExists(baseTypeSymbol)
            : generator_.HasStaticCtor(baseTypeSymbol)) || IsImplicitBaseConstructorWithDefaults(typeSymbol);
          if (isNeedCallBase) {
            var baseCtorInvoke = BuildCallBaseConstructor(typeSymbol);
            if (baseCtorInvoke != null) {
              var function = new LuaConstructorAdapterExpressionSyntax();
              function.AddParameter(LuaIdentifierNameSyntax.This);
              function.AddStatement(baseCtorInvoke);
              typeDeclaration.AddCtor(function, false);
            }
          }
        }
      } else if (typeSymbol.IsValueType && !typeSymbol.IsCombineImplicitlyCtor()) {
        var function = new LuaConstructorAdapterExpressionSyntax();
        function.AddParameter(LuaIdentifierNameSyntax.This);
        typeDeclaration.AddCtor(function, true);
      }

      if (typeSymbol.IsRecord) {
        LuaIdentifierNameSyntax recordBaseType = null;
        if (typeSymbol.BaseType?.SpecialType == SpecialType.System_Object) {
          recordBaseType = LuaIdentifierNameSyntax.RecordType;
        } else if (typeSymbol.BaseType?.SpecialType == SpecialType.System_ValueType) {
          recordBaseType = LuaIdentifierNameSyntax.RecordValueType;
        }
        if (recordBaseType != null) {
          typeDeclaration.AddBaseTypes(recordBaseType.ArrayOf(GetRecordInterfaceTypeName(typeSymbol)), null, null);
        }
        BuildRecordMembers(typeSymbol, typeDeclaration);
      }

      if (typeDeclaration.IsIgnoreExport) {
        generator_.AddIgnoreExportType(typeSymbol);
      }

      if (IsCurTypeExportMetadataAll || attributes.Count > 0 || typeDeclaration.IsExportMetadata) {
        var data = new LuaTableExpression { IsSingleLine = true };
        data.Add(new LuaStringLiteralExpressionSyntax(typeSymbol.Name));
        data.Add(typeSymbol.GetMetaDataAttributeFlags());
        data.AddRange(typeDeclaration.TypeParameterExpressions);
        data.AddRange(attributes);
        typeDeclaration.AddClassMetaData(data);
      }
    }

    private void CheckParameterCtor(INamedTypeSymbol typeSymbol, TypeDeclarationSyntax node, LuaTypeDeclarationSyntax typeDeclaration) {
      if (node.ParameterList != null) {
        BuildParameterCtor(typeSymbol, typeDeclaration, node);
      }
    }

    private void BuildParameterCtor(INamedTypeSymbol typeSymbol, LuaTypeDeclarationSyntax typeDeclaration, TypeDeclarationSyntax node) {
      bool isRecord = typeSymbol.IsRecord;
      var parameterList = node!.ParameterList.Accept<LuaParameterListSyntax>(this);
      var function = new LuaConstructorAdapterExpressionSyntax();
      function.AddParameter(LuaIdentifierNameSyntax.This);
      function.AddParameters(parameterList.Parameters);

      // The parameters are kept first, as C# does: the field initializers, put after them, and the base constructor read them.
      var ctor = typeSymbol.InstanceConstructors.FirstOrDefault() ?? typeSymbol.Constructors.FirstOrDefault();
      if (ctor != null) {
        int index = 0;
        foreach (var p in ctor.Parameters) {
          if (index < parameterList.Parameters.Count) {
            var parameterName = parameterList.Parameters[index];
            if (isRecord && IsInheritedMemberOfItsOwn(typeSymbol, p.Name)) {
              // record D(int A, int B) : Base(A), where Base has a B of its own (a getter, an initialized property): the parameter
              // creates no property and keeps no value, and the field of that name would show in place of the base's.
              ++index;
              continue;
            }
            var fieldName = isRecord ? GetRecordParameterField(typeSymbol, p.Name, parameterName) : GetPrimaryParameterField(typeSymbol, p.Name, parameterName);
            LuaStatementSyntax keep = LuaIdentifierNameSyntax.This.MemberAccess(fieldName).Assignment(parameterName);
            function.AddStatement(keep);
            function.InitAfter = keep;
            // A default that is no literal (default(T) of a type parameter, a struct's) would be set in the constructor
            // after the parameter is kept, and wipe it: the field has the parameter's value from the start.
            var expression = GetFieldValueExpression(p.Type, null, out bool isLiteral, out _);
            if (expression != null && isLiteral) {
              typeDeclaration.AddField(fieldName, expression, p.Type.IsImmutable() && isLiteral, false, false, true, null, false, false);
            }
          }
          ++index;
        }
      }

      if (!typeSymbol.IsValueType && typeSymbol.BaseType != null) {
        var primaryBase = node.BaseList?.Types.OfType<PrimaryConstructorBaseTypeSyntax>().FirstOrDefault();
        if (primaryBase != null) {
          var baseTypeSymbol = semanticModel_.GetTypeInfo(primaryBase.Type).Type;
          if (baseTypeSymbol is INamedTypeSymbol namedBaseType && !namedBaseType.IsSystemObjectOrValueType()) {
            var baseCtorInvoke = BuildCallBaseConstructor(typeSymbol, namedBaseType, 0);
            baseCtorInvoke.AddArgument(LuaIdentifierNameSyntax.This);
            foreach (var arg in primaryBase.ArgumentList.Arguments) {
              baseCtorInvoke.AddArgument(arg.Expression.AcceptExpression(this));
            }
            function.AddStatement(baseCtorInvoke);
          }
        } else {
          var baseCtorInvoke = BuildCallBaseConstructor(typeSymbol);
          if (baseCtorInvoke != null) {
            function.AddStatement(baseCtorInvoke);
          }
        }
      }

      typeDeclaration.AddCtor(function, false);
    }

    // The field a class keeps a primary constructor's parameter in: the parameter's name, or, when a base class has a member
    // or a primary constructor parameter of that name, which would be the same Lua field, the name and the class's. So is a
    // name the core keeps in a type's table (base, static, __metadata__, ...): the field's default is put in the class's
    // table, where it took the key's place.
    private static LuaIdentifierNameSyntax GetPrimaryParameterField(INamedTypeSymbol type, string name, LuaIdentifierNameSyntax luaName) {
      if (LuaSyntaxNode.IsMethodReservedWord(luaName.ValueText)) {
        return luaName.ValueText + "_" + type.Name;
      }
      for (var baseType = type.BaseType; baseType != null && !baseType.IsSystemObjectOrValueType(); baseType = baseType.BaseType) {
        bool hasParameter = baseType.DeclaringSyntaxReferences.Select(i => i.GetSyntax()).OfType<TypeDeclarationSyntax>()
          .Any(i => i.ParameterList != null && i.ParameterList.Parameters.Any(p => p.Identifier.ValueText == name));
        if (hasParameter || !baseType.GetMembers(name).IsEmpty) {
          return luaName.ValueText + "_" + type.Name;
        }
      }
      return luaName;
    }

    // The field a record keeps a positional parameter in: that of the property (or field) of its name, the record's own or a
    // base record's, under the member's Lua name. The parameter's own Lua name may be another: one named like a local of the
    // code around the record is renamed as a local is, and a member named like a key of the core is renamed as a member is.
    private LuaIdentifierNameSyntax GetRecordParameterField(INamedTypeSymbol type, string name, LuaIdentifierNameSyntax luaName) {
      for (var t = type; t != null && !t.IsSystemObjectOrValueType(); t = t.BaseType) {
        var member = t.GetMembers(name).FirstOrDefault(i => i is IPropertySymbol or IFieldSymbol);
        if (member != null) {
          return GetMemberName(member);
        }
      }
      return luaName;
    }

    private bool IsInheritedMemberOfItsOwn(INamedTypeSymbol type, string name) {
      if (type.GetMembers(name).Any(i => i is IPropertySymbol or IFieldSymbol)) {
        return false;
      }
      for (var t = type.BaseType; t != null && !t.IsSystemObjectOrValueType(); t = t.BaseType) {
        var member = t.GetMembers(name).FirstOrDefault(i => i is IPropertySymbol or IFieldSymbol);
        if (member != null) {
          // A positional parameter of the base record is set by the base's own constructor; any other member is no parameter's.
          return !member.DeclaringSyntaxReferences.Any(i => i.GetSyntax() is ParameterSyntax);
        }
      }
      return false;
    }

    private static bool IsInsidePrimaryConstructor(SyntaxNode node) {
      if (node.FirstAncestorOrSelf<PrimaryConstructorBaseTypeSyntax>() != null) {
        return true;
      }
      var paramList = node.FirstAncestorOrSelf<ParameterListSyntax>();
      if (paramList?.Parent is TypeDeclarationSyntax) {
        return true;
      }
      return false;
    }

    // The Lua type of a value of the parameter's type, where it tells it from a record (a table).
    private static string GetLuaTypeOfPlainValue(ITypeSymbol type) {
      if (type.IsNullableType(out var elementType)) {
        type = elementType;
      }
      if (type.TypeKind == TypeKind.Enum) {
        return "number";
      }
      return type.SpecialType switch {
        SpecialType.System_Boolean => "boolean",
        SpecialType.System_String => "string",
        SpecialType.System_Char or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
          or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
          or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal => "number",
        _ => null,
      };
    }

    // A record that has an Equals of its own for another type (IEquatable<int>) gives it another name than Equals, which is the
    // record's own, the core's, and an interface call on IEquatable<T> names Equals whichever T it is. So Equals tells them by the
    // Lua type of its argument: a number, a string or a bool to the method, the rest to the record's.
    private void BuildRecordEqualsOfOtherTypes(INamedTypeSymbol typeSymbol, LuaTypeDeclarationSyntax typeDeclaration) {
      var others = typeSymbol.GetMembers("Equals").OfType<IMethodSymbol>().Where(i => i is { IsImplicitlyDeclared: false, IsOverride: false, IsStatic: false, MethodKind: MethodKind.Ordinary, Parameters.Length: 1 }
        && !i.Parameters[0].Type.EQ(typeSymbol) && i.Parameters[0].Type.SpecialType != SpecialType.System_Object && GetLuaTypeOfPlainValue(i.Parameters[0].Type) != null).ToList();
      if (others.Count == 0) {
        return;
      }
      var function = new LuaFunctionExpressionSyntax();
      var other = (LuaIdentifierNameSyntax)"other";
      function.AddParameter(LuaIdentifierNameSyntax.This);
      function.AddParameter(other);
      foreach (var method in others) {
        var isType = new LuaInvocationExpressionSyntax((LuaIdentifierNameSyntax)"type", other).Binary(LuaSyntaxNode.Tokens.EqualsEquals, new LuaStringLiteralExpressionSyntax(GetLuaTypeOfPlainValue(method.Parameters[0].Type)));
        var statement = new LuaIfStatementSyntax(isType);
        statement.Body.AddStatement(new LuaReturnStatementSyntax(LuaIdentifierNameSyntax.This.MemberAccess(GetMemberName(method), true).Invocation(other)));
        function.AddStatement(statement);
      }
      var core = LuaIdentifierNameSyntax.System.MemberAccess(typeSymbol.IsValueType ? "RecordValueType" : "RecordType").MemberAccess("Equals");
      function.AddStatement(new LuaReturnStatementSyntax(core.Invocation(LuaIdentifierNameSyntax.This, other)));
      typeDeclaration.AddMethod("Equals", function, false);
    }

    private static bool IsPrintedRecordMember(ISymbol member) {
      if (member.IsStatic || member.DeclaredAccessibility != Accessibility.Public) {
        return false;
      }
      return member switch {
        IFieldSymbol field => field.AssociatedSymbol == null && !field.IsConst && !field.IsImplicitlyDeclared,
        IPropertySymbol property => !property.IsIndexer && !property.IsOverride && property.GetMethod != null,
        _ => false,
      };
    }

    // true for a char, the enum's name for an enum, the nullable of either too; null for any other.
    private LuaExpressionSyntax GetRecordMemberKind(ISymbol member) {
      var type = member is IPropertySymbol property ? property.Type : ((IFieldSymbol)member).Type;
      if (type.IsNullableType(out var elementType)) {
        type = elementType;
      }
      if (type.SpecialType == SpecialType.System_Char) {
        return LuaIdentifierLiteralExpressionSyntax.True;
      }
      if (type.IsEnumType(out var enumType, out _)) {
        AddExportEnum(enumType);
        return GetTypeShortName(enumType);
      }
      return null;
    }

    private void BuildRecordMembers(INamedTypeSymbol typeSymbol, LuaTypeDeclarationSyntax typeDeclaration) {
      // A record deriving from a record lists its base's members first, as C#'s PrintMembers writes them.
      var records = new List<INamedTypeSymbol>();
      for (var type = typeSymbol; type is { IsRecord: true } && generator_.IsFromCode(type); type = type.BaseType) {
        records.Insert(0, type);
      }
      // ToString shows what C# does: the public instance fields, and the public readable properties that are no indexer and
      // no override (the base's shows it), in the order declared; a static, a non-public member and a constant are left out.
      var printed = records.SelectMany(record => record.GetMembers().Where(IsPrintedRecordMember));
      var members = printed.GroupBy(i => i.Name).Select(i => (Name: i.Key, LuaName: GetMemberName(i.First()), Symbol: i.First())).ToList();
      var expressions = new List<LuaExpressionSyntax> { typeSymbol.Name.ToStringLiteral() };
      expressions.AddRange(members.Select(i => i.LuaName.ToStringLiteral()));
      var function = new LuaFunctionExpressionSyntax();
      function.AddStatement(new LuaReturnStatementSyntax(expressions));
      typeDeclaration.AddMethod(LuaIdentifierNameSyntax.RecordMembers, function, false);

      // A char or an enum member is a number in Lua: its kind is listed so that ToString writes the letter or the name.
      var kinds = members.Select(i => GetRecordMemberKind(i.Symbol)).ToList();
      if (kinds.Any(i => i != null)) {
        var kindExpressions = new List<LuaExpressionSyntax> { LuaIdentifierLiteralExpressionSyntax.False };
        kindExpressions.AddRange(kinds.Select(i => i ?? LuaIdentifierLiteralExpressionSyntax.False));
        var kindsFunction = new LuaFunctionExpressionSyntax();
        kindsFunction.AddStatement(new LuaReturnStatementSyntax(kindExpressions));
        typeDeclaration.AddMethod(LuaIdentifierNameSyntax.RecordMemberKinds, kindsFunction, false);
      }

      BuildRecordEqualsOfOtherTypes(typeSymbol, typeDeclaration);

      // A member given another name in Lua (one named like a key of the core, base or __index, which is settled once all
      // the code is read) is shown by its C# name: ToString reads the names from __memberNames__, which only such a record
      // has.
      if (members.Any(i => generator_.IsNeedRefactorName(i.Symbol.OriginalDefinition))) {
        var names = new List<LuaExpressionSyntax> { typeSymbol.Name.ToStringLiteral() };
        names.AddRange(members.Select(i => i.Name.ToStringLiteral()));
        var namesFunction = new LuaFunctionExpressionSyntax();
        namesFunction.AddStatement(new LuaReturnStatementSyntax(names));
        typeDeclaration.AddMethod(LuaIdentifierNameSyntax.RecordMemberNames, namesFunction, false);
      }

      // The core's Deconstruct gives the first members, which are a positional record's parameters unless its base record
      // has members of its own: record D(int A, int C) : B(A, 7) gives A and C, not B's A and B2. Such a record gets its own.
      var deconstruct = typeSymbol.GetMembers(LuaIdentifierNameSyntax.Deconstruct.ValueText).OfType<IMethodSymbol>().FirstOrDefault(i => i.IsImplicitlyDeclared);
      if (deconstruct != null && deconstruct.Parameters.Where((p, i) => i >= members.Count || members[i].Name != p.Name).Any()) {
        var deconstructFunction = new LuaFunctionExpressionSyntax();
        deconstructFunction.AddParameter(LuaIdentifierNameSyntax.This);
        var values = deconstruct.Parameters.Select(p => (LuaExpressionSyntax)LuaIdentifierNameSyntax.This.MemberAccess(GetRecordParameterField(typeSymbol, p.Name, p.Name))).ToList();
        deconstructFunction.AddStatement(new LuaReturnStatementSyntax(values));
        typeDeclaration.AddMethod(LuaIdentifierNameSyntax.Deconstruct, deconstructFunction, false);
      }
    }

    // A private static of a generic type named through other type arguments than its own (Pair<B, A>.count in Pair<A, B>,
    // Pool<List<T>>.count in Pool<T>) is a member of another constructed type, which a local of this type's chunk cannot
    // reach: it is made public, before the type is written (its declaration may stand before the use).
    private void ForcePublicStaticsNamedThroughOtherTypeArguments(INamedTypeSymbol typeSymbol, TypeDeclarationSyntax node) {
      bool isGeneric = false;
      for (var type = typeSymbol; type != null && !isGeneric; type = type.ContainingType) {
        isGeneric = type.IsGenericType;
      }
      if (!isGeneric) {
        return;
      }
      foreach (var access in node.DescendantNodes().OfType<MemberAccessExpressionSyntax>()) {
        if (access.Expression is not (GenericNameSyntax or MemberAccessExpressionSyntax { Name: GenericNameSyntax } or QualifiedNameSyntax { Right: GenericNameSyntax })) {
          continue;
        }
        var symbol = semanticModel_.GetSymbolInfo(access).Symbol;
        if (symbol != null && symbol.IsStatic && symbol.IsPrivate() && symbol.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Event or SymbolKind.Method
          && symbol.ContainingType is { IsGenericType: true } containingType && !containingType.EQ(containingType.OriginalDefinition)) {
          generator_.AddForcePublicSymbol(symbol);
        }
      }
    }

    private INamedTypeSymbol VisitTypeDeclaration(INamedTypeSymbol typeSymbol, TypeDeclarationSyntax node, LuaTypeDeclarationSyntax typeDeclaration) {
      if (typeSymbol.TypeParameters.Length == 0 && generator_.GetTypeDeclarationName(typeSymbol).ValueText != typeSymbol.Name) {
        typeDeclaration.AddShownName(typeSymbol.Name);
      }
      ForcePublicStaticsNamedThroughOtherTypeArguments(typeSymbol, node);
      if (node.Modifiers.IsPartial()) {
        if (typeSymbol.DeclaringSyntaxReferences.Length > 1) {
          generator_.AddPartialTypeDeclaration(typeSymbol, node, typeDeclaration, CurCompilationUnit);
          typeDeclaration.IsPartialMark = true;
        } else {
          BuildTypeDeclaration(typeSymbol, node, typeDeclaration);
        }
      } else {
        BuildTypeDeclaration(typeSymbol, node, typeDeclaration);
      }
      return typeSymbol;
    }

    // A private member of a generic partial type that a type nested in it names is read through the type, so it must be public
    // when its declaring part is written: that part may be written before the one holding the nested type, whose use would
    // otherwise mark it too late. The names are those the transform marks when it meets them (a nested type of a generic
    // one is not inside its closure: IsContainsInternalSymbol).
    private void ForcePublicMembersNamedByNestedTypesOfAnyPart(INamedTypeSymbol typeSymbol, IEnumerable<PartialTypeDeclaration> parts) {
      bool isGeneric = false;
      for (var type = typeSymbol; type != null && !isGeneric; type = type.ContainingType) {
        isGeneric = type.IsGenericType;
      }
      if (!isGeneric) {
        return;
      }
      foreach (var part in parts) {
        var semanticModel = generator_.GetSemanticModel(part.Node.SyntaxTree);
        foreach (var name in part.Node.DescendantNodes().OfType<IdentifierNameSyntax>()) {
          var symbol = semanticModel.GetSymbolInfo(name).Symbol;
          if (symbol == null || !symbol.IsPrivate() || symbol.Kind is not (SymbolKind.Field or SymbolKind.Property or SymbolKind.Event or SymbolKind.Method)) {
            continue;
          }
          if (symbol is IFieldSymbol { IsConst: true } || !symbol.ContainingType.OriginalDefinition.EQ(typeSymbol.OriginalDefinition)) {
            continue;
          }
          var enclosing = name.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault();
          if (enclosing != null && enclosing != part.Node && semanticModel.GetDeclaredSymbol(enclosing) is INamedTypeSymbol enclosingSymbol && !enclosingSymbol.IsContainsInternalSymbol(symbol)) {
            generator_.AddForcePublicSymbol(symbol);
          }
        }
      }
    }

    internal void AcceptPartialType(PartialTypeDeclaration major, IEnumerable<PartialTypeDeclaration> typeDeclarations) {
      compilationUnits_.Push(major.CompilationUnit);
      typeDeclarations_.Push(new TypeDeclarationInfo(major.Symbol, major.TypeDeclaration));

      List<LuaExpressionSyntax> attributes = new List<LuaExpressionSyntax>();
      foreach (var typeDeclaration in typeDeclarations) {
        semanticModel_ = generator_.GetSemanticModel(typeDeclaration.Node.SyntaxTree);
        var document = BuildDocumentationComment(typeDeclaration.Node);
        major.TypeDeclaration.AddDocument(document);

        var expressions = BuildAttributes(typeDeclaration.Node.AttributeLists);
        attributes.AddRange(expressions);
      }

      BuildTypeParameters(major.Symbol, major.Node, major.TypeDeclaration);
      var baseTypes = new List<BaseTypeSyntax>();
      var baseSymbols = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
      foreach (var typeDeclaration in typeDeclarations) {
        if (typeDeclaration.Node.BaseList != null) {
          foreach (var baseTypeSyntax in typeDeclaration.Node.BaseList.Types) {
            var semanticModel = generator_.GetSemanticModel(baseTypeSyntax.SyntaxTree);
            var baseTypeSymbol = semanticModel.GetTypeInfo(baseTypeSyntax.Type).Type;
            if (baseSymbols.Add(baseTypeSymbol)) {
              baseTypes.Add(baseTypeSyntax);
            }
          }
        }
      }

      if (baseTypes.Count > 0) {
        if (baseTypes.Count > 1) {
          var baseTypeIndex = baseTypes.FindIndex(generator_.IsBaseType);
          if (baseTypeIndex > 0) {
            var baseType = baseTypes[baseTypeIndex];
            baseTypes.RemoveAt(baseTypeIndex);
            baseTypes.Insert(0, baseType);
          }
        }
        BuildBaseTypes(major.Symbol, major.TypeDeclaration, baseTypes, true);
      }

      ForcePublicMembersNamedByNestedTypesOfAnyPart(major.Symbol, typeDeclarations);
      foreach (var typeDeclaration in typeDeclarations) {
        semanticModel_ = generator_.GetSemanticModel(typeDeclaration.Node.SyntaxTree);
        BuildTypeMembers(major.TypeDeclaration, typeDeclaration.Node);
      }

      CheckTypeDeclaration(major.Symbol, major.TypeDeclaration, attributes);
      typeDeclarations_.Pop();
      compilationUnits_.Pop();

      major.TypeDeclaration.IsPartialMark = false;
      major.CompilationUnit.AddTypeDeclarationCount();
    }

    private void GetTypeDeclarationName(BaseTypeDeclarationSyntax typeDeclaration, out LuaIdentifierNameSyntax name, out INamedTypeSymbol typeSymbol) {
      typeSymbol = semanticModel_.GetDeclaredSymbol(typeDeclaration);
      name = generator_.GetTypeDeclarationName(typeSymbol);
    }

    public override LuaSyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node) {
      GetTypeDeclarationName(node, out var name, out var typeSymbol);
      LuaClassDeclarationSyntax classDeclaration = new LuaClassDeclarationSyntax(name);
      VisitTypeDeclaration(typeSymbol, node, classDeclaration);
      return classDeclaration;
    }

    public override LuaSyntaxNode VisitStructDeclaration(StructDeclarationSyntax node) {
      GetTypeDeclarationName(node, out var name, out var typeSymbol);
      LuaStructDeclarationSyntax structDeclaration = new LuaStructDeclarationSyntax(name);
      VisitTypeDeclaration(typeSymbol, node, structDeclaration);
      return structDeclaration;
    }

    public override LuaSyntaxNode VisitInterfaceDeclaration(InterfaceDeclarationSyntax node) {
      GetTypeDeclarationName(node, out var name, out var typeSymbol);
      var interfaceDeclaration = new LuaInterfaceDeclarationSyntax(name);
      VisitTypeDeclaration(typeSymbol, node, interfaceDeclaration);
      return interfaceDeclaration;
    }

    private void VisitEnumDeclaration(INamedTypeSymbol typeSymbol, EnumDeclarationSyntax node, LuaEnumDeclarationSyntax enumDeclaration) {
      typeDeclarations_.Push(new TypeDeclarationInfo(typeSymbol, enumDeclaration));
      var document = BuildDocumentationComment(node);
      enumDeclaration.AddDocument(document);
      var attributes = BuildAttributes(node.AttributeLists);
      foreach (var member in node.Members) {
        var statement = member.Accept<LuaKeyValueTableItemSyntax>(this);
        enumDeclaration.Add(statement);
      }
      var renamed = node.Members.Where(i => LuaSyntaxNode.IsMethodReservedWord(i.Identifier.ValueText)).ToList();
      if (renamed.Count > 0) {
        var names = new LuaTableExpression();
        foreach (var member in renamed) {
          names.Add(GetMemberName(semanticModel_.GetDeclaredSymbol(member)), new LuaStringLiteralExpressionSyntax(member.Identifier.ValueText));
        }
        enumDeclaration.Add(new LuaKeyValueTableItemSyntax(LuaIdentifierNameSyntax.RecordMemberNames, names));
      }
      // The core names a combination of a [Flags] enum's members as .NET does ("A, C").
      if (typeSymbol.GetAttributes().Any(i => i.AttributeClass is { Name: "FlagsAttribute", ContainingNamespace.Name: "System" })) {
        enumDeclaration.Add(new LuaKeyValueTableItemSyntax((LuaIdentifierNameSyntax)"__flags__", LuaIdentifierLiteralExpressionSyntax.True));
      }
      CheckTypeDeclaration(typeSymbol, enumDeclaration, attributes);
      typeDeclarations_.Pop();
      generator_.AddEnumDeclaration(typeSymbol, enumDeclaration);
    }

    public override LuaSyntaxNode VisitEnumDeclaration(EnumDeclarationSyntax node) {
      GetTypeDeclarationName(node, out var name, out var typeSymbol);
      LuaEnumDeclarationSyntax enumDeclaration = new LuaEnumDeclarationSyntax(typeSymbol.ToString(), name, CurCompilationUnit);
      VisitEnumDeclaration(typeSymbol, node, enumDeclaration);
      return enumDeclaration;
    }

    public override LuaSyntaxNode VisitRecordDeclaration(RecordDeclarationSyntax node) {
      GetTypeDeclarationName(node, out var name, out var typeSymbol);
      LuaClassDeclarationSyntax classDeclaration = new LuaClassDeclarationSyntax(name);
      VisitTypeDeclaration(typeSymbol, node, classDeclaration);
      return classDeclaration;
    }

    public override LuaSyntaxNode VisitDelegateDeclaration(DelegateDeclarationSyntax node) {
      return LuaStatementSyntax.Empty;
    }

    private void VisitYield(IMethodSymbol symbol, LuaFunctionExpressionSyntax function) {
      var returnTypeSymbol = (INamedTypeSymbol)symbol.ReturnType;
      string name = LuaSyntaxNode.Tokens.Yield + returnTypeSymbol.Name;
      var invokeExpression = LuaIdentifierNameSyntax.System.MemberAccess(name).Invocation();
      var wrapFunction = new LuaFunctionExpressionSyntax();
      if (symbol.IsAsync) {
        wrapFunction.AddParameter(LuaIdentifierNameSyntax.Async);
      }

      var parameters = function.ParameterList.Parameters;
      wrapFunction.ParameterList.Parameters.AddRange(parameters);
      wrapFunction.AddStatements(function.Body.Statements);
      invokeExpression.AddArgument(wrapFunction);
      if (returnTypeSymbol.IsGenericType) {
        var typeName = returnTypeSymbol.TypeArguments.First();
        var expression = GetTypeName(typeName);
        invokeExpression.AddArgument(expression);
      } else {
        invokeExpression.AddArgument(LuaIdentifierNameSyntax.Object);
      }

      invokeExpression.ArgumentList.Arguments.AddRange(parameters);
      var returnStatement = new LuaReturnStatementSyntax(invokeExpression);
      function.Body.Statements.Clear();
      function.AddStatement(returnStatement);
    }

    private void VisitAsync(bool returnsVoid, LuaFunctionExpressionSyntax function) {
      var invokeExpression = LuaIdentifierNameSyntax.System.MemberAccess(LuaIdentifierNameSyntax.Async).Invocation();
      var wrapFunction = new LuaFunctionExpressionSyntax();

      var parameters = function.ParameterList.Parameters;
      wrapFunction.AddParameter(LuaIdentifierNameSyntax.Async);
      wrapFunction.ParameterList.Parameters.AddRange(parameters);
      wrapFunction.AddStatements(function.Body.Statements);
      invokeExpression.AddArgument(wrapFunction);
      invokeExpression.AddArgument(returnsVoid ? LuaIdentifierNameSyntax.True : LuaIdentifierNameSyntax.Nil);
      invokeExpression.ArgumentList.Arguments.AddRange(parameters);

      function.Body.Statements.Clear();
      if (returnsVoid) {
        function.AddStatement(invokeExpression);
      } else {
        function.AddStatement(new LuaReturnStatementSyntax(invokeExpression));
      }
    }

    private sealed class MethodDeclarationResult {
      public IMethodSymbol Symbol;
      public LuaFunctionExpressionSyntax Function;
      public bool IsPrivate;
      public LuaIdentifierNameSyntax Name;
      public LuaDocumentStatement Document;
      public List<LuaExpressionSyntax> Attributes;
      public bool IsIgnore => Document is {HasIgnoreAttribute: true};
      public bool IsMetadata => Document is {HasMetadataAttribute: true};
    }

    private void AddMethodMetaData(MethodDeclarationResult result, bool isMoreThanLocalVariables = false) {
      var table = new LuaTableExpression { IsSingleLine = true };
      table.Add(new LuaStringLiteralExpressionSyntax(result.Symbol.Name));
      table.Add(result.Symbol.GetMetaDataAttributeFlags());
      if (isMoreThanLocalVariables) {
        table.Add(LuaIdentifierNameSyntax.MoreManyLocalVarTempTable.MemberAccess(result.Name));
      } else {
        table.Add(result.Name);
      }
      var parameters = result.Symbol.Parameters.Select(i => GetTypeNameOfMetadata(i.Type)).ToList();
      if (!result.Symbol.ReturnsVoid) {
        parameters.Add(GetTypeNameOfMetadata(result.Symbol.ReturnType));
      }
      if (result.Symbol.IsGenericMethod) {
        var function = new LuaFunctionExpressionSyntax();
        function.AddParameters(result.Symbol.TypeParameters.Select(i => (LuaIdentifierNameSyntax)i.Name));
        function.AddStatement(new LuaReturnStatementSyntax(parameters));
        table.Add(function);
      } else {
        table.AddRange(parameters);
      }

      table.AddRange(result.Attributes);
      CurType.AddMethodMetaData(table);
    }

    private MethodDeclarationResult BuildMethodDeclaration(
      CSharpSyntaxNode node,
      SyntaxList<AttributeListSyntax> attributeLists,
      ParameterListSyntax parameterList,
      TypeParameterListSyntax typeParameterList,
      BlockSyntax body,
      ArrowExpressionClauseSyntax expressionBody) {
      IMethodSymbol symbol = (IMethodSymbol)semanticModel_.GetDeclaredSymbol(node);
      var refOrOutParameters = new List<LuaExpressionSyntax>();
      MethodInfo methodInfo = new MethodInfo(symbol, refOrOutParameters);
      methodInfos_.Push(methodInfo);

      var methodName = symbol.MethodKind == MethodKind.LocalFunction
        ? GetLocalMethodName(symbol, node)
        : GetMemberName(symbol);
      LuaFunctionExpressionSyntax function = new LuaFunctionExpressionSyntax();
      PushFunction(function);

      var document = BuildDocumentationComment(node);
      bool isPrivate = symbol.IsPrivate() && symbol.ExplicitInterfaceImplementations.IsEmpty;
      if (!symbol.IsStatic && symbol.MethodKind != MethodKind.LocalFunction) {
        function.AddParameter(LuaIdentifierNameSyntax.This);
        if (isPrivate) {
          if (generator_.IsForcePublicSymbol(symbol) || generator_.IsMonoBehaviourSpecialMethod(symbol)) {
            isPrivate = false;
          }
        }
      } else if (symbol.IsMainEntryPoint()) {
        isPrivate = false;
        generator_.SetMainEntryPoint(symbol, node);
      } else if (isPrivate && generator_.IsForcePublicSymbol(symbol)) {
        isPrivate = false;
      }

      var attributes = BuildAttributes(attributeLists);
      foreach (var parameterNode in parameterList.Parameters) {
        var parameter = parameterNode.Accept<LuaIdentifierNameSyntax>(this);
        function.AddParameter(parameter);
        if (parameterNode.Modifiers.IsOutOrRef()) {
          refOrOutParameters.Add(parameter);
        } else if (parameterNode.Modifiers.IsParams() && generator_.HasParamsAttribute(symbol)) {
          function.ParameterList.Parameters[^1] = LuaSyntaxNode.Tokens.Params;
        }
      }

      if (typeParameterList != null) {
        var typeParameters = typeParameterList.Accept<LuaParameterListSyntax>(this);
        function.AddParameters(typeParameters.Parameters);
      }

      if (body != null) {
        var block = body.Accept<LuaBlockSyntax>(this);
        function.AddStatements(block.Statements);
      } else {
        var expression = expressionBody.AcceptExpression(this);
        if (symbol.ReturnsVoid) {
          if (expression is LuaIdentifierNameSyntax or LuaMemberAccessExpressionSyntax) {
          } else {
            function.AddStatement(expression);
          }
        } else {
          var returnStatement = new LuaReturnStatementSyntax(expression);
          returnStatement.Expressions.AddRange(refOrOutParameters);
          function.AddStatement(returnStatement);
        }
      }

      if (methodInfo.HasYield) {
        VisitYield(symbol, function);
      } else if (symbol.IsAsync) {
        VisitAsync(symbol.ReturnsVoid, function);
      } else {
        if (symbol.ReturnsVoid && refOrOutParameters.Count > 0) {
          function.AddStatement(new LuaReturnStatementSyntax(refOrOutParameters));
        }
      }

      PopFunction();
      methodInfos_.Pop();
      return new MethodDeclarationResult {
        Symbol = symbol,
        Name = methodName,
        Function = function,
        IsPrivate = isPrivate,
        Document = document,
        Attributes = attributes,
      };
    }

    private bool IsCurTypeExportMetadataAll {
      get {
        return generator_.Setting.IsExportMetadata || CurType.IsExportMetadataAll;
      }
    }

    private bool IsCurTypeSerializable {
      get {
        return IsCurTypeExportMetadataAll || CurTypeSymbol.IsSerializable;
      }
    }

    private bool IsExportMethodDeclaration(BaseMethodDeclarationSyntax node) {
      return (node.Body != null || node.ExpressionBody != null) && !generator_.HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Ignore);
    }

    public override LuaSyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node) {
      if (IsExportMethodDeclaration(node)) {
        var result = BuildMethodDeclaration(node, node.AttributeLists, node.ParameterList, node.TypeParameterList, node.Body, node.ExpressionBody);
        AddEqualsOfOtherTypesPrologue(result.Symbol, result.Function);
        bool isMoreThanLocalVariables = IsMoreThanLocalVariables(result.Symbol);
        CurType.AddMethod(result.Name, result.Function, result.IsPrivate, result.Document, isMoreThanLocalVariables, result.Symbol.IsInterfaceDefaultMethod());
        if (IsCurTypeExportMetadataAll || result.Attributes.Count > 0 || result.IsMetadata) {
          AddMethodMetaData(result, isMoreThanLocalVariables);
        }
        return result.Function;
      }
      return base.VisitMethodDeclaration(node);
    }

    // A class or struct with an Equals of a class type (IEquatable<C>) and one of a number, string or bool (IEquatable<int>): an interface
    // call on either names Equals, whichever T it is, so the first of them tells the argument by its Lua type and gives a number, a string
    // or a bool to the other (a record has its own, BuildRecordEqualsOfOtherTypes). Only such a type gets the lines.
    private void AddEqualsOfOtherTypesPrologue(IMethodSymbol symbol, LuaFunctionExpressionSyntax function) {
      if (symbol is not { Name: "Equals", IsStatic: false, IsOverride: false, MethodKind: MethodKind.Ordinary, Parameters.Length: 1 } || symbol.ContainingType.IsRecord) {
        return;
      }
      if (GetLuaTypeOfPlainValue(symbol.Parameters[0].Type) != null || symbol.Parameters[0].Type.SpecialType == SpecialType.System_Object) {
        return;
      }
      var others = symbol.ContainingType.GetMembers("Equals").OfType<IMethodSymbol>().Where(i => i is { IsStatic: false, IsOverride: false, MethodKind: MethodKind.Ordinary, Parameters.Length: 1 }
        && !i.IsImplicitlyDeclared && GetLuaTypeOfPlainValue(i.Parameters[0].Type) != null).ToList();
      if (others.Count == 0 || function.ParameterList.Parameters.Count < 2) {
        return;
      }
      var parameter = function.ParameterList.Parameters[1];
      int index = 0;
      foreach (var method in others) {
        var isType = new LuaInvocationExpressionSyntax((LuaIdentifierNameSyntax)"type", parameter).Binary(LuaSyntaxNode.Tokens.EqualsEquals, new LuaStringLiteralExpressionSyntax(GetLuaTypeOfPlainValue(method.Parameters[0].Type)));
        var statement = new LuaIfStatementSyntax(isType);
        statement.Body.AddStatement(new LuaReturnStatementSyntax(LuaIdentifierNameSyntax.This.MemberAccess(GetMemberName(method), true).Invocation(parameter)));
        function.Body.Statements.Insert(index++, statement);
      }
    }

    private LuaExpressionSyntax BuildEnumNoConstantDefaultValue(ITypeSymbol typeSymbol) {
      var typeName = GetTypeName(typeSymbol);
      var field = typeSymbol.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(i => i.ConstantValue.Equals(0));
      if (field != null) {
        return typeName.MemberAccess(field.Name);
      }
      return typeName.Invocation(LuaNumberLiteralExpressionSyntax.Zero);
    }

    private LuaExpressionSyntax GetPredefinedValueTypeDefaultValue(ITypeSymbol typeSymbol) {
      switch (typeSymbol.SpecialType) {
        case SpecialType.None: {
          if (typeSymbol.TypeKind == TypeKind.Enum) {
            if (!generator_.IsConstantEnum(typeSymbol)) {
              return BuildEnumNoConstantDefaultValue(typeSymbol);
            }
            return LuaNumberLiteralExpressionSyntax.Zero;
          }

          if (typeSymbol.IsTimeSpanType()) {
            return BuildDefaultValue(LuaIdentifierNameSyntax.TimeSpan);
          }
          return null;
        }
        case SpecialType.System_Boolean: {
          return new LuaIdentifierLiteralExpressionSyntax(LuaIdentifierNameSyntax.False);
        }
        case SpecialType.System_Char: {
          return new LuaCharacterLiteralExpression(default);
        }
        case SpecialType.System_SByte:
        case SpecialType.System_Byte:
        case SpecialType.System_Int16:
        case SpecialType.System_UInt16:
        case SpecialType.System_Int32:
        case SpecialType.System_UInt32:
        case SpecialType.System_Int64:
        case SpecialType.System_UInt64: {
          return LuaNumberLiteralExpressionSyntax.Zero;
        }
        case SpecialType.System_Single:
        case SpecialType.System_Double: {
          return LuaNumberLiteralExpressionSyntax.ZeroFloat;
        }
        case SpecialType.System_DateTime: {
          return BuildDefaultValue(LuaIdentifierNameSyntax.DateTime);
        }
        default:
          return null;
      }
    }

    private static LuaInvocationExpressionSyntax BuildDefaultValue(LuaExpressionSyntax typeExpression) {
      return new(LuaIdentifierNameSyntax.SystemDefault, typeExpression);
    }

    private void AddFieldMetaData(IFieldSymbol symbol, LuaIdentifierNameSyntax fieldName, List<LuaExpressionSyntax> attributes) {
      var data = new LuaTableExpression { IsSingleLine = true };
      data.Add(new LuaStringLiteralExpressionSyntax(symbol.Name));
      data.Add(symbol.GetMetaDataAttributeFlags());
      data.Add(GetTypeNameOfMetadata(symbol.Type));
      if (generator_.IsNeedRefactorName(symbol)) {
        data.Add(new LuaStringLiteralExpressionSyntax(fieldName));
      }
      data.AddRange(attributes);
      CurType.AddFieldMetaData(data);
    }

    private void VisitBaseFieldDeclarationSyntax(BaseFieldDeclarationSyntax node) {
      if (!node.Modifiers.IsConst()) {
        bool isStatic = node.Modifiers.IsStatic();
        bool isReadOnly = node.Modifiers.IsReadOnly();
        var attributes = BuildAttributes(node.AttributeLists);
        var type = node.Declaration.Type;
        ITypeSymbol typeSymbol = (ITypeSymbol)semanticModel_.GetSymbolInfo(type).Symbol;
        bool isImmutable = typeSymbol.IsImmutable();
        foreach (var variable in node.Declaration.Variables) {
          var variableSymbol = semanticModel_.GetDeclaredSymbol(variable);
          if (variableSymbol.IsAbstract || variableSymbol.IsExtern || generator_.HasCSharpLuaAttribute(variableSymbol.GetDeclaringSyntaxNode(), LuaDocumentStatement.AttributeFlags.Ignore)) {
            continue;
          }

          if (node.IsKind(SyntaxKind.EventFieldDeclaration)) {
            var eventSymbol = (IEventSymbol)variableSymbol;
            if (!IsEventField(eventSymbol)) {
              var eventName = GetMemberName(eventSymbol);
              var innerName = generator_.GetInnerName(eventSymbol);  // a raise read before may have named it
              LuaExpressionSyntax valueExpression = GetFieldValueExpression(typeSymbol, variable.Initializer?.Value, out bool valueIsLiteral, out var statements);
              LuaExpressionSyntax typeExpression = null;
              if (isStatic) {
                typeExpression = GetTypeName(eventSymbol.ContainingType);
              }
              var (add, remove) = CurType.AddEvent(eventName, innerName, valueExpression, isImmutable && valueIsLiteral, isStatic, eventSymbol.IsPrivate(), typeExpression, statements);
              if (attributes.Count > 0 || generator_.HasMetadataAttribute(variableSymbol)) {
                AddPropertyOrEventMetaData(variableSymbol, new PropertyMethodResult(add), new PropertyMethodResult(remove), null, attributes);
              }
              continue;
            }
          }

          bool isPrivate = generator_.IsPrivate(variableSymbol);
          var fieldName = GetMemberName(variableSymbol);
          var value = variable.Initializer?.Value;
          bool isMoreThanLocalVariables = IsMoreThanLocalVariables(variableSymbol);
          bool isMoreThanUpValueStaticInit = false;
          if (IsLuaClassic && value != null && !isImmutable && isStatic && (isPrivate || isReadOnly)) {
            isMoreThanUpValueStaticInit = IsMoreThanUpValueStaticInitField(variableSymbol);
          }
          AddField(fieldName, typeSymbol, value, isImmutable && generator_.IsTextKeptOnClassTable(variableSymbol, typeSymbol, isStatic), isStatic, isPrivate, isReadOnly, isMoreThanLocalVariables, isMoreThanUpValueStaticInit);
          if (IsCurTypeSerializable || attributes.Count > 0 || generator_.HasMetadataAttribute(variableSymbol)) {
            if (variableSymbol.Kind == SymbolKind.Field) {
              AddFieldMetaData((IFieldSymbol)variableSymbol, fieldName, attributes);
            } else {
              AddPropertyOrEventMetaData(variableSymbol, null, null, fieldName, attributes);
            }
          }
        }
      } else {
        var type = node.Declaration.Type;
        ITypeSymbol typeSymbol = (ITypeSymbol)semanticModel_.GetSymbolInfo(type).Symbol;
        if (typeSymbol.SpecialType == SpecialType.System_String) {
          foreach (var variable in node.Declaration.Variables) {
            var constValue = semanticModel_.GetConstantValue(variable.Initializer.Value);
            Contract.Assert(constValue.HasValue);
            string v = (string)constValue.Value;
            if (v?.Length > kStringConstInlineCount) {
              var variableSymbol = semanticModel_.GetDeclaredSymbol(variable);
              bool isPrivate = generator_.IsPrivate(variableSymbol);
              var fieldName = GetMemberName(variableSymbol);
              bool isMoreThanLocalVariables = IsMoreThanLocalVariables(variableSymbol);
              AddField(fieldName, typeSymbol, variable.Initializer.Value, true, true, isPrivate, true, isMoreThanLocalVariables);
            }
          }
        }
      }
    }

    public override LuaSyntaxNode VisitFieldDeclaration(FieldDeclarationSyntax node) {
      VisitBaseFieldDeclarationSyntax(node);
      return base.VisitFieldDeclaration(node);
    }

    private LuaExpressionSyntax GetFieldValueExpression(ITypeSymbol typeSymbol, ExpressionSyntax expression, out bool valueIsLiteral, out List<LuaStatementSyntax> statements) {
      LuaExpressionSyntax valueExpression = null;
      valueIsLiteral = false;
      statements = null;

      if (expression != null && !expression.IsKind(SyntaxKind.NullLiteralExpression)) {
        var function = new LuaFunctionExpressionSyntax();
        PushFunction(function);
        valueExpression = VisitExpression(expression);
        PopFunction();
        if (function.Body.Statements.Count > 0) {
          statements = function.Body.Statements;
        }
        LuaExpressionSyntax v = valueExpression;
        if (valueExpression is LuaPrefixUnaryExpressionSyntax prefixUnaryExpression) {
          v = prefixUnaryExpression.Operand;
        }
        valueIsLiteral = v is LuaLiteralExpressionSyntax;
      }

      if (valueExpression == null) {
        if (typeSymbol.IsMaybeValueType() && !typeSymbol.IsNullableType()) {
          var defaultValue = GetPredefinedValueTypeDefaultValue(typeSymbol);
          if (defaultValue != null) {
            valueExpression = defaultValue;
            valueIsLiteral = defaultValue is LuaLiteralExpressionSyntax;
          } else {
            valueExpression = GetDefaultValueExpression(typeSymbol);
          }
        }
      }
      return valueExpression;
    }

    private void AddField(LuaIdentifierNameSyntax name, ITypeSymbol typeSymbol, ExpressionSyntax expression, bool isImmutable, bool isStatic, bool isPrivate, bool isReadOnly, bool isMoreThanLocalVariables = false, bool isMoreThanUpValueStaticInit = false) {
      var valueExpression = GetFieldValueExpression(typeSymbol, expression, out bool valueIsLiteral, out var statements);
      CurType.AddField(name, valueExpression, isImmutable && valueIsLiteral, isStatic, isPrivate, isReadOnly, statements, isMoreThanLocalVariables, isMoreThanUpValueStaticInit);
    }

    private sealed class PropertyMethodResult {
      public LuaPropertyOrEventIdentifierNameSyntax Name { get; }
      public List<LuaExpressionSyntax> Attributes { get; }

      public PropertyMethodResult(LuaPropertyOrEventIdentifierNameSyntax name, List<LuaExpressionSyntax> attributes = null) {
        Name = name;
        Attributes = attributes;
      }
    }

    private void AddPropertyOrEventMetaData(ISymbol symbol, PropertyMethodResult get, PropertyMethodResult set, LuaIdentifierNameSyntax name, List<LuaExpressionSyntax> attributes) {
      bool isProperty = symbol.Kind == SymbolKind.Property;
      PropertyMethodKind kind;
      if (get != null) {
        kind = set != null ? PropertyMethodKind.Both : PropertyMethodKind.GetOnly;
      } else {
        kind = set != null ? PropertyMethodKind.SetOnly : PropertyMethodKind.Field;
      }
      var data = new LuaTableExpression { IsSingleLine = true };
      data.Add(new LuaStringLiteralExpressionSyntax(symbol.Name));
      data.Add(symbol.GetMetaDataAttributeFlags(kind));
      var type = isProperty ? ((IPropertySymbol)symbol).Type : ((IEventSymbol)symbol).Type;
      data.Add(GetTypeNameOfMetadata(type));
      if (kind == PropertyMethodKind.Field) {
        if (generator_.IsNeedRefactorName(symbol)) {
          data.Add(new LuaStringLiteralExpressionSyntax(name));
        }
      } else {
        if (get != null) {
          if (get.Attributes.IsNullOrEmpty()) {
            data.Add(get.Name);
          } else {
            var getTable = new LuaTableExpression();
            getTable.Add(get.Name);
            getTable.AddRange(get.Attributes);
            data.Add(getTable);
          }
        }
        if (set != null) {
          if (set.Attributes.IsNullOrEmpty()) {
            data.Add(set.Name);
          } else {
            var setTable = new LuaTableExpression();
            setTable.Add(set.Name);
            setTable.AddRange(set.Attributes);
            data.Add(setTable);
          }
        }
      }
      data.AddRange(attributes);
      if (isProperty) {
        CurType.AddPropertyMetaData(data);
      } else {
        CurType.AddEventMetaData(data);
      }
    }

    public override LuaSyntaxNode VisitPropertyDeclaration(PropertyDeclarationSyntax node) {
      var symbol = semanticModel_.GetDeclaredSymbol(node);
      if (!symbol.IsAbstract && !symbol.IsExtern && !generator_.HasCSharpLuaAttribute(symbol.GetDeclaringSyntaxNode(), LuaDocumentStatement.AttributeFlags.Ignore)) {
        bool isStatic = symbol.IsStatic;
        bool isPrivate = generator_.IsPrivate(symbol) && symbol.ExplicitInterfaceImplementations.IsEmpty;
        bool hasGet = false;
        bool hasSet = false;
        var propertyName = GetMemberName(symbol);
        var attributes = BuildAttributes(node.AttributeLists);
        PropertyMethodResult getMethod = null;
        PropertyMethodResult setMethod = null;
        if (node.AccessorList != null) {
          bool hasFieldKeyword = node.AccessorList.Accessors.Any(a => a.DescendantNodes().OfType<FieldExpressionSyntax>().Any());
          if (hasFieldKeyword) {
            var innerName = generator_.GetInnerName(symbol);
            var valueExpression = GetFieldValueExpression(symbol.Type, node.Initializer?.Value, out bool valueIsLiteral, out var statements);
            CurType.AddField(innerName, valueExpression, symbol.Type.IsImmutable() && valueIsLiteral && generator_.IsTextKeptOnClassTable(symbol, symbol.Type, symbol.IsStatic), symbol.IsStatic, isPrivate, false, statements, false, false);
          }
          foreach (var accessor in node.AccessorList.Accessors) {
            if (accessor.Body != null || accessor.ExpressionBody != null) {
              var accessorSymbol = semanticModel_.GetDeclaredSymbol(accessor);
              var methodInfo = new MethodInfo(accessorSymbol);
              methodInfos_.Push(methodInfo);
              bool isGet = accessor.IsKind(SyntaxKind.GetAccessorDeclaration);
              var functionExpression = new LuaFunctionExpressionSyntax();
              if (!isStatic) {
                functionExpression.AddParameter(LuaIdentifierNameSyntax.This);
              }
              PushFunction(functionExpression);
              if (accessor.Body != null) {
                var block = accessor.Body.Accept<LuaBlockSyntax>(this);
                functionExpression.AddStatements(block.Statements);
              } else {
                var bodyExpression = accessor.ExpressionBody.AcceptExpression(this);
                if (isGet) {
                  functionExpression.AddStatement(new LuaReturnStatementSyntax(bodyExpression));
                } else {
                  if (bodyExpression != LuaExpressionSyntax.EmptyExpression) {
                    functionExpression.AddStatement(bodyExpression);
                  }
                }
              }
              if (methodInfo.HasYield) {
                VisitYield(accessorSymbol, functionExpression);
              }
              PopFunction();
              methodInfos_.Pop();

              var name = new LuaPropertyOrEventIdentifierNameSyntax(true, propertyName);
              CurType.AddMethod(name, functionExpression, isPrivate, null, IsMoreThanLocalVariables(accessorSymbol));

              var methodAttributes = BuildAttributes(accessor.AttributeLists);
              if (isGet) {
                Contract.Assert(!hasGet);
                hasGet = true;
                getMethod = new PropertyMethodResult(name, methodAttributes);
              } else {
                Contract.Assert(!hasSet);
                functionExpression.AddParameter(LuaIdentifierNameSyntax.Value);
                name.IsGetOrAdd = false;
                hasSet = true;
                setMethod = new PropertyMethodResult(name, methodAttributes);
              }
            }
          }
        } else {
          Contract.Assert(!hasGet);
          methodInfos_.Push(new MethodInfo(symbol.GetMethod));
          var name = new LuaPropertyOrEventIdentifierNameSyntax(true, propertyName);
          var functionExpression = new LuaFunctionExpressionSyntax();
          PushFunction(functionExpression);
          var expression = node.ExpressionBody.AcceptExpression(this);
          PopFunction();
          methodInfos_.Pop();

          if (!isStatic) {
            functionExpression.AddParameter(LuaIdentifierNameSyntax.This);
          }
          var returnStatement = new LuaReturnStatementSyntax(expression);
          functionExpression.AddStatement(returnStatement);
          CurType.AddMethod(name, functionExpression, isPrivate, null, IsMoreThanLocalVariables(symbol.GetMethod));
          hasGet = true;
          getMethod = new PropertyMethodResult(name);
        }

        if (!hasGet && !hasSet) {
          ITypeSymbol typeSymbol = symbol.Type;
          bool isImmutable = typeSymbol.IsImmutable() && generator_.IsTextKeptOnClassTable(symbol, typeSymbol, isStatic);
          bool isField = IsPropertyField(semanticModel_.GetDeclaredSymbol(node));
          if (isField) {
            bool isReadOnly = IsReadOnlyProperty(node);
            AddField(propertyName, typeSymbol, node.Initializer?.Value, isImmutable, isStatic, isPrivate, isReadOnly);
          } else {
            var innerName = AddInnerName(symbol);
            var valueExpression = GetFieldValueExpression(typeSymbol, node.Initializer?.Value, out bool valueIsLiteral, out var statements);
            LuaExpressionSyntax typeExpression = null;
            if (isStatic) {
              typeExpression = GetTypeName(symbol.ContainingType);
            }
            bool isGetOnly = symbol.SetMethod == null;
            var (getName, setName) = CurType.AddProperty(propertyName, innerName, valueExpression, isImmutable && valueIsLiteral, isStatic, isPrivate, typeExpression, statements, isGetOnly);
            getMethod = new PropertyMethodResult(getName);
            setMethod = isGetOnly ? null : new PropertyMethodResult(setName);
          }
        }

        if (IsCurTypeSerializable || attributes.Count > 0 || generator_.HasMetadataAttribute(symbol)) {
          AddPropertyOrEventMetaData(symbol, getMethod, setMethod, propertyName, attributes);
        }
      }

      return base.VisitPropertyDeclaration(node);
    }

    private bool IsReadOnlyProperty(PropertyDeclarationSyntax node) {
      return node.AccessorList.Accessors.Count == 1 && node.AccessorList.Accessors[0].Body == null;
    }

    public override LuaSyntaxNode VisitEventDeclaration(EventDeclarationSyntax node) {
      var symbol = semanticModel_.GetDeclaredSymbol(node);
      if (!symbol.IsAbstract && !symbol.IsExtern && !generator_.HasCSharpLuaAttribute(symbol.GetDeclaringSyntaxNode(), LuaDocumentStatement.AttributeFlags.Ignore)) {
        var attributes = BuildAttributes(node.AttributeLists);
        bool isStatic = symbol.IsStatic;
        // A private event a nested type of a generic one reads through its type is made public, as a property is.
        bool isPrivate = generator_.IsPrivate(symbol) && symbol.ExplicitInterfaceImplementations.IsEmpty;
        var eventName = GetMemberName(symbol);
        PropertyMethodResult addMethod = null;
        PropertyMethodResult removeMethod = null;
        foreach (var accessor in node.AccessorList.Accessors) {
          var methodAttributes = BuildAttributes(accessor.AttributeLists);
          var functionExpression = new LuaFunctionExpressionSyntax();
          if (!isStatic) {
            functionExpression.AddParameter(LuaIdentifierNameSyntax.This);
          }
          functionExpression.AddParameter(LuaIdentifierNameSyntax.Value);
          PushFunction(functionExpression);
          if (accessor.Body != null) {
            var block = accessor.Body.Accept<LuaBlockSyntax>(this);
            functionExpression.AddStatements(block.Statements);
          } else {
            var bodyExpression = accessor.ExpressionBody.AcceptExpression(this);
            functionExpression.AddStatement(bodyExpression);
          }
          PopFunction();
          var name = new LuaPropertyOrEventIdentifierNameSyntax(false, eventName);
          CurType.AddMethod(name, functionExpression, isPrivate, null, IsMoreThanLocalVariables(semanticModel_.GetDeclaredSymbol(accessor)));
          if (accessor.IsKind(SyntaxKind.RemoveAccessorDeclaration)) {
            name.IsGetOrAdd = false;
            removeMethod = new PropertyMethodResult(name, methodAttributes);
          } else {
            addMethod = new PropertyMethodResult(name, methodAttributes);
          }
        }

        if (attributes.Count > 0 || generator_.HasMetadataAttribute(symbol)) {
          AddPropertyOrEventMetaData(symbol, addMethod, removeMethod, null, attributes);
        }
      }
      return base.VisitEventDeclaration(node);
    }

    public override LuaSyntaxNode VisitEventFieldDeclaration(EventFieldDeclarationSyntax node) {
      VisitBaseFieldDeclarationSyntax(node);
      return base.VisitEventFieldDeclaration(node);
    }

    public override LuaSyntaxNode VisitEnumMemberDeclaration(EnumMemberDeclarationSyntax node) {
      IFieldSymbol symbol = semanticModel_.GetDeclaredSymbol(node);
      Contract.Assert(symbol.HasConstantValue);
      LuaIdentifierNameSyntax identifier = node.Identifier.ValueText;
      // A member named like a key the core keeps in a type's table (class, __name__, __metadata__) took the key's place: it
      // is given another name, as a class's member is, and the enum lists its C# name in __memberNames__.
      if (LuaSyntaxNode.IsMethodReservedWord(identifier.ValueText)) {
        identifier = GetMemberName(symbol);
      }
      var attributes = BuildAttributes(node.AttributeLists);
      if (IsCurTypeSerializable || attributes.Count > 0 || generator_.HasMetadataAttribute(CurTypeSymbol)) {
        AddFieldMetaData(symbol, identifier, attributes);
      }
      var value = GetLiteralExpression(symbol.ConstantValue);
      return new LuaKeyValueTableItemSyntax(identifier, value);
    }

    public override LuaSyntaxNode VisitIndexerDeclaration(IndexerDeclarationSyntax node) {
      var symbol = semanticModel_.GetDeclaredSymbol(node);
      if (!symbol.IsAbstract && !symbol.IsExtern && !generator_.HasCSharpLuaAttribute(symbol.GetDeclaringSyntaxNode(), LuaDocumentStatement.AttributeFlags.Ignore)) {
        bool isPrivate = symbol.IsPrivate();
        var indexName = GetMemberName(symbol);
        var parameterList = node.ParameterList.Accept<LuaParameterListSyntax>(this);

        void Fill(IMethodSymbol accessorSymbol, Action<LuaFunctionExpressionSyntax, LuaPropertyOrEventIdentifierNameSyntax> action) {
          var methodInfo = new MethodInfo(accessorSymbol);
          methodInfos_.Push(methodInfo);
          var function = new LuaFunctionExpressionSyntax();
          function.AddParameter(LuaIdentifierNameSyntax.This);
          function.ParameterList.Parameters.AddRange(parameterList.Parameters);
          var name = new LuaPropertyOrEventIdentifierNameSyntax(true, indexName);
          PushFunction(function);
          action(function, name);
          PopFunction();
          methodInfos_.Pop();
          CurType.AddMethod(name, function, isPrivate, null, IsMoreThanLocalVariables(accessorSymbol));
        }

        if (node.AccessorList != null) {
          foreach (var accessor in node.AccessorList.Accessors) {
            var accessorSymbol = semanticModel_.GetDeclaredSymbol(accessor);
            Fill(accessorSymbol, (function, name) => {
              bool isGet = accessor.IsKind(SyntaxKind.GetAccessorDeclaration);
              if (accessor.Body != null) {
                var block = accessor.Body.Accept<LuaBlockSyntax>(this);
                function.AddStatements(block.Statements);
              } else {
                var bodyExpression = accessor.ExpressionBody.AcceptExpression(this);
                if (isGet) {
                  function.AddStatement(new LuaReturnStatementSyntax(bodyExpression));
                } else {
                  function.AddStatement(bodyExpression);
                }
              }
              if (!isGet) {
                function.AddParameter(LuaIdentifierNameSyntax.Value);
                name.IsGetOrAdd = false;
              }
            });
          }
        } else {
          Fill(symbol.GetMethod, (function, name) => {
            var bodyExpression = node.ExpressionBody.AcceptExpression(this);
            function.AddStatement(new LuaReturnStatementSyntax(bodyExpression));
          });
        }
      }
      return base.VisitIndexerDeclaration(node);
    }

    public override LuaSyntaxNode VisitBracketedParameterList(BracketedParameterListSyntax node) {
      return BuildParameterList(node.Parameters);
    }

    public override LuaSyntaxNode VisitParameterList(ParameterListSyntax node) {
      return BuildParameterList(node.Parameters);
    }

    private LuaSyntaxNode BuildParameterList(SeparatedSyntaxList<ParameterSyntax> parameters) {
      var parameterList = new LuaParameterListSyntax();
      foreach (var parameter in parameters) {
        var newNode = parameter.Accept<LuaIdentifierNameSyntax>(this);
        parameterList.Parameters.Add(newNode);
      }
      return parameterList;
    }

    public override LuaSyntaxNode VisitParameter(ParameterSyntax node) {
      LuaIdentifierNameSyntax identifier = node.Identifier.ValueText;
      CheckLocalVariableName(ref identifier, node);
      return identifier;
    }

    private sealed class BlockCommonNode : IComparable<BlockCommonNode> {
      public SyntaxTrivia SyntaxTrivia { get; }
      public CSharpSyntaxNode SyntaxNode { get; }
      public FileLinePositionSpan LineSpan { get; }

      public BlockCommonNode(SyntaxTrivia syntaxTrivia) {
        SyntaxTrivia = syntaxTrivia;
        LineSpan = syntaxTrivia.SyntaxTree.GetLineSpan(syntaxTrivia.Span);
      }

      public BlockCommonNode(CSharpSyntaxNode statement) {
        SyntaxNode = statement;
        LineSpan = statement.SyntaxTree.GetLineSpan(statement.Span);
      }

      public int CompareTo(BlockCommonNode other) {
        return LineSpan.StartLinePosition.CompareTo(other.LineSpan.StartLinePosition);
      }

      public bool Contains(BlockCommonNode other) {
        var otherLineSpan = other.LineSpan;
        return otherLineSpan.StartLinePosition > LineSpan.StartLinePosition
            && otherLineSpan.EndLinePosition < LineSpan.EndLinePosition;
      }

      public LuaBlankLinesStatement CheckBlankLine(ref int lastLine) {
        LuaBlankLinesStatement statement = null;
        if (lastLine != -1) {
          if (SyntaxTrivia != default && SyntaxTrivia.IsKind(SyntaxKind.DisabledTextTrivia)) {
            ++lastLine;
          }
          int count = LineSpan.StartLinePosition.Line - lastLine - 1;
          if (count > 0) {
            statement = new LuaBlankLinesStatement(count);
          }
        }
        lastLine = LineSpan.EndLinePosition.Line;
        return statement;
      }

      public LuaSyntaxNode Visit(LuaSyntaxNodeTransform transform) {
        const int kCommentCharCount = 2;
        if (SyntaxNode != null) {
          try {
            var node = SyntaxNode.Accept(transform);
            return node ?? throw new InvalidOperationException();
          } catch (CompilationErrorException e) {
            throw e.With(SyntaxNode);
          } catch (BugErrorException) {
            throw;
          } catch (Exception e) {
            if (e.InnerException is CompilationErrorException ex) {
              throw ex.With(SyntaxNode);
            }
            throw new BugErrorException(SyntaxNode, e);
          }
        }

        string content = SyntaxTrivia.ToString();
        switch (SyntaxTrivia.Kind()) {
          case SyntaxKind.SingleLineCommentTrivia: {
            string commentContent = content[kCommentCharCount..];
            return new LuaShortCommentStatement(commentContent);
          }
          case SyntaxKind.MultiLineCommentTrivia: {
            string commentContent = content[kCommentCharCount..^kCommentCharCount];
            commentContent = commentContent.ReplaceNewline();
            if (CheckInsertLuaCodeTemplate(commentContent, out var codeStatement)) {
              return codeStatement;
            }
            return new LuaLongCommentStatement(commentContent);
          }
          case SyntaxKind.SingleLineDocumentationCommentTrivia:
          case SyntaxKind.DisabledTextTrivia: {
            return LuaStatementSyntax.Empty;
          }
          case SyntaxKind.RegionDirectiveTrivia:
          case SyntaxKind.EndRegionDirectiveTrivia: {
            return new LuaShortCommentStatement(content);
          }
          default:
            throw new InvalidOperationException();
        }
      }

      private bool CheckInsertLuaCodeTemplate(string commentContent, out LuaStatementSyntax statement) {
        statement = null;

        char openBracket = LuaSyntaxNode.Tokens.OpenBracket[0];
        int index = commentContent.IndexOf(openBracket);
        if (index != -1) {
          char equals = LuaSyntaxNode.Tokens.Equals[0];
          int count = 0;
          ++index;
          while (commentContent[index] == equals) {
            ++index;
            ++count;
          }
          if (commentContent[index] == openBracket) {
            string closeToken = LuaSyntaxNode.Tokens.CloseBracket + new string(equals, count) + LuaSyntaxNode.Tokens.CloseBracket;
            int begin = index + 1;
            int end = commentContent.IndexOf(closeToken, begin, StringComparison.Ordinal);
            if (end != -1) {
              string codeString = commentContent[begin..end];
              string[] lines = codeString.Split('\n');
              var codeLines = new LuaStatementListSyntax();
              int indent = -1;
              foreach (string line in lines) {
                if (!string.IsNullOrWhiteSpace(line)) {
                  if (indent == -1) {
                    indent = line.IndexOf(i => !char.IsWhiteSpace(i));
                  }
                  int space = line.IndexOf(i => !char.IsWhiteSpace(i));
                  string code = space >= indent && indent != -1 ? line[indent..] : line;
                  codeLines.Statements.Add((LuaIdentifierNameSyntax)code);
                }
              }
              statement = codeLines;
              return true;
            }
          }
        }

        return false;
      }
    }

    private IEnumerable<LuaStatementSyntax> VisitTriviaAndNode(SyntaxNode rootNode, IEnumerable<CSharpSyntaxNode> nodes, bool isCheckBlank = true, Dictionary<SyntaxNode, LuaStatementSyntax> before = null) {
      var syntaxTrivias = rootNode.DescendantTrivia().Where(i => i.IsExportSyntaxTrivia(rootNode));
      var syntaxTriviaNodes = syntaxTrivias.Select(i => new BlockCommonNode(i));

      List<BlockCommonNode> list = nodes.Select(i => new BlockCommonNode(i)).ToList();
      bool hasComments = false;
      foreach (var comment in syntaxTriviaNodes) {
        bool isContains = list.Any(i => i.Contains(comment));
        if (!isContains) {
          list.Add(comment);
          hasComments = true;
        }
      }
      if (hasComments) {
        list.Sort();
      }

      int lastLine = -1;
      HashSet<SyntaxNode> written = null;
      foreach (var common in list) {
        if (before != null) {
          // A local function defined above its declaration takes the comments above it along (a line mark among them),
          // and the definitions go above the comments of the statement they are written before.
          var owner = common.SyntaxNode ?? nodes.FirstOrDefault(i => i.FullSpan.Start <= common.SyntaxTrivia.SpanStart && common.SyntaxTrivia.Span.End <= i.SpanStart);
          if (common.SyntaxNode == null && owner is LocalFunctionStatementSyntax function
            && movedLocalFunctions_.TryGetValue(semanticModel_.GetDeclaredSymbol(function), out var definitions)) {
            definitions.Statements.Add((LuaStatementSyntax)common.Visit(this));
            continue;
          }
          if (owner != null && before.TryGetValue(owner, out var statement) && (written ??= new HashSet<SyntaxNode>()).Add(owner)) {
            yield return statement;
          }
        }
        if (isCheckBlank) {
          var black = common.CheckBlankLine(ref lastLine);
          if (black != null) {
            yield return black;
          }
        }
        yield return (LuaStatementSyntax)common.Visit(this);
      }
    }

    public override LuaSyntaxNode VisitBlock(BlockSyntax node) {
      LuaBlockStatementSyntax block = new LuaBlockStatementSyntax();
      PushBlock(block);

      var definitions = MoveLocalFunctionsAboveUse(node.Statements, block);
      var statements = VisitTriviaAndNode(node, node.Statements, true, definitions);
      block.Statements.AddRange(statements);

      var indexes = block.UsingDeclarations;
      if (indexes != null) {
        block.UsingDeclarations = null;
        ApplyUsingDeclarations(block, indexes, node);
      }

      PopBlock();
      return block;
    }

    private LuaReturnStatementSyntax BuildLoopControlReturnStatement(LuaExpressionSyntax expression) {
      var returnStatement = new LuaReturnStatementSyntax(LuaIdentifierLiteralExpressionSyntax.True);
      if (expression != null) {
        returnStatement.Expressions.Add(expression);
      }
      return returnStatement;
    }

    // The innermost block of the current function with a using declaration above the statement being visited: the rest of
    // that block becomes a function given to System.using, so a return there, at any depth, is one of that function's.
    private LuaBlockSyntax FindUsingDeclarationsBlock() {
      var body = CurFunction.Body;
      foreach (var block in blocks_) {
        if (block == body) {
          break;
        }
        if (block.HasUsingDeclarations) {
          return block;
        }
      }
      return null;
    }

    private LuaStatementSyntax InternalVisitReturnStatement(LuaExpressionSyntax expression, ReturnStatementSyntax node = null) {
      if (CurMethodInfoOrNull?.IsInlining != true) {
        var usingBlock = FindUsingDeclarationsBlock();
        if (usingBlock != null) {
          usingBlock.HasUsingReturn = true;
          return BuildLoopControlReturnStatement(expression);
        }
      }

      if (CurFunction is LuaCheckLoopControlExpressionSyntax check) {
        check.HasReturn = true;
        return BuildLoopControlReturnStatement(expression);
      }

      if (CurBlock.HasUsingDeclarations) {
        CurBlock.HasUsingReturn = true;
        return BuildLoopControlReturnStatement(expression);
      }

      LuaStatementSyntax result;
      var curMethodInfo = CurMethodInfoOrNull;
      if (curMethodInfo != null && curMethodInfo.RefOrOutParameters.Count > 0) {
        if (curMethodInfo.IsInlining) {
          var multipleAssignment = new LuaMultipleAssignmentExpressionSyntax();
          multipleAssignment.Lefts.AddRange(curMethodInfo.InliningReturnVars);
          if (expression != null) {
            multipleAssignment.Rights.Add(expression);
          }
          multipleAssignment.Rights.AddRange(curMethodInfo.RefOrOutParameters);
          result = multipleAssignment;
        } else {
          var returnStatement = new LuaReturnStatementSyntax();
          if (expression != null) {
            returnStatement.Expressions.Add(expression);
          }
          returnStatement.Expressions.AddRange(curMethodInfo.RefOrOutParameters);
          result = returnStatement;
        }
      } else {
        if (curMethodInfo?.IsInlining == true) {
          if (curMethodInfo.InliningReturnVars.Count == 1) {
            Contract.Assert(expression != null);
            var assignment = curMethodInfo.InliningReturnVars.First().Assignment(expression);
            if (node != null && !IsLastStatement(node)) {
              if (IsLuaClassic) {
                // Lua 5.1 / LuaJIT has no `goto`: use `break` to leave the inline
                // `repeat … until true` wrapper generated by InliningInvocationExpression.
                var statements = new LuaStatementListSyntax();
                statements.Statements.Add(assignment);
                statements.Statements.Add(LuaBreakStatementSyntax.Instance);
                result = statements;
              } else {
                var statements = new LuaStatementListSyntax();
                statements.Statements.Add(assignment);
                statements.Statements.Add(new LuaGotoStatement(LuaIdentifierNameSyntax.InlineReturnLabel));
                result = statements;
              }
              curMethodInfo.HasInlineGoto = true;
            } else {
              result = assignment;
            }
          } else {
            // Void method being inlined: there is no return variable, so a bare `return;`
            // must jump to the inline return label (or is a no-op when it is the last statement).
            Contract.Assert(curMethodInfo.InliningReturnVars.Count == 0);
            if (node != null && !IsLastStatement(node)) {
              if (IsLuaClassic) {
                result = LuaBreakStatementSyntax.Instance;
              } else {
                result = new LuaGotoStatement(LuaIdentifierNameSyntax.InlineReturnLabel);
              }
              curMethodInfo.HasInlineGoto = true;
            } else {
              result = LuaStatementSyntax.Empty;
            }
          }
        } else {
          result = new LuaReturnStatementSyntax(expression);
        }
      }
      return result;
    }

    public override LuaSyntaxNode VisitReturnStatement(ReturnStatementSyntax node) {
      var expression = node.Expression != null ? VisitExpression(node.Expression) : null;
      var result = DisposeForeachEnumerators(InternalVisitReturnStatement(expression, node));
      if (node.Parent.IsKind(SyntaxKind.Block) && node.Parent.Parent is MemberDeclarationSyntax) {
        var block = (BlockSyntax)node.Parent;
        if (block.Statements.Last() != node) {
          var blockStatement = new LuaBlockStatementSyntax();
          blockStatement.Statements.Add(result);
          result = blockStatement;
        } else if (expression == null) {
          result = LuaStatementSyntax.Empty;
        }
      }
      return result;
    }

    public override LuaSyntaxNode VisitExpressionStatement(ExpressionStatementSyntax node) {
      var expression = node.Expression.AcceptExpression(this);
      ReleaseTempIdentifiers();
      if (expression != LuaExpressionSyntax.EmptyExpression) {
        if (expression is LuaLiteralExpressionSyntax) {
          return new LuaShortCommentExpressionStatement(expression);
        }
        return new LuaExpressionStatementSyntax(expression);
      }

      return LuaStatementSyntax.Empty;
    }

    /// <param name="read">The value of the target where it was read before the right side ran, or null to read it in the expression.</param>
    private LuaExpressionSyntax BuildCommonAssignmentExpression(LuaExpressionSyntax left, LuaExpressionSyntax right, string operatorToken, ExpressionSyntax rightNode, ExpressionSyntax parent, LuaExpressionSyntax read = null) {
      bool isPreventDebugConcatenation = IsPreventDebug && operatorToken == LuaSyntaxNode.Tokens.Concatenation;
      bool isRightParenthesized = rightNode is BinaryExpressionSyntax || rightNode.IsKind(SyntaxKind.ConditionalExpression);
      if (isRightParenthesized && right is not LuaParenthesizedExpressionSyntax) {
        right = right.Parenthesized();
      }
      if (left is LuaPropertyTemplateExpressionSyntax propertyTemplate) {
        var arguments = propertyTemplate.GetArguments(propertyTemplate.GetExpression.Binary(operatorToken, right));
        return BuildCodeTemplateExpression(propertyTemplate.SetTemplate, arguments, propertyTemplate.Name);
      } else if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        LuaExpressionSyntax expression = null;
        var getter = propertyAdapter.GetCloneOfGet();
        LuaExpressionSyntax leftExpression = read ?? getter;
        if (isPreventDebugConcatenation) {
          leftExpression = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.SystemToString, leftExpression);
        }
        if (parent != null) {
          expression = GetUserDefinedOperatorExpression(parent, leftExpression, right);
        }
        expression ??= leftExpression.Binary(operatorToken, right);
        propertyAdapter.ArgumentList.AddArgument(expression);
        return propertyAdapter;
      } else {
        LuaExpressionSyntax expression = null;
        LuaExpressionSyntax leftExpression = read ?? left;
        if (isPreventDebugConcatenation) {
          leftExpression = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.SystemToString, leftExpression);
        }
        if (parent != null) {
          expression = GetUserDefinedOperatorExpression(parent, leftExpression, right);
        }
        expression ??= leftExpression.Binary(operatorToken, right);
        return left.Assignment(expression);
      }
    }

    private LuaExpressionSyntax BuildCommonAssignmentExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode, string operatorToken, ExpressionSyntax parent) {
      var left = VisitTarget(leftNode, rightNode);
      var pending = BeginReadBeforeRight(left, rightNode);
      int count = CurBlock.Statements.Count;
      var right = VisitExpression(rightNode);
      return BuildCommonAssignmentExpression(left, right, operatorToken, rightNode, parent, EndReadBeforeRight(pending, left, count));
    }

    private LuaExpressionSyntax BuildDelegateBinaryExpression(LuaExpressionSyntax left, LuaExpressionSyntax right, bool isPlus) {
      if (IsPreventDebug) {
        var methodName = isPlus ? LuaIdentifierNameSyntax.DelegateCombine : LuaIdentifierNameSyntax.DelegateRemove;
        return new LuaInvocationExpressionSyntax(methodName, left, right);
      }

      var operatorToken = isPlus ? LuaSyntaxNode.Tokens.Plus : LuaSyntaxNode.Tokens.Sub;
      return left.Binary(operatorToken, right);
    }

    private LuaExpressionSyntax BuildDelegateAssignmentExpression(LuaExpressionSyntax left, LuaExpressionSyntax right, bool isPlus) {
      if (left is LuaPropertyTemplateExpressionSyntax propertyTemplate) {
        var expr = isPlus
          ? propertyTemplate.GetExpression.Plus(right)
          : propertyTemplate.GetExpression.Sub(right);
        return BuildCodeTemplateExpression(propertyTemplate.SetTemplate, propertyTemplate.GetArguments(expr), propertyTemplate.Name);
      }

      if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        if (propertyAdapter.IsProperty) {
          propertyAdapter.ArgumentList.AddArgument(BuildDelegateBinaryExpression(propertyAdapter.GetCloneOfGet(), right, isPlus));
          return propertyAdapter;
        }

        propertyAdapter.IsGetOrAdd = isPlus;
        propertyAdapter.ArgumentList.AddArgument(right);
        return propertyAdapter;
      }

      return left.Assignment(BuildDelegateBinaryExpression(left, right, isPlus));
    }

    private LuaExpressionSyntax BuildBinaryInvokeAssignmentExpression(LuaExpressionSyntax left, LuaExpressionSyntax right, LuaExpressionSyntax methodName) {
      if (left is LuaPropertyTemplateExpressionSyntax propertyTemplate) {
        var invocation = new LuaInvocationExpressionSyntax(methodName, propertyTemplate.GetExpression, right);
        var arguments = propertyTemplate.GetArguments(invocation);
        return BuildCodeTemplateExpression(propertyTemplate.SetTemplate, arguments, propertyTemplate.Name);
      } else if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        var invocation = new LuaInvocationExpressionSyntax(methodName, propertyAdapter.GetCloneOfGet(), right);
        propertyAdapter.ArgumentList.AddArgument(invocation);
        return propertyAdapter;
      } else {
        var invocation = new LuaInvocationExpressionSyntax(methodName, left, right);
        return left.Assignment(invocation);
      }
    }

    private LuaExpressionSyntax BuildBinaryInvokeAssignmentExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode, LuaExpressionSyntax methodName) {
      var left = VisitTarget(leftNode, rightNode, false);
      var right = rightNode.AcceptExpression(this);
      return BuildBinaryInvokeAssignmentExpression(left, right, methodName);
    }

    private LuaExpressionSyntax BuildLuaSimpleAssignmentExpression(LuaExpressionSyntax left, LuaExpressionSyntax right) {
      if (left is LuaPropertyTemplateExpressionSyntax propertyTemplate) {
        return BuildCodeTemplateExpression(propertyTemplate.SetTemplate, propertyTemplate.GetArguments(right), propertyTemplate.Name);
      }

      if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        propertyAdapter.IsGetOrAdd = false;
        propertyAdapter.ArgumentList.AddArgument(right);
        return propertyAdapter;
      }

      // Lua assigns several values at once only to names and fields: with an element, a property or a template among the
      // targets of a tuple, the values are kept in locals first, then each target is set.
      if (left is LuaSequenceListExpressionSyntax targets && targets.Expressions.Any(i => i is LuaPropertyAdapterExpressionSyntax or LuaPropertyTemplateExpressionSyntax)) {
        var values = targets.Expressions.Select(_ => GetTempIdentifier()).ToList();
        CurBlock.AddStatement(new LuaLocalVariablesSyntax(values, new[] { right }));
        var assignments = new LuaLineMultipleExpressionSyntax();
        assignments.Assignments.AddRange(targets.Expressions.Select((target, i) => BuildLuaSimpleAssignmentExpression(target, values[i])));
        return assignments;
      }

      return left.Assignment(right);
    }

    private List<LuaExpressionSyntax> BuildNumberNullableIdentifiers(ref LuaExpressionSyntax left, ref LuaExpressionSyntax right, bool isLeftNullable, bool isRightNullable) {
      var identifiers = new List<LuaExpressionSyntax>();
      if (isLeftNullable) {
        if (isRightNullable) {
          left = BuildNullableExpressionIdentifier(left, identifiers);
          right = BuildNullableExpressionIdentifier(right, identifiers);
        } else {
          left = BuildNullableExpressionIdentifier(left, identifiers);
        }
      } else {
        right = BuildNullableExpressionIdentifier(right, identifiers);
      }
      return identifiers;
    }

    private static void TransformIdentifiersForCompareExpression(List<LuaExpressionSyntax> identifiers) {
      for (int i = 0; i < identifiers.Count; ++i) {
        var identifier = identifiers[i];
        identifiers[i] = identifier.NotEquals(LuaIdentifierNameSyntax.Nil);
      }
    }

    private static void CheckNumberNullableCompareExpression(string operatorToken, List<LuaExpressionSyntax> identifiers) {
      switch (operatorToken) {
        case ">":
        case ">=":
        case "<":
        case "<=": {
          TransformIdentifiersForCompareExpression(identifiers);
          break;
        }
      }
    }

    /// <param name="rightOf">What the right side is turned into once it is known not to be nil.</param>
    private LuaExpressionSyntax BuildNumberNullableExpression(LuaExpressionSyntax left, LuaExpressionSyntax right, string operatorToken, bool isLeftNullable, bool isRightNullable, LuaIdentifierNameSyntax method, Func<LuaExpressionSyntax, LuaExpressionSyntax> rightOf = null) {
      if (left.IsNil() || right.IsNil()) {
        return LuaIdentifierLiteralExpressionSyntax.Nil;
      }

      var identifiers = BuildNumberNullableIdentifiers(ref left, ref right, isLeftNullable, isRightNullable);
      if (rightOf != null) {
        right = rightOf(right);
      }
      LuaExpressionSyntax expression;
      if (method != null) {
        expression = new LuaInvocationExpressionSyntax(method, left, right);
      } else {
        expression = left.Binary(operatorToken, right);
        CheckNumberNullableCompareExpression(operatorToken, identifiers);
      }
      return identifiers.Aggregate((x, y) => x.And(y)).And(expression);
    }

    private LuaExpressionSyntax BuildNumberNullableAssignment(LuaExpressionSyntax left, LuaExpressionSyntax right, string operatorToken, bool isLeftNullable, bool isRightNullable, LuaIdentifierNameSyntax method, Func<LuaExpressionSyntax, LuaExpressionSyntax> rightOf = null) {
      if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        Contract.Assert(propertyAdapter.IsProperty);
        propertyAdapter.ArgumentList.AddArgument(BuildNumberNullableExpression(propertyAdapter.GetCloneOfGet(), right, operatorToken, isLeftNullable, isRightNullable, method, rightOf));
        return propertyAdapter;
      }

      return left.Assignment(BuildNumberNullableExpression(left, right, operatorToken, isLeftNullable, isRightNullable, method, rightOf));
    }

    // Whether the count of a shift is a constant from 0 to 31, which C# and Lua shift alike by.
    private bool IsShiftCountBelow32(ExpressionSyntax countNode) {
      return semanticModel_.GetConstantValue(countNode) is { HasValue: true, Value: int count } && count is >= 0 and < 32;
    }

    // C# takes the count of an int's shift mod 32, Lua does not (a count of its integer's width or more gives 0): a
    // constant count is folded, another is written count & 31.
    private LuaExpressionSyntax BuildShiftCount(ExpressionSyntax countNode, LuaExpressionSyntax count) {
      if (semanticModel_.GetConstantValue(countNode) is { HasValue: true, Value: int value }) {
        return (LuaNumberLiteralExpressionSyntax)(value & 31);
      }
      return count.Binary(LuaSyntaxNode.Tokens.BitAnd, (LuaNumberLiteralExpressionSyntax)31).Parenthesized();
    }

    // An int's << whose count is not a constant from 0 to 31.
    private LuaExpressionSyntax BuildIntLeftShiftExpression(BinaryExpressionSyntax node) {
      if (IsNullableType(node, out bool isLeftNullable, out bool isRightNullable)) {
        var left = node.Left.AcceptExpression(this);
        var right = node.Right.AcceptExpression(this);
        return BuildNumberNullableExpression(left, right, LuaSyntaxNode.Tokens.ShiftLeft, isLeftNullable, isRightNullable, null, count => BuildShiftCount(node.Right, count));
      }
      return VisitExpression(node.Left).Binary(LuaSyntaxNode.Tokens.ShiftLeft, BuildShiftCount(node.Right, VisitExpression(node.Right)));
    }

    // The same for <<=.
    private LuaExpressionSyntax BuildIntLeftShiftAssignmentExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode) {
      var left = VisitTarget(leftNode, rightNode, false);
      var right = rightNode.AcceptExpression(this);
      if (IsNullableType(leftNode, rightNode, out bool isLeftNullable, out bool isRightNullable)) {
        return BuildNumberNullableAssignment(left, right, LuaSyntaxNode.Tokens.ShiftLeft, isLeftNullable, isRightNullable, null, count => BuildShiftCount(rightNode, count));
      }
      return BuildCommonAssignmentExpression(left, BuildShiftCount(rightNode, right), LuaSyntaxNode.Tokens.ShiftLeft, rightNode, null);
    }

    private bool IsNullableType(ExpressionSyntax leftNode, ExpressionSyntax rightNode, out bool isLeftNullable, out bool isRightNullable) {
      var leftType = semanticModel_.GetTypeInfo(leftNode).Type;
      var rightType = semanticModel_.GetTypeInfo(rightNode).Type;
      isLeftNullable = leftType != null && leftType.IsNullableType();
      isRightNullable = rightType != null && rightType.IsNullableType();
      return isLeftNullable || isRightNullable;
    }

    private bool IsNullableType(ExpressionSyntax leftNode, ExpressionSyntax rightNode) => IsNullableType(leftNode, rightNode, out _, out _);

    private bool IsNullableAssignmentExpression(ExpressionSyntax left, ExpressionSyntax right, string operatorToken, out LuaExpressionSyntax result, LuaIdentifierNameSyntax method = null) {
      if (IsNullableType(left, right, out bool isLeftNullable, out bool isRightNullable)) {
        var leftExpression = VisitTarget(left, right, false);
        var rightExpression = right.AcceptExpression(this);
        result = BuildNumberNullableAssignment(leftExpression, rightExpression, operatorToken, isLeftNullable, isRightNullable, method);
        return true;
      }
      result = null;
      return false;
    }

    private bool IsNumberNullableAssignmentExpression(INamedTypeSymbol containingType, ExpressionSyntax left, ExpressionSyntax right, string operatorToken, out LuaExpressionSyntax result, LuaIdentifierNameSyntax method = null) {
      if (containingType.IsNumberType(false)) {
        if (IsNullableAssignmentExpression(left, right, operatorToken, out result, method)) {
          return true;
        }
      }
      result = null;
      return false;
    }

    private LuaExpressionSyntax BuildNumberAssignmentExpression(ExpressionSyntax node, ExpressionSyntax leftNode, ExpressionSyntax rightNode, SyntaxKind kind) {
      if (semanticModel_.GetSymbolInfo(node).Symbol is IMethodSymbol symbol) {
        var containingType = symbol.ContainingType;
        if (containingType != null) {
          switch (kind) {
            case SyntaxKind.AddAssignmentExpression:
            case SyntaxKind.SubtractAssignmentExpression: {
              if (containingType.IsStringType()) {
                var left = VisitTarget(leftNode, rightNode, false);
                var right = WrapStringConcatExpression(rightNode);
                return BuildCommonAssignmentExpression(left, right, LuaSyntaxNode.Tokens.Concatenation, rightNode, null);
              }

              bool isPlus = kind == SyntaxKind.AddAssignmentExpression;
              if (containingType.IsDelegateType() || symbol.MethodKind is MethodKind.EventAdd or MethodKind.EventRemove) {
                var left = VisitTarget(leftNode, rightNode, false);
                var right = rightNode.AcceptExpression(this);
                return BuildDelegateAssignmentExpression(left, right, isPlus);
              }

              if (IsPreventDebug) {
                if (IsNumberNullableAssignmentExpression(containingType, leftNode, rightNode, isPlus ? LuaSyntaxNode.Tokens.Plus : LuaSyntaxNode.Tokens.Sub, out var result)) {
                  return result;
                }
              }
              break;
            }
            case SyntaxKind.MultiplyAssignmentExpression: {
              if (IsNumberNullableAssignmentExpression(containingType, leftNode, rightNode, LuaSyntaxNode.Tokens.Multiply, out var result)) {
                return result;
              }
              break;
            }
            case SyntaxKind.DivideAssignmentExpression: {
              if (IsPreventDebug && containingType.IsDoubleOrFloatType(false)) {
                if (IsNullableAssignmentExpression(leftNode, rightNode, LuaSyntaxNode.Tokens.Div, out var result)) {
                  return result;
                }
              }

              if (containingType.IsIntegerType(false)) {
                if (IsNullableType(leftNode, rightNode)) {
                  if (IsLuaClassic || IsPreventDebug) {
                    bool success = IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, LuaIdentifierNameSyntax.IntegerDiv);
                    Contract.Assert(success);
                    return result;
                  }
                }
                return BuildBinaryInvokeAssignmentExpression(leftNode, rightNode, GetByMinusOneFunction(containingType, leftNode, rightNode, false) ?? LuaIdentifierNameSyntax.IntegerDiv);
              }
              break;
            }
            case SyntaxKind.ModuloAssignmentExpression: {
              if (containingType.IsNumberType(false)) {
                if (IsLuaClassic) {
                  var method = containingType.IsIntegerType(false) ? LuaIdentifierNameSyntax.Mod : LuaIdentifierNameSyntax.ModFloat;
                  if (IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, method)) {
                    return result;
                  }

                  return BuildBinaryInvokeAssignmentExpression(leftNode, rightNode, GetByMinusOneFunction(containingType, leftNode, rightNode, true) ?? method);
                } else {
                  if (IsPreventDebug && IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, LuaIdentifierNameSyntax.Mod)) {
                    return result;
                  }

                  return BuildBinaryInvokeAssignmentExpression(leftNode, rightNode, GetByMinusOneFunction(containingType, leftNode, rightNode, true) ?? LuaIdentifierNameSyntax.Mod);
                }
              }
              break;
            }
            case SyntaxKind.LeftShiftAssignmentExpression:
            case SyntaxKind.RightShiftAssignmentExpression: {
              if (containingType.IsIntegerType(false)) {
                bool isLeftShift = kind == SyntaxKind.LeftShiftAssignmentExpression;
                bool isArithmetic = !isLeftShift && containingType.SpecialType == SpecialType.System_Int32;
                if (IsLuaClassic || isArithmetic) {
                  var method = isLeftShift ? LuaIdentifierNameSyntax.ShiftLeft : isArithmetic ? LuaIdentifierNameSyntax.ShiftRightArithmetic : LuaIdentifierNameSyntax.ShiftRight;
                  if (IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, method)) {
                    return result;
                  }

                  return BuildBinaryInvokeAssignmentExpression(leftNode, rightNode, method);
                } else if (isLeftShift && containingType.SpecialType == SpecialType.System_Int32 && !IsShiftCountBelow32(rightNode)) {
                  return BuildIntLeftShiftAssignmentExpression(leftNode, rightNode);
                } else if (IsPreventDebug && IsNullableAssignmentExpression(leftNode, rightNode, isLeftShift ? LuaSyntaxNode.Tokens.ShiftLeft : LuaSyntaxNode.Tokens.ShiftRight, out var result)) {
                  return result;
                }
              }
              break;
            }
            case SyntaxKind.UnsignedRightShiftAssignmentExpression: {
              if (containingType.IsIntegerType(false)) {
                // As >>> (see BuildNumberBinaryExpression).
                if (IsLuaClassic || containingType.SpecialType == SpecialType.System_Int32) {
                  var method = containingType.SpecialType == SpecialType.System_Int32 ? LuaIdentifierNameSyntax.ShiftRightLogical : LuaIdentifierNameSyntax.ShiftRight;
                  if (IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, method)) {
                    return result;
                  }
                  return BuildBinaryInvokeAssignmentExpression(leftNode, rightNode, method);
                }
                if (IsPreventDebug && IsNullableAssignmentExpression(leftNode, rightNode, LuaSyntaxNode.Tokens.ShiftRight, out var nullableResult)) {
                  return nullableResult;
                }
                return BuildCommonAssignmentExpression(leftNode, rightNode, LuaSyntaxNode.Tokens.ShiftRight, null);
              }
              break;
            }
          }
        }
      }
      return null;
    }

    private LuaExpressionSyntax BuildLuaAssignmentExpression(AssignmentExpressionSyntax node, ExpressionSyntax leftNode, ExpressionSyntax rightNode, SyntaxKind kind) {
      LuaExpressionSyntax resultExpression = null;
      switch (kind) {
        case SyntaxKind.SimpleAssignmentExpression: {
          // A target read again as the value, or one the right side changes a variable of, is taken once, before the right side.
          var left = IsInlineAssignment(node) || stableTargets_.ContainsKey(leftNode) || IsTargetWrittenByRight(leftNode, rightNode)
            ? VisitTarget(leftNode, rightNode, false)
            : leftNode.AcceptExpression(this);
          var right = VisitExpression(rightNode);
          if (left is LuaPropertyTemplateExpressionSyntax propertyTemplate) {
              var arguments = propertyTemplate.GetArguments(right);
              return BuildCodeTemplateExpression(propertyTemplate.SetTemplate, arguments, propertyTemplate.Name);
          } else if (leftNode.Kind().IsTupleDeclaration()) {
            if (!rightNode.IsKind(SyntaxKind.TupleExpression)) {
              right = BuildDeconstructExpression(rightNode, right);
            }
          } else if (leftNode.IsKind(SyntaxKind.IdentifierName) && left == LuaIdentifierNameSyntax.Placeholder) {
            var local = new LuaLocalVariableDeclaratorSyntax(LuaIdentifierNameSyntax.Placeholder, right);
            CurBlock.AddStatement(local);
            return LuaExpressionSyntax.EmptyExpression;
          } else if (leftNode.IsKind(SyntaxKind.ThisExpression)) {
            return left.MemberAccess(LuaIdentifierNameSyntax.CopyThis, true).Invocation(right);
          }
          return BuildLuaSimpleAssignmentExpression(left, right);
        }
        case SyntaxKind.AddAssignmentExpression:
        case SyntaxKind.SubtractAssignmentExpression:
        case SyntaxKind.MultiplyAssignmentExpression:
        case SyntaxKind.DivideAssignmentExpression:
        case SyntaxKind.ModuloAssignmentExpression:
        case SyntaxKind.LeftShiftAssignmentExpression:
        case SyntaxKind.RightShiftAssignmentExpression:
        case SyntaxKind.UnsignedRightShiftAssignmentExpression:
          resultExpression = BuildNumberAssignmentExpression(node, leftNode, rightNode, kind);
          break;

        case SyntaxKind.AndAssignmentExpression: {
          resultExpression = BuildBitAssignmentExpression(leftNode, rightNode, LuaSyntaxNode.Tokens.And, LuaIdentifierNameSyntax.BitAnd, node);
          break;
        }
        case SyntaxKind.ExclusiveOrAssignmentExpression: {
          resultExpression = BuildBitAssignmentExpression(leftNode, rightNode, LuaSyntaxNode.Tokens.NotEquals, LuaIdentifierNameSyntax.BitXor, node);
          break;
        }
        case SyntaxKind.OrAssignmentExpression: {
          resultExpression = BuildBitAssignmentExpression(leftNode, rightNode, LuaSyntaxNode.Tokens.Or, LuaIdentifierNameSyntax.BitOr, node);
          break;
        }
        case SyntaxKind.CoalesceAssignmentExpression: {
            var left = VisitTarget(leftNode, rightNode, false);
            var right = VisitExpression(rightNode);

            LuaExpressionSyntax checkNilExpression;
            LuaStatementSyntax statement;
            if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
              var getter = propertyAdapter.GetCloneOfGet();
              propertyAdapter.ArgumentList.AddArgument(right);
              checkNilExpression = getter;
              statement = propertyAdapter;
            } else {
              checkNilExpression = left;
              statement = left.Assignment(right);
            }

            LuaIfStatementSyntax ifStatement = new LuaIfStatementSyntax(checkNilExpression.EqualsEquals(LuaIdentifierNameSyntax.Nil));
            ifStatement.Body.AddStatement(statement);
            CurBlock.AddStatement(ifStatement);
            return LuaExpressionSyntax.EmptyExpression;
        }
      }

      if (resultExpression != null) {
        return resultExpression;
      }

      string operatorToken = GetOperatorToken(node.OperatorToken.ValueText[..^1]);
      return BuildCommonAssignmentExpression(leftNode, rightNode, operatorToken, node);
    }

    private LuaIdentifierNameSyntax BuildBoolXorOfNullAssignmentExpression(LuaExpressionSyntax left, LuaExpressionSyntax right, bool isLeftNullable, bool isRightNullable) {
      var temp = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
      var identifiers = BuildNumberNullableIdentifiers(ref left, ref right, isLeftNullable, isRightNullable);
      LuaExpressionSyntax condition = identifiers.Count == 1
        ? identifiers.First().NotEquals(LuaIdentifierNameSyntax.Nil)
        : left.NotEquals(LuaIdentifierNameSyntax.Nil).And(right.NotEquals(LuaIdentifierNameSyntax.Nil));
      var ifStatement = new LuaIfStatementSyntax(condition);
      ifStatement.Body.AddStatement(temp.Assignment(left.NotEquals(right)));
      CurBlock.AddStatement(ifStatement);
      return temp;
    }

    private LuaExpressionSyntax BuildBoolXorOfNullAssignmentExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode, bool isLeftNullable, bool isRightNullable) {
      var left = VisitTarget(leftNode, rightNode);
      var right = VisitExpression(rightNode);
      LuaExpressionSyntax result;
      if (right.IsNil()) {
        result = new LuaConstLiteralExpression(LuaIdentifierLiteralExpressionSyntax.Nil, rightNode.ToString());
      } else if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        result = BuildBoolXorOfNullAssignmentExpression(propertyAdapter.GetCloneOfGet(), right, isLeftNullable, isRightNullable);
      } else {
        result = BuildBoolXorOfNullAssignmentExpression(left, right, isLeftNullable, isRightNullable);
      }
      return BuildLuaSimpleAssignmentExpression(left, result);
    }

    private LuaExpressionSyntax BuildLeftNullableBoolLogicAssignmentExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode, string boolOperatorToken) {
      var left = VisitTarget(leftNode, rightNode);
      var right = VisitExpression(rightNode);
      var temp = GetTempIdentifier();
      LuaExpressionSyntax identifier;
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
      if (left is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
        var getter = propertyAdapter.GetCloneOfGet();
        identifier = BuildNullableExpressionIdentifier(getter, new List<LuaExpressionSyntax>());
      } else {
        identifier = BuildNullableExpressionIdentifier(left, new List<LuaExpressionSyntax>());
      }
      var ifStatement = new LuaIfStatementSyntax(identifier.EqualsEquals(LuaIdentifierNameSyntax.Nil));
      ifStatement.Body.AddStatement(temp.Assignment(right.Binary(boolOperatorToken, identifier)));
      ifStatement.Else = new LuaElseClauseSyntax();
      ifStatement.Else.Body.AddStatement(temp.Assignment(identifier.Binary(boolOperatorToken, right)));
      CurBlock.AddStatement(ifStatement);
      return BuildLuaSimpleAssignmentExpression(left, temp);
    }

    private LuaExpressionSyntax BuildBitAssignmentExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode, string boolOperatorToken, LuaIdentifierNameSyntax methodName, ExpressionSyntax parent) {
      if (semanticModel_.GetSymbolInfo(parent).Symbol is IMethodSymbol symbol) {
        var containingType = symbol.ContainingType;
        if (containingType != null) {
          if (containingType.IsBoolType(false)) {
            switch (parent.Kind()) {
              case SyntaxKind.ExclusiveOrAssignmentExpression: {
                if (IsNullableType(leftNode, rightNode, out bool isLeftNullable, out bool isRightNullable)) {
                  return BuildBoolXorOfNullAssignmentExpression(leftNode, rightNode, isLeftNullable, isRightNullable);
                }
                break;
              }
              case SyntaxKind.AndAssignmentExpression:
              case SyntaxKind.OrAssignmentExpression: {
                if (IsNullableType(leftNode, rightNode, out bool isLeftNullable, out _) && isLeftNullable) {
                  return BuildLeftNullableBoolLogicAssignmentExpression(leftNode, rightNode, boolOperatorToken);
                }
                break;
              }
            }
            return BuildCommonAssignmentExpression(leftNode, rightNode, boolOperatorToken, null);
          }

          if (containingType.IsIntegerType(false) || containingType.TypeKind == TypeKind.Enum) {
            if (IsLuaClassic) {
              if (IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, methodName)) {
                return result;
              }

              return BuildBinaryInvokeAssignmentExpression(leftNode, rightNode, methodName);
            } else if (IsPreventDebug && IsNullableAssignmentExpression(leftNode, rightNode, null, out var result, methodName)) {
              return result;
            }
          }
        }
      }
      return null;
    }

    private LuaExpressionSyntax InternalVisitAssignmentExpression(AssignmentExpressionSyntax node) {
      List<LuaExpressionSyntax> assignments = new List<LuaExpressionSyntax>();

      // In a = b = c the value of b is read again, as the value of the assignment to it: each target is taken once, left to
      // right, before the values.
      if (node.Right is AssignmentExpressionSyntax) {
        for (ExpressionSyntax chained = node; chained is AssignmentExpressionSyntax link; chained = link.Right) {
          VisitTarget(link.Left, link.Right, !link.IsKind(SyntaxKind.SimpleAssignmentExpression), true);
        }
      }

      while (true) {
        var leftExpression = node.Left;
        var rightExpression = node.Right;
        var kind = node.Kind();

        if (rightExpression is AssignmentExpressionSyntax assignmentRight) {
          assignments.Add(CheckNarrowedAssignment(kind, leftExpression, BuildLuaAssignmentExpression(node, leftExpression, assignmentRight.Left, kind)));
          node = assignmentRight;
        } else {
          assignments.Add(CheckNarrowedAssignment(kind, leftExpression, BuildLuaAssignmentExpression(node, leftExpression, rightExpression, kind)));
          break;
        }
      }

      if (assignments.Count == 1) {
        return assignments.First();
      }

      assignments.Reverse();
      LuaLineMultipleExpressionSyntax multipleAssignment = new LuaLineMultipleExpressionSyntax();
      multipleAssignment.Assignments.AddRange(assignments);
      return multipleAssignment;
    }

    private bool IsInlineAssignment(AssignmentExpressionSyntax node) {
      bool isInlineAssignment = false;
      SyntaxKind kind = node.Parent.Kind();
      switch (kind) {
        case SyntaxKind.ExpressionStatement:
        case SyntaxKind.ForStatement:
          break;
        case SyntaxKind.ArrowExpressionClause: {
          var symbol = semanticModel_.GetDeclaredSymbol(node.Parent.Parent);
          switch (symbol.Kind) {
            case SymbolKind.Method:
              var method = (IMethodSymbol)symbol;
              if (!method.ReturnsVoid) {
                isInlineAssignment = true;
              }
              break;
            case SymbolKind.Property: {
              var property = (IPropertySymbol)symbol;
              if (!property.GetMethod.ReturnsVoid) {
                isInlineAssignment = true;
              }
              break;
            }
          }
          break;
        }
        case SyntaxKind.SimpleLambdaExpression:
        case SyntaxKind.ParenthesizedLambdaExpression: {
          var method = CurMethodInfoOrNull.Symbol;
          if (!method.ReturnsVoid) {
            isInlineAssignment = true;
          }
          break;
        }
        default:
          isInlineAssignment = true;
          break;
      }
      return isInlineAssignment;
    }

    public override LuaSyntaxNode VisitAssignmentExpression(AssignmentExpressionSyntax node) {
      try {
        return VisitAssignmentExpressionOnce(node);
      } finally {
        if (stableTargets_.Count > 0) {
          for (ExpressionSyntax chained = node; chained is AssignmentExpressionSyntax link; chained = link.Right) {
            stableTargets_.Remove(link.Left);
          }
        }
      }
    }

    private LuaSyntaxNode VisitAssignmentExpressionOnce(AssignmentExpressionSyntax node) {
      var assignment = InternalVisitAssignmentExpression(node);
      if (IsInlineAssignment(node)) {
        CurBlock.Statements.Add(assignment);
        if (assignment is LuaLineMultipleExpressionSyntax lineMultipleExpression) {
          assignment = lineMultipleExpression.Assignments.Last();
        }
        if (assignment is LuaAssignmentExpressionSyntax assignmentExpression) {
          assignment = assignmentExpression.Left;
        } else if (assignment is LuaPropertyAdapterExpressionSyntax propertyAdapterExpression) {
          var getter = propertyAdapterExpression.GetCloneOfGet();
          getter.ArgumentList.Arguments.RemoveAtLast();
          assignment = getter;
        } else {
          assignment = VisitTarget(node.Left, null, false);
        }
      }
      return assignment;
    }

    private sealed class RefOrOutArgument {
      public LuaExpressionSyntax Expression { get; }
      public ArgumentSyntax Argument { get; }
      public bool IsDeclaration { get; }
      public bool IsSpecial { get; }

      public RefOrOutArgument(LuaExpressionSyntax expression) {
        Expression = expression;
      }

      public RefOrOutArgument(LuaExpressionSyntax expression, ArgumentSyntax argument) {
        Expression = expression;
        Argument = argument;
        IsSpecial = IsInSpecialBinaryExpression(argument);
        IsDeclaration = (argument.Expression.IsKind(SyntaxKind.DeclarationExpression) && !IsSpecial) || expression == LuaIdentifierNameSyntax.Placeholder;
      }

      // An out variable declared in a part of an expression that runs only sometimes (the right of &&, || or ??, a
      // branch of a conditional) is written in an if, so it is declared at the function's head to be seen after it.
      private static bool IsInSpecialBinaryExpression(ArgumentSyntax argument) {
        if (argument.Expression.IsKind(SyntaxKind.DeclarationExpression)) {
          SyntaxNode current = argument.Parent.Parent;
          while (current.Parent is ExpressionSyntax parent and not AnonymousFunctionExpressionSyntax) {
            switch (parent) {
              case BinaryExpressionSyntax binary when binary.Right == current && binary.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression:
              case ConditionalExpressionSyntax conditional when conditional.Condition != current:
                return true;
            }
            current = parent;
          }
        }
        return false;
      }
    }

    // A struct that can change, given back through an out argument by a method of the core, is the core's own value.
    private bool IsOutOfCoreStruct(IMethodSymbol symbol, RefOrOutArgument argument) {
      return symbol != null && generator_.IsFromAssembly(symbol) && argument.Argument is { } syntax
        && syntax.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && argument.Expression != LuaIdentifierNameSyntax.Placeholder
        && semanticModel_.GetTypeInfo(syntax.Expression).Type is { } type
        && type.IsCustomValueType() && !generator_.IsReadOnlyStruct(type) && !type.IsNullableWithBasicElementType();
    }

    private LuaExpressionSyntax BuildInvokeRefOrOut(CSharpSyntaxNode node, LuaExpressionSyntax invocation, IEnumerable<RefOrOutArgument> refOrOutArguments) {
      var locals = new LuaLocalVariablesSyntax();
      var multipleAssignment = new LuaMultipleAssignmentExpressionSyntax();
      var propertyStatements = new LuaStatementListSyntax();
      var method = semanticModel_.GetSymbolInfo(node).Symbol as IMethodSymbol;

      void FillRefOrOutArguments() {
        foreach (var refOrOutArgument in refOrOutArguments) {
          bool isCopied = IsOutOfCoreStruct(method, refOrOutArgument);
          // fn(out arr[0])
          if (refOrOutArgument.Expression is LuaPropertyAdapterExpressionSyntax propertyAdapter) {
            var propertyTemp = GetTempIdentifier();
            locals.Variables.Add(propertyTemp);
            multipleAssignment.Lefts.Add(propertyTemp);

            var setPropertyAdapter = propertyAdapter.GetClone();
            setPropertyAdapter.IsGetOrAdd = false;
            setPropertyAdapter.ArgumentList.AddArgument(isCopied ? LuaIdentifierNameSyntax.NullableClone.Invocation(propertyTemp) : propertyTemp);
            propertyStatements.Statements.Add(setPropertyAdapter);
          } else {
            if (refOrOutArgument.IsDeclaration) {
              locals.Variables.Add((LuaIdentifierNameSyntax)refOrOutArgument.Expression);
            } else if (refOrOutArgument.IsSpecial) {
              CurFunction.Body.AddHeadVariable((LuaIdentifierNameSyntax)refOrOutArgument.Expression);
            }
            multipleAssignment.Lefts.Add(refOrOutArgument.Expression);
            if (isCopied) {
              var copy = refOrOutArgument.Expression.Assignment(LuaIdentifierNameSyntax.NullableClone.Invocation(refOrOutArgument.Expression));
              propertyStatements.Statements.Add(new LuaExpressionStatementSyntax(copy));
            }
          }
        }
      }

      switch (node.Parent.Kind()) {
        case SyntaxKind.ConditionalAccessExpression:
        case SyntaxKind.ExpressionStatement:
        case SyntaxKind.ConstructorDeclaration: {
          var symbol = (IMethodSymbol)semanticModel_.GetSymbolInfo(node).Symbol;
          if (!symbol.ReturnsVoid || node.IsKind(SyntaxKind.ObjectCreationExpression)) {
            var temp = node.Parent.IsKind(SyntaxKind.ExpressionStatement) ? LuaIdentifierNameSyntax.Placeholder : GetTempIdentifier();
            locals.Variables.Add(temp);
            multipleAssignment.Lefts.Add(temp);
          }
          FillRefOrOutArguments();
          multipleAssignment.Rights.Add(invocation);

          if (locals.Variables.Count > 0) {
            CurBlock.Statements.Add(locals);
            if (locals.Variables.SequenceEqual(multipleAssignment.Lefts)) {
              locals.Initializer = new LuaEqualsValueClauseListSyntax(multipleAssignment.Rights);
              if (propertyStatements.Statements.Count > 0) {
                CurBlock.Statements.Add(propertyStatements);
              }
              return LuaExpressionSyntax.EmptyExpression;
            }
          }

          if (propertyStatements.Statements.Count > 0) {
            CurBlock.Statements.Add(multipleAssignment);
            CurBlock.Statements.Add(propertyStatements);
            return LuaExpressionSyntax.EmptyExpression;
          }

          return multipleAssignment;
        }
        default: {
          bool isReturnsVoid = false;
          if (node.Parent.IsKind(SyntaxKind.ArrowExpressionClause)) {
            isReturnsVoid = CurMethodInfoOrNull?.Symbol.ReturnsVoid == true;
          }
          var temp = !isReturnsVoid ? GetTempIdentifier() : LuaIdentifierNameSyntax.Placeholder;
          locals.Variables.Add(temp);
          multipleAssignment.Lefts.Add(temp);
          FillRefOrOutArguments();
          multipleAssignment.Rights.Add(invocation);
          CurBlock.Statements.Add(locals);
          if (locals.Variables.SequenceEqual(multipleAssignment.Lefts)) {
            locals.Initializer = new LuaEqualsValueClauseListSyntax(multipleAssignment.Rights);
          } else {
            CurBlock.Statements.Add(multipleAssignment);
          }
          if (propertyStatements.Statements.Count > 0) {
            CurBlock.Statements.Add(propertyStatements);
          }
          return !isReturnsVoid ? temp : LuaExpressionSyntax.EmptyExpression;
        }
      }
    }

    private bool IsEnumToStringInvocationExpression(IMethodSymbol symbol, InvocationExpressionSyntax node, out LuaExpressionSyntax result) {
      result = null;
      if (symbol.Name == "ToString") {
        if (symbol.ContainingType.SpecialType == SpecialType.System_Enum) {
          var receiver = GetEnumToStringReceiver(node, out var target);
          var enumTypeSymbol = semanticModel_.GetTypeInfo(receiver).Type;
          // ((Enum)color).ToString(): the cast hides the type, which is the one cast; a value held as Enum has none to name.
          while (enumTypeSymbol?.SpecialType == SpecialType.System_Enum && (receiver is ParenthesizedExpressionSyntax parenthesized ? parenthesized.Expression : receiver) is CastExpressionSyntax cast) {
            receiver = cast.Expression;
            enumTypeSymbol = semanticModel_.GetTypeInfo(receiver).Type;
          }
          if (enumTypeSymbol == null || !enumTypeSymbol.IsEnumType(out _, out _)) {
            return false;
          }
          // The receiver of e?.ToString() has the type of a nullable enum, though its value is never nil there.
          bool isNullable = false;
          if (enumTypeSymbol.IsEnumType(out var enumType, out bool isNullableEnum)) {
            enumTypeSymbol = enumType;
            isNullable = isNullableEnum || node.Expression is MemberBindingExpressionSyntax;
          }
          result = BuildEnumToStringExpression(enumTypeSymbol, isNullable, target, receiver, GetEnumFormat(symbol, node));
          return true;
        } else if (symbol.ContainingType.SpecialType == SpecialType.System_Object && node.Expression is MemberAccessExpressionSyntax { Expression: var cast0 }
          && (cast0 is ParenthesizedExpressionSyntax parenthesized0 ? parenthesized0.Expression : cast0) is CastExpressionSyntax cast1
          && IsBoxType(semanticModel_.GetTypeInfo(cast1).Type) && semanticModel_.GetTypeInfo(cast1.Expression).Type is { } inner1
          && inner1.IsEnumType(out var castEnum, out bool castNullable)) {
          // ((object)color).ToString(): the cast is the one thing that hides the enum, so it is written as the enum's.
          result = BuildEnumToStringExpression(castEnum, castNullable, cast1.Expression.AcceptExpression(this), cast1.Expression);
          return true;
        } else if (symbol.ContainingType.IsEnumType(out var enumTypeSymbol, out bool isNullable)) {
          var receiver = GetEnumToStringReceiver(node, out var target);
          result = BuildEnumToStringExpression(enumTypeSymbol, isNullable || node.Expression is MemberBindingExpressionSyntax, target, receiver);
          return true;
        }
      }
      return false;
    }

    // The format of e.ToString("D"); null for e.ToString().
    private LuaExpressionSyntax GetEnumFormat(IMethodSymbol symbol, InvocationExpressionSyntax node) {
      if (symbol.Parameters.Length == 1 && symbol.Parameters[0].Type.IsStringType() && node.ArgumentList.Arguments.Count == 1) {
        return node.ArgumentList.Arguments[0].Expression.AcceptExpression(this);
      }
      return null;
    }

    // e.ToString() has e as its receiver; in e?.ToString() the call is a member binding, and the receiver is the expression
    // of the conditional access it belongs to, which the surrounding code has already put in a temporary.
    private ExpressionSyntax GetEnumToStringReceiver(InvocationExpressionSyntax node, out LuaExpressionSyntax target) {
      if (node.Expression is MemberBindingExpressionSyntax) {
        target = conditionalTemps_.Peek();
        return node.Ancestors().OfType<ConditionalAccessExpressionSyntax>().First().Expression;
      }

      var memberAccessExpression = (MemberAccessExpressionSyntax)node.Expression;
      target = memberAccessExpression.Expression.AcceptExpression(this);
      return memberAccessExpression.Expression;
    }

    private List<Func<LuaExpressionSyntax>> FillCodeTemplateInvocationArguments(IMethodSymbol symbol, ArgumentListSyntax argumentList, List<Func<LuaExpressionSyntax>> argumentExpressions, WrittenOrderArguments writtenOrder = null) {
      argumentExpressions ??= new List<Func<LuaExpressionSyntax>>();
      // What stands before the arguments (the receiver of an extension method called as one: xs.Max(selector: f)) moves the
      // index of a named argument.
      int offset = argumentExpressions.Count;
      foreach (var argument in argumentList.Arguments) {
        Func<LuaExpressionSyntax> expression = () => VisitExpression(argument.Expression);
        if (writtenOrder != null && !IsSteadyArgument(argument.Expression, argumentList)) {
          // Run here, in the order written, rather than where the template puts it.
          var temp = writtenOrder.Hold(GetTempIdentifier(), expression());
          expression = () => temp;
        }
        if (argument.NameColon != null) {
          string name = argument.NameColon.Name.Identifier.ValueText;
          int index = symbol.Parameters.IndexOf(i => i.Name == name);
          if (index == -1) {
            throw new InvalidOperationException();
          }
          argumentExpressions.AddAt(index + offset, expression);
        } else {
          argumentExpressions.Add(expression);
        }
      }

      for (int i = 0; i < argumentExpressions.Count; ++i) {
        int parameterIndex = i - offset;
        argumentExpressions[i] ??= () => GetDefaultParameterValue(symbol.Parameters[parameterIndex], argumentList.Parent, true);
      }

      if (symbol.Parameters.Length > argumentList.Arguments.Count) {
        argumentExpressions.AddRange(symbol.Parameters.Skip(argumentList.Arguments.Count).Where(i => !i.IsParams).Select(i => {
          Func<LuaExpressionSyntax> func = () => GetDefaultParameterValue(i, argumentList.Parent, true);
          return func;
        }));
      }

      return argumentExpressions;
    }

    private LuaExpressionSyntax CheckCodeTemplateInvocationExpression(IMethodSymbol symbol, InvocationExpressionSyntax node) {
      var kind = node.Expression.Kind();
      if (kind is SyntaxKind.SimpleMemberAccessExpression or SyntaxKind.MemberBindingExpression or SyntaxKind.IdentifierName) {
        if (IsEnumToStringInvocationExpression(symbol, node, out var result)) {
          return result;
        }

        string codeTemplate = XmlMetaProvider.GetMethodCodeTemplate(symbol);
        if (codeTemplate != null) {
          var argumentExpressions = new List<Func<LuaExpressionSyntax>>();
          var memberAccessExpression = node.Expression as MemberAccessExpressionSyntax;
          // A template's ref and out arguments are read again after it (see below), so such a call keeps the order of
          // the parameters.
          var writtenOrder = !node.ArgumentList.Arguments.Any(i => i.RefKindKeyword.IsOutOrRef()) && IsRunOutOfWrittenOrder(node.ArgumentList.Arguments, symbol.Parameters)
            ? new WrittenOrderArguments()
            : null;
          bool isHoldReceiver = writtenOrder != null && memberAccessExpression != null && !IsSteadyReceiver(memberAccessExpression.Expression, node.ArgumentList);
          LuaIdentifierNameSyntax receiverTemp = null;
          if (symbol.IsExtensionMethod) {
            if (symbol.ReducedFrom != null) {
              if (isHoldReceiver) {
                var temp = writtenOrder.Hold(GetTempIdentifier(), memberAccessExpression.Expression.AcceptExpression(this));
                argumentExpressions.Add(() => temp);
              } else if (memberAccessExpression != null) {
                argumentExpressions.Add(() => CloneElementsOfCopy(symbol, memberAccessExpression.Expression, memberAccessExpression.Expression.AcceptExpression(this)));
              } else {
                Contract.Assert(kind == SyntaxKind.MemberBindingExpression);
                argumentExpressions.Add(() => conditionalTemps_.Peek());
              }
            }
            if (symbol.ContainingType.IsSystemLinqEnumerable()) {
              CurCompilationUnit.ImportLinq();
            }
          } else if (isHoldReceiver) {
            // The template's {this}.
            receiverTemp = writtenOrder.Hold(GetTempIdentifier(), BuildMemberAccessTargetExpression(memberAccessExpression.Expression));
          }
#if false
          else if (!symbol.IsStatic) {
            if (memberAccessExpression != null) {
              argumentExpressions.Add(() => memberAccessExpression.Expression.AcceptExpression(this));
            } else {
              Contract.Assert(kind == SyntaxKind.MemberBindingExpression);
              argumentExpressions.Add(() => conditionalTemps_.Peek());
            }
          }
#endif

          FillCodeTemplateInvocationArguments(symbol, node.ArgumentList, argumentExpressions, writtenOrder);
          LuaExpressionSyntax invocationExpression = InternalBuildCodeTemplateExpression(
            codeTemplate,
            memberAccessExpression?.Expression,
            argumentExpressions,
            symbol.TypeArguments,
            kind == SyntaxKind.MemberBindingExpression ? conditionalTemps_.Peek() : receiverTemp);
          invocationExpression = WrapInWrittenOrder(writtenOrder, invocationExpression, node);

          var refOrOuts = node.ArgumentList.Arguments.Where(i => i.RefKindKeyword.IsOutOrRef());
          if (refOrOuts.Any()) {
            var refOrOutArguments = refOrOuts.Select(i => {
              var argument = i.AcceptExpression(this);
              return new RefOrOutArgument(argument, i);
            });
            return BuildInvokeRefOrOut(node, invocationExpression, refOrOutArguments);
          }

          return invocationExpression;
        }
      }

      return null;
    }

    private List<LuaExpressionSyntax> BuildInvocationArguments(IMethodSymbol symbol, InvocationExpressionSyntax node, out List<RefOrOutArgument> refOrOutArguments, WrittenOrderArguments writtenOrder = null) {
      refOrOutArguments = new List<RefOrOutArgument>();
      List<LuaExpressionSyntax> arguments;
      if (symbol != null) {
        arguments = BuildArgumentList(symbol, symbol.Parameters, node.ArgumentList, refOrOutArguments, writtenOrder);
        bool ignoreGeneric = generator_.XmlMetaProvider.IsMethodIgnoreGeneric(symbol);
        if (!ignoreGeneric) {
          if (symbol.MethodKind == MethodKind.DelegateInvoke) {
            foreach (var typeArgument in symbol.ContainingType.TypeArguments) {
              if (typeArgument.TypeKind == TypeKind.TypeParameter) {
                LuaExpressionSyntax typeName = GetTypeName(typeArgument);
                arguments.Add(typeName);
              }
            }
          } else {
            foreach (var typeArgument in symbol.TypeArguments) {
              LuaExpressionSyntax typeName = GetTypeName(typeArgument);
              arguments.Add(typeName);
            }
          }
        }
        TryRemoveNilArgumentsAtTail(symbol, arguments);
      } else {
        arguments = new List<LuaExpressionSyntax>();
        foreach (var argument in node.ArgumentList.Arguments) {
          if (argument.NameColon != null) {
            throw new CompilationErrorException(argument, "named argument is not support at dynamic");
          }
          FillInvocationArgument(arguments, argument, ImmutableArray<IParameterSymbol>.Empty, refOrOutArguments);
        }
      }
      return arguments;
    }

    private LuaInvocationExpressionSyntax CheckInvocationExpression(IMethodSymbol symbol, LuaExpressionSyntax expression) {
      LuaInvocationExpressionSyntax invocation;
      if (symbol is {IsExtensionMethod: true}) {
        if (expression is LuaMemberAccessExpressionSyntax memberAccess) {
          if (memberAccess.Name is LuaInternalMethodExpressionSyntax) {
            invocation = new LuaInvocationExpressionSyntax(memberAccess.Name);
            invocation.AddArgument(memberAccess.Expression);
          } else if (symbol.ReducedFrom != null) {
            invocation = BuildExtensionMethodInvocation(symbol.ReducedFrom, memberAccess.Expression);
          } else {
            invocation = new LuaInvocationExpressionSyntax(expression);
          }
        } else {
          invocation = new LuaInvocationExpressionSyntax(expression);
          /*if (symbol.ReducedFrom != null && symbol.HasAttribute<NativeLuaMemberAttribute>(out _)) {
            // invocation.AddArgument(((node.Expression as MemberAccessExpressionSyntax).Expression as IdentifierNameSyntax).Identifier.ValueText);
            // TODO: replace hacky solution that makes incorrect assumptions
            var thisArgument = new LuaMemberAccessExpressionSyntax(
              LuaIdentifierNameSyntax.This,
              ((node.Expression as MemberAccessExpressionSyntax).Expression as IdentifierNameSyntax).Identifier.ValueText);
            invocation.AddArgument(thisArgument);
          }*/
        }
      } else {
        if (expression is LuaMemberAccessExpressionSyntax memberAccess) {
          if (memberAccess.Name is LuaInternalMethodExpressionSyntax) {
            invocation = new LuaInvocationExpressionSyntax(memberAccess.Name);
            invocation.AddArgument(memberAccess.Expression);
          } else {
            invocation = new LuaInvocationExpressionSyntax(memberAccess);
            if (IsPreventDebug && symbol is {IsStatic: false}) {
              var containingType = symbol.ContainingType;
              if (containingType.IsBasicType()) {
                var typeName = GetTypeName(containingType);
                invocation = typeName.MemberAccess(memberAccess.Name).Invocation(memberAccess.Expression);
              } else if (containingType.SpecialType == SpecialType.System_Object || containingType.IsBasicTypInterface()) {
                var methodMemberAccess = LuaIdentifierNameSyntax.System.MemberAccess(new LuaCodeTemplateExpressionSyntax(symbol.ContainingType.Name, memberAccess.Name));
                invocation = methodMemberAccess.Invocation(memberAccess.Expression);
              }
            }
          }
        } else {
          invocation = new LuaInvocationExpressionSyntax(expression);
          if (expression is LuaInternalMethodExpressionSyntax) {
            if (!symbol.IsStatic) {
              invocation.AddArgument(LuaIdentifierNameSyntax.This);
            }
          }
        }
      }
      return invocation;
    }

    public override LuaSyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node) {
      var constExpression = GetConstExpression(node);
      if (constExpression != null) {
        return constExpression;
      }

      var symbol = (IMethodSymbol)semanticModel_.GetSymbolInfo(node).Symbol;
      if (symbol != null) {
        if (symbol.ReturnsVoid) {
          if (generator_.IsConditionalAttributeIgnore(symbol) || symbol.IsEmptyPartialMethod()) {
            return LuaExpressionSyntax.EmptyExpression;
          }
        }

        var codeTemplateExpression = CheckCodeTemplateInvocationExpression(symbol, node);
        if (codeTemplateExpression != null) {
          // A template may be written as an operator (a or b), so its copy is taken of it in parentheses.
          return CopyGivenBack(symbol, node, codeTemplateExpression, codeTemplateExpression.Parenthesized());
        }
      }

      var writtenOrder = new WrittenOrderArguments();
      var arguments = BuildInvocationArguments(symbol, node, out var refOrOutArguments, writtenOrder);
      var expression = node.Expression.AcceptExpression(this);
      // A function written in place and called (new Func<int>(() => v)()) is read as a value only in brackets.
      if (expression is LuaFunctionExpressionSyntax) {
        expression = expression.Parenthesized();
      }
      if (symbol != null && expression is LuaMemberAccessExpressionSyntax luaAccess && node.Expression is MemberAccessExpressionSyntax access) {
        if (symbol.MethodKind == MethodKind.Ordinary && generator_.StructMutation.ChangesThis(symbol) && IsStructTemporary(access.Expression)) {
          // list[0].Move(), First().Move(), a foreach variable's Move(): C# changes a copy.
          luaAccess.UpdateExpression(BuildValueTypeClone(symbol.ContainingType, luaAccess.Expression));
        } else {
          luaAccess.UpdateExpression(CloneElementsOfCopy(symbol, access.Expression, luaAccess.Expression));
        }
      }
      var invocation = CheckInvocationExpression(symbol, expression);
      invocation.AddArguments(arguments);
      LuaExpressionSyntax resultExpression = invocation;
      if (!writtenOrder.IsEmpty) {
        HoldReceiver(node, expression, invocation, writtenOrder);
        resultExpression = WrapInWrittenOrder(writtenOrder, invocation, node);
      } else if (symbol != null && symbol.HasAggressiveInliningAttribute()) {
        if (InliningInvocationExpression(node, symbol, invocation, out var inlineExpression)) {
          resultExpression = inlineExpression;
        }
      }
      if (refOrOutArguments.Count > 0) {
        resultExpression = BuildInvokeRefOrOut(node, resultExpression, refOrOutArguments);
      }
      return CopyGivenBack(symbol, node, resultExpression, resultExpression);
    }

    // C# runs what stands before a call's dot before the arguments: when arguments are run ahead of the call, it is run
    // ahead of them. It stands either before the Lua call's dot or colon (obj:M(a)) or as the call's first argument
    // (an extension method's, a private method's, a basic type's).
    private void HoldReceiver(InvocationExpressionSyntax node, LuaExpressionSyntax expression, LuaInvocationExpressionSyntax invocation, WrittenOrderArguments writtenOrder) {
      if (node.Expression is not MemberAccessExpressionSyntax memberAccess || IsSteadyReceiver(memberAccess.Expression, node.ArgumentList)
        || expression is not LuaMemberAccessExpressionSyntax luaMemberAccess) {
        return;
      }
      var receiver = luaMemberAccess.Expression;
      if (invocation.Expression == luaMemberAccess) {
        luaMemberAccess.UpdateExpression(writtenOrder.HoldFirst(GetTempIdentifier(), receiver));
      } else if (invocation.Arguments.Count > 0 && invocation.Arguments[0] == receiver) {
        invocation.Arguments[0] = writtenOrder.HoldFirst(GetTempIdentifier(), receiver);
      }
    }

    // A call that gives back a type parameter (list.First(), a generic class's Get()) gives the value it holds, not a
    // copy, so it is copied where a variable would be.
    private LuaExpressionSyntax CopyGivenBack(IMethodSymbol symbol, InvocationExpressionSyntax node, LuaExpressionSyntax expression, LuaExpressionSyntax copied) {
      // A method of the map's own that gives back a type parameter of its own copies what it returns (a return is a copy
      // site), so the call's value is a copy already when the call's type is itself a type parameter.
      bool isCopiedByCallee = symbol is { ReturnType.TypeKind: TypeKind.TypeParameter, ReturnsByRef: false, ReturnsByRefReadonly: false }
        && symbol.MethodKind is MethodKind.Ordinary or MethodKind.LocalFunction && generator_.IsFromCode(symbol);
      if (symbol != null && !isCopiedByCallee && (symbol.ReducedFrom ?? symbol).OriginalDefinition.ReturnType.TypeKind == TypeKind.TypeParameter) {
        var copy = copied;
        CheckValueTypeClone(symbol.ReturnType, node, ref copy);
        if (copy != copied) {
          return copy;
        }
      }
      return expression;
    }

    private LuaInvocationExpressionSyntax BuildExtensionMethodInvocation(IMethodSymbol reducedFrom, LuaExpressionSyntax expression) {
      var typeName = GetTypeName(reducedFrom.ContainingType);
      var methodName = GetMemberName(reducedFrom);
      return typeName.MemberAccess(methodName).Invocation(expression);
    }

    private LuaExpressionSyntax GetDefaultParameterValue(IParameterSymbol parameter, SyntaxNode node, bool isCheckCallerAttribute) {
      Contract.Assert(parameter.HasExplicitDefaultValue);
      LuaExpressionSyntax defaultValue = isCheckCallerAttribute ? CheckCallerAttribute(parameter, node) : null;
      if (defaultValue == null) {
        if (parameter.ExplicitDefaultValue == null && parameter.Type.IsValueType) {
          defaultValue = GetDefaultValueExpression(parameter.Type);
        } else {
          defaultValue = GetLiteralExpression(parameter.ExplicitDefaultValue);
        }
      }
      Contract.Assert(defaultValue != null);
      return defaultValue;
    }

    private void CheckInvocationDefaultArguments(
      ISymbol symbol,
      ImmutableArray<IParameterSymbol> parameters,
      List<LuaExpressionSyntax> arguments,
      List<(NameColonSyntax Name, ExpressionSyntax Expression)> argumentNodeInfos,
      SyntaxNode node,
      bool isCheckCallerAttribute) {
      if (parameters.Length > arguments.Count) {
        var optionalParameters = parameters.Skip(arguments.Count);
        foreach (IParameterSymbol parameter in optionalParameters) {
          if (parameter.IsParams && parameter.Type is INamedTypeSymbol { IsValueType: false }) {
            arguments.Add(BuildParamsCollection(parameter.Type, new List<LuaExpressionSyntax>()));
          } else if (parameter.IsParams) {
            ITypeSymbol arrayElemnetType;
            if (parameter.Type.IsValueType) {
              var namedTypeSymbol = (INamedTypeSymbol)parameter.Type;
              arrayElemnetType = namedTypeSymbol.TypeArguments.First();
            } else {
              var arrayType = (IArrayTypeSymbol)parameter.Type;
              arrayElemnetType = arrayType.ElementType;
            }
            var elementType = GetTypeName(arrayElemnetType);
            arguments.Add(LuaIdentifierNameSyntax.EmptyArray.Invocation(elementType));
          } else {
            LuaExpressionSyntax defaultValue = GetDefaultParameterValue(parameter, node, isCheckCallerAttribute);
            arguments.Add(defaultValue);
          }
        }
      } else if (!parameters.IsEmpty) {
        IParameterSymbol last = parameters.Last();
        // A lambda's or a delegate's params is packed as a method's is.
        bool isCodeParams = generator_.IsFromLuaModule(symbol) || symbol is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke or MethodKind.AnonymousFunction };
        if (last.IsParams && isCodeParams && !generator_.HasParamsAttribute(symbol)) {
          if (parameters.Length == arguments.Count) {
            var paramsArgument = argumentNodeInfos.Last();
            if (paramsArgument.Name != null) {
              string name = paramsArgument.Name.Name.Identifier.ValueText;
              if (name != last.Name) {
                paramsArgument = argumentNodeInfos.First(i => i.Name != null && i.Name.Name.Identifier.ValueText == last.Name);
              }
            }
            // An argument that already is the parameter's collection is passed as it is.
            var paramsType = semanticModel_.GetTypeInfo(paramsArgument.Expression).Type;
            bool isCollection = paramsType != null && semanticModel_.Compilation.ClassifyConversion(paramsType, last.Type).IsImplicit;
            if (!isCollection) {
              arguments[^1] = BuildParamsCollection(last.Type, new List<LuaExpressionSyntax> { arguments.Last() });
            }
          } else {
            int otherParameterCount = parameters.Length - 1;
            var paramsArguments = arguments.Skip(otherParameterCount).ToList();
            arguments.RemoveRange(otherParameterCount, arguments.Count - otherParameterCount);
            arguments.Add(BuildParamsCollection(last.Type, paramsArguments));
          }
        }
      }

      for (int i = 0; i < arguments.Count; ++i) {
        if (arguments[i] == null) {
          LuaExpressionSyntax defaultValue = GetDefaultParameterValue(parameters[i], node, isCheckCallerAttribute);
          arguments[i] = defaultValue;
        }
      }
    }

    // params int[] is an array; params List<int>, IEnumerable<int> or a span (C# 13) is the collection a collection
    // expression of its type is.
    private LuaExpressionSyntax BuildParamsCollection(ITypeSymbol type, List<LuaExpressionSyntax> elements) {
      return type is IArrayTypeSymbol arrayTypeSymbol ? BuildArray(arrayTypeSymbol, elements.ToArray()) : BuildCollection(type, elements);
    }

    private void CheckInvocationDefaultArguments(ISymbol symbol, ImmutableArray<IParameterSymbol> parameters, List<LuaExpressionSyntax> arguments, BaseArgumentListSyntax node) {
      var argumentNodeInfos = node.Arguments.Select(i => (i.NameColon, i.Expression)).ToList();
      CheckInvocationDefaultArguments(symbol, parameters, arguments, argumentNodeInfos, node.Parent, true);
    }

    private void CheckPrevIsInvokeStatement(ExpressionSyntax node) {
      SyntaxNode current = node;
      while (true) {
        var parent = current.Parent;
        if (parent == null) {
          return;
        }

        switch (parent.Kind()) {
          case SyntaxKind.Argument:
          case SyntaxKind.LocalDeclarationStatement:
          case SyntaxKind.CastExpression: {
            return;
          }

          default: {
            if (parent is AssignmentExpressionSyntax assignment && assignment.Right == current) {
              return;
            }
            break;
          }
        }

        if (parent.IsKind(SyntaxKind.ExpressionStatement)) {
          break;
        }
        current = parent;
      }

      var curBlock = CurBlockOrNull;
      if (curBlock != null) {
        // Not a line mark (/*[[--@mw 3:12]]*/), which is a comment in Lua: a `;` on it is part of the comment.
        var statement = curBlock.Statements.FindLast(i => !i.IsNoCode());
        if (statement != null) {
          statement.ForceSemicolon = true;
        }
      }
    }

    private LuaExpressionSyntax BuildMemberAccessTargetExpression(ExpressionSyntax targetExpression) {
      var expression = targetExpression.AcceptExpression(this);
      SyntaxKind kind = targetExpression.Kind();
      if ((kind is >= SyntaxKind.NumericLiteralExpression and <= SyntaxKind.NullLiteralExpression) || (expression is LuaLiteralExpressionSyntax)) {
        CheckPrevIsInvokeStatement(targetExpression);
        expression = expression.Parenthesized();
      }
      return expression;
    }

    private enum OwnGenericTypeAccess { None, InType, InNestedType }

    // A static member of a generic type named through the type with its own type parameters (Pool<T>.Take(), Pool<T>.count)
    // inside it, or inside a type nested in it, is the member the bare name is. Named so, it was read from the type's table,
    // which does not hold what the type keeps only in a local: a static method was given the type as its first argument, and
    // a private static field read nil. Named with other type arguments (Pool<int>.count), it is another type's.
    private OwnGenericTypeAccess GetOwnGenericTypeAccess(ISymbol symbol, ExpressionSyntax expression) {
      if (!symbol.IsStatic || symbol.ContainingType is not { IsGenericType: true } containingType
        || !containingType.EQ(containingType.OriginalDefinition)
        || expression is not (GenericNameSyntax or MemberAccessExpressionSyntax { Name: GenericNameSyntax } or QualifiedNameSyntax { Right: GenericNameSyntax } or AliasQualifiedNameSyntax { Name: GenericNameSyntax })
        || !containingType.EQ(semanticModel_.GetSymbolInfo(expression).Symbol)) {
        return OwnGenericTypeAccess.None;
      }
      for (var type = CurTypeSymbol?.OriginalDefinition; type != null; type = type.ContainingType) {
        if (type.EQ(containingType)) {
          return type.EQ(CurTypeSymbol.OriginalDefinition) ? OwnGenericTypeAccess.InType : OwnGenericTypeAccess.InNestedType;
        }
      }
      return OwnGenericTypeAccess.None;
    }

    private LuaExpressionSyntax BuildMemberAccessExpression(ISymbol symbol, ExpressionSyntax node) {
      bool isExtensionMethod = symbol.Kind == SymbolKind.Method && ((IMethodSymbol)symbol).IsExtensionMethod;
      if (isExtensionMethod) {
        return node.AcceptExpression(this);
      }

      if (symbol.IsStatic) {
        if (symbol.Kind == SymbolKind.Method) {
          if (symbol.ContainingType?.SpecialType == SpecialType.System_Enum) {
            return generator_.GetTypeName(symbol.ContainingType);
          }
        } else if (symbol.Kind == SymbolKind.Field) {
          if (node.Parent.Parent.Kind().IsAssignment()) {
            var assignment = (AssignmentExpressionSyntax)node.Parent.Parent;
            if (assignment.Left == node.Parent) {
              var type = semanticModel_.GetTypeInfo(node).Type;
              if (!symbol.ContainingType.EQ(type)) {
                return generator_.GetTypeName(symbol.ContainingType);
              }
            }
          }
        }
      }

      return BuildMemberAccessTargetExpression(node);
    }

    private LuaExpressionSyntax CheckMemberAccessCodeTemplate(ISymbol symbol, MemberAccessExpressionSyntax node) {
      switch (symbol.Kind)
      {
        case SymbolKind.Field:
        {
          IFieldSymbol fieldSymbol = (IFieldSymbol)symbol;
          if (fieldSymbol.ContainingType.IsTupleType) {
            int elementIndex = fieldSymbol.GetTupleElementIndex();
            var targetExpression = node.Expression.AcceptExpression(this);
            return new LuaTableIndexAccessExpressionSyntax(targetExpression, elementIndex);
          }

          string codeTemplate = XmlMetaProvider.GetFieldCodeTemplate(fieldSymbol);
          if (codeTemplate != null) {
            return BuildCodeTemplateExpression(codeTemplate, node.Expression);
          }

          if (fieldSymbol.HasConstantValue) {
            if (!fieldSymbol.IsStringConstNotInline()) {
              return GetConstLiteralExpression(fieldSymbol);
            }
          }

          if (XmlMetaProvider.IsFieldForceProperty(fieldSymbol)) {
            var expression = node.Expression.AcceptExpression(this);
            var propertyIdentifierName = new LuaPropertyOrEventIdentifierNameSyntax(true, GetMemberName(symbol));
            return new LuaPropertyAdapterExpressionSyntax(expression, propertyIdentifierName, !fieldSymbol.IsStatic);
          }

          break;
        }
        case SymbolKind.Property:
        {
          var propertySymbol = (IPropertySymbol)symbol;
          bool isGet = node.IsGetExpressionNode();
          string codeTemplate = XmlMetaProvider.GetPropertyCodeTemplate(propertySymbol, isGet);
          if (codeTemplate != null) {
            var result = BuildCodeTemplateExpression(codeTemplate, node.Expression);
            if (codeTemplate[0] == '#' && node.Parent.Parent.IsKind(SyntaxKind.InvocationExpression)) {
              result = result.Parenthesized();
            }
            return result;
          }

          break;
        }
      }

      return null;
    }

    private LuaExpressionSyntax InternalVisitMemberAccessExpression(ISymbol symbol, MemberAccessExpressionSyntax node) {
      var codeTemplateExpression = CheckMemberAccessCodeTemplate(symbol, node);
      if (codeTemplateExpression != null) {
        return codeTemplateExpression;
      }

      if (node.Expression.IsKind(SyntaxKind.ThisExpression)) {
        var nameExpression = node.Name.AcceptExpression(this);
        if (nameExpression is LuaPropertyTemplateExpressionSyntax thisTemplate) {
          return BuildFieldOrPropertyMemberAccessExpression(LuaIdentifierNameSyntax.This, thisTemplate, false);
        }
        if (symbol.Kind == SymbolKind.Method) {
          if (IsDelegateExpression((IMethodSymbol)symbol, node, nameExpression, LuaIdentifierNameSyntax.This, out var delegateExpression)) {
            return delegateExpression;
          }
        }
        return nameExpression;
      }

      if (node.Expression.IsKind(SyntaxKind.BaseExpression)) {
        var baseExpression = node.Expression.AcceptExpression(this);
        var nameExpression = node.Name.AcceptExpression(this);
        if (symbol.Kind is SymbolKind.Property or SymbolKind.Event) {
          switch (nameExpression)  {
            case LuaPropertyAdapterExpressionSyntax propertyMethod:  {
              if (baseExpression != LuaIdentifierNameSyntax.This) {
                propertyMethod.ArgumentList.AddArgument(LuaIdentifierNameSyntax.This);
                propertyMethod.Update(baseExpression, false);
              } else {
                propertyMethod.Update(baseExpression, true);
              }
              return propertyMethod;
            }
            case LuaMemberAccessExpressionSyntax memberAccess when memberAccess.Expression == LuaIdentifierNameSyntax.This:
              return nameExpression;
            case LuaPropertyTemplateExpressionSyntax baseTemplate:
              return BuildFieldOrPropertyMemberAccessExpression(LuaIdentifierNameSyntax.This, baseTemplate, false);
            default:
              return baseExpression.MemberAccess(nameExpression);
          }
        }

        if (baseExpression == LuaIdentifierNameSyntax.This) {
          return baseExpression.MemberAccess(nameExpression, symbol.Kind == SymbolKind.Method);
        }

        return new LuaInternalMethodExpressionSyntax(baseExpression.MemberAccess(nameExpression));
      }

      // Pool<T>.count inside a type nested in Pool<T> is written as Pool<T>'s public member is, which a type nested in a
      // generic one reads through the type (the bare name is so too): a private one is made public for it.
      var ownGenericTypeAccess = GetOwnGenericTypeAccess(symbol, node.Expression);
      if (ownGenericTypeAccess == OwnGenericTypeAccess.InNestedType && symbol.IsPrivate()) {
        generator_.AddForcePublicSymbol(symbol);
        // A private property or event with accessors, which the name alone would name through its type, is read as a public
        // one is.
        if ((symbol is IPropertySymbol property ? !IsPropertyTemplate(property) : symbol is IEventSymbol) && !generator_.IsPropertyFieldOrEventField(symbol)) {
          var accessor = new LuaPropertyAdapterExpressionSyntax(new LuaPropertyOrEventIdentifierNameSyntax(symbol.Kind == SymbolKind.Property, GetMemberName(symbol)));
          return BuildFieldOrPropertyMemberAccessExpression(BuildMemberAccessExpression(symbol, node.Expression), accessor, true);
        }
      }

      if (symbol.IsStatic && ((node.Expression.IsKind(SyntaxKind.IdentifierName) && CurTypeSymbol.IsContainsInternalSymbol(symbol)) || ownGenericTypeAccess == OwnGenericTypeAccess.InType)) {
        // Inside a generic type, a private member a type nested in it reads has been made public (the nested types are
        // written first), and is read as a public one is.
        bool isPrivate = ownGenericTypeAccess == OwnGenericTypeAccess.InType ? generator_.IsPrivate(symbol) : symbol.IsPrivate();
        bool isOnlyName = false;
        switch (symbol.Kind) {
          case SymbolKind.Method: {
            isOnlyName = true;
            break;
          }
          case SymbolKind.Property:
          case SymbolKind.Event: {
            // A private static auto-property or field-like event is kept, as a private static field is, only in a local.
            if (!generator_.IsPropertyFieldOrEventField(symbol) || isPrivate) {
              isOnlyName = true;
            }
            break;
          }
          case SymbolKind.Field: {
            if (isPrivate) {
              isOnlyName = true;
            }
            break;
          }
        }
        if (isOnlyName) {
          return node.Name.AcceptExpression(this);
        }
      }

      var name = node.Name.AcceptExpression(this);
      if (generator_.IsInlineSymbol(symbol) && symbol.Kind == SymbolKind.Property) {
        return name;
      }

      var expression = BuildMemberAccessExpression(symbol, node.Expression);
      if (name is LuaInvocationExpressionSyntax luaInvocation && luaInvocation.Expression == LuaIdentifierNameSyntax.NullableClone) {
        for (var i = 0;i < luaInvocation.Arguments.Count;i++) {
          luaInvocation.Arguments[i] = BuildFieldOrPropertyMemberAccessExpression(expression, luaInvocation.Arguments[i], symbol.IsStatic);
        }
        return name;
      }

      return symbol.Kind switch {
        SymbolKind.Property or SymbolKind.Event =>
          BuildFieldOrPropertyMemberAccessExpression(expression, name, symbol.IsStatic),
        
        SymbolKind.Method when IsDelegateExpression((IMethodSymbol)symbol, node, name, expression, out var delegateExpression) =>
          delegateExpression,

        _ => expression.MemberAccess(name, !symbol.IsStatic && symbol.Kind == SymbolKind.Method)
      };
    }

    private bool IsDelegateExpression(IMethodSymbol symbol, MemberAccessExpressionSyntax node, LuaExpressionSyntax name, LuaExpressionSyntax expression, out LuaExpressionSyntax delegateExpression) {
      if (!node.Parent.IsKind(SyntaxKind.InvocationExpression)) {
        if (!IsInternalMember(symbol)) {
          if (symbol.IsExtensionMethod) {
            var typeName = GetTypeName(symbol.ContainingType);
            name = typeName.MemberAccess(name);
          } else if (!symbol.IsStatic && !IsRepeatableTarget(expression)) {
            // System.fn(Make(), Make().Tick) would run Make() twice: bind the target once, (function (t) return System.fn(t, t.Tick) end)(Make())
            var function = new LuaFunctionExpressionSyntax();
            PushFunction(function);
            var temp = GetTempIdentifier();
            function.AddParameter(temp);
            function.AddStatement(new LuaReturnStatementSyntax(BuildDelegateNameExpression(symbol, temp, temp.MemberAccess(name), node)));
            PopFunction();
            delegateExpression = new LuaInvocationExpressionSyntax(new LuaParenthesizedExpressionSyntax(function), expression);
            return true;
          } else {
            name = expression.MemberAccess(name);
          }
        }
        delegateExpression = BuildDelegateNameExpression(symbol, expression, name, node);
        return true;
      }

      if (IsDelegateInvoke(symbol, node.Name)) {
        delegateExpression = expression;
        return true;
      }
      delegateExpression = null;
      return false;
    }

    /// <summary>A name or a chain of field reads, which can be written twice with no side effect.</summary>
    private static bool IsRepeatableTarget(LuaExpressionSyntax expression) {
      return expression switch {
        LuaSymbolNameSyntax symbolName => symbolName.NameExpression is null || IsRepeatableTarget(symbolName.NameExpression),
        LuaIdentifierNameSyntax => true,
        LuaMemberAccessExpressionSyntax memberAccess => !memberAccess.IsObjectColon && IsRepeatableTarget(memberAccess.Expression),
        _ => false,
      };
    }

    private static bool IsDelegateInvoke(ISymbol symbol, SimpleNameSyntax name) {
      return symbol.ContainingType.IsDelegateType() && name.Identifier.ValueText == "Invoke";
    }

    public override LuaSyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node) {
      ISymbol symbol = semanticModel_.GetSymbolInfo(node).Symbol;
      if (symbol == null) {  // dynamic
        var expressSymbol = semanticModel_.GetSymbolInfo(node.Expression).Symbol;
        var expression = node.Expression.AcceptExpression(this);
        bool isObjectColon = node.Parent.IsKind(SyntaxKind.InvocationExpression) && expressSymbol.Kind != SymbolKind.NamedType;
        LuaIdentifierNameSyntax name = node.Name.Identifier.ValueText;
        return expression.MemberAccess(name, isObjectColon);
      }

      if (symbol.Kind == SymbolKind.NamedType) {
        var expressionSymbol = semanticModel_.GetSymbolInfo(node.Expression).Symbol;
        if (expressionSymbol.Kind is SymbolKind.Namespace or SymbolKind.NamedType) {
          return node.Name.Accept(this);
        }
      }

      var result = InternalVisitMemberAccessExpression(symbol, node);
      // So does a property (n.Value, pair.Value); one read as its field is copied where its name is read.
      if (symbol is IPropertySymbol { OriginalDefinition.Type.TypeKind: TypeKind.TypeParameter } property
        && !(node.Name is IdentifierNameSyntax propertyName && IsPropertyField(propertyName, property))) {
        CheckValueTypeClone(property.Type, node, ref result);
      }
      return result;
    }

    // Whether the type's static function sets the field: the type has a static constructor, or the field starts with a value that is no constant.
    private bool IsSetByStaticConstructor(ISymbol symbol) {
      if (generator_.IsExplicitStaticCtorExists(symbol.ContainingType)) {
        return true;
      }
      return symbol.DeclaringSyntaxReferences.Select(i => i.GetSyntax()).OfType<VariableDeclaratorSyntax>()
        .Any(i => i.Initializer != null && !semanticModel_.GetConstantValue(i.Initializer.Value).HasValue);
    }

    private LuaExpressionSyntax BuildStaticFieldName(ISymbol symbol, bool isReadOnly, IdentifierNameSyntax node) {
      Contract.Assert(symbol.IsStatic);
      LuaIdentifierNameSyntax name = GetMemberName(symbol);
      bool isPrivate = generator_.IsPrivate(symbol);
      if (!isPrivate) {
        if (isReadOnly) {
          if (node.Parent.IsKind(SyntaxKind.SimpleAssignmentExpression)) {
            var assignmentExpression = (AssignmentExpressionSyntax)node.Parent;
            if (assignmentExpression.Left == node) {
              CurType.AddStaticReadOnlyAssignmentName(name, generator_.IsMoreThanUpValueStaticCtorField(symbol));
            }
          }
          if (CheckUsingStaticNameSyntax(symbol, node, name, out var newExpression)) {
            return newExpression;
          }
        } else {
          if (IsInternalNode(node)) {
            var methodInfo = CurMethodInfoOrNull;
            if (methodInfo != null && methodInfo.Symbol.MethodKind == MethodKind.SharedConstructor) {
              bool isThisType = true;
              if (node.Parent.Kind().IsAssignment()) {
                var assignment = (AssignmentExpressionSyntax)node.Parent;
                if (assignment.Left == node && !symbol.ContainingType.EQ(methodInfo.Symbol.ContainingType)) {
                  isThisType = false;
                }
              }
              if (isThisType) {
                return LuaIdentifierNameSyntax.This.MemberAccess(name);
              }
            }

            var typeName = GetTypeName(symbol.ContainingType);
            return typeName.MemberAccess(name);
          }

          if (CheckUsingStaticNameSyntax(symbol, node, name, out var newExpression)) {
            return newExpression;
          }
        }
      } else {
        if (!CurTypeSymbol.IsContainsInternalSymbol(symbol)) {
          if (symbol.IsPrivate()) {
            generator_.AddForcePublicSymbol(symbol);
          }
          var typeName = GetTypeName(symbol.ContainingType);
          return typeName.MemberAccess(name);
        }
        // A type nested in the one that has the field reads it as a local of the outer type's chunk, which does not run the outer
        // type's static constructor: the nested type's own runs it first (C149).
        if (!symbol.ContainingType.EQ(CurTypeSymbol) && !symbol.ContainingType.IsGenericType && IsSetByStaticConstructor(symbol)) {
          CurType.AddOuterStaticTouch(symbol.ContainingType.ToDisplayString(), GetTypeName(symbol.ContainingType));
        }
      }

      if ((IsInternalNode(node) && generator_.IsMoreThanUpValueStaticCtorField(symbol)) || (isPrivate && IsMoreThanLocalVariables(symbol))) {
        return LuaIdentifierNameSyntax.MoreManyLocalVarTempTable.MemberAccess(name);
      }

      return name;
    }

    private bool IsInternalNode(NameSyntax node) {
      var parentNode = node.Parent;
      switch (parentNode.Kind()) {
        case SyntaxKind.SimpleMemberAccessExpression: {
          MemberAccessExpressionSyntax parent = (MemberAccessExpressionSyntax)parentNode;
          if (parent.Expression.IsKind(SyntaxKind.ThisExpression)) {
            return true;
          }

          if (parent.Expression == node) {
            // The first name of an extended property pattern ({ Inner.X: 9 }) is a member of the value tested.
            SyntaxNode top = parent;
            while (top.Parent is MemberAccessExpressionSyntax) {
              top = top.Parent;
            }
            return top.Parent is not ExpressionColonSyntax;
          }
          return false;
        }
        case SyntaxKind.MemberBindingExpression:
        case SyntaxKind.NameColon:
        case SyntaxKind.NameEquals: {
          return false;
        }
        case SyntaxKind.SimpleAssignmentExpression: {
          AssignmentExpressionSyntax parent = (AssignmentExpressionSyntax)parentNode;
          if (parent.Right != node) {
            switch (parent.Parent.Kind()) {
              case SyntaxKind.ObjectInitializerExpression:
              case SyntaxKind.WithInitializerExpression:
                return false;
            }
          }
          break;
        }
      }
      return true;
    }

    private bool IsEventAddOrRemoveIdentifierName(IdentifierNameSyntax node) {
      SyntaxNode current = node;
      while (true) {
        var parent = current.Parent;
        if (parent == null) {
          break;
        }

        var kind = parent.Kind();
        if (kind is SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression) {
          var assignment = (AssignmentExpressionSyntax)parent;
          return assignment.Left == current;
        }

        if (kind == SyntaxKind.SimpleMemberAccessExpression) {
          var memberAccessExpression = (MemberAccessExpressionSyntax)parent;
          if (memberAccessExpression.Name != current) {
            break;
          }
        } else {
          break;
        }

        current = parent;
      }

      return false;
    }

    // The name after the dot of a member access or of a ?. binding, whose receiver the caller fills in.
    private static bool IsMemberNameOfAccess(IdentifierNameSyntax node) {
      return node.Parent is MemberAccessExpressionSyntax access && access.Name == node
        || node.Parent is MemberBindingExpressionSyntax
        || node.Parent is QualifiedNameSyntax;
    }

    // The receiver of a property template written by its bare name: the instance for an instance property; a static one has
    // none, and its type stands for {this}.
    private LuaExpressionSyntax GetPropertyTemplateReceiver(IPropertySymbol symbol) {
      return symbol.IsStatic ? GetTypeName(symbol.ContainingType) : LuaIdentifierNameSyntax.This;
    }

    // Inside its class an auto-property is read as its field, but only when nothing can override it: an abstract property
    // has no field, and an override of a virtual one would never be asked.
    private bool IsPropertyField(IdentifierNameSyntax node, IPropertySymbol propertySymbol) {
      return IsPropertyField(propertySymbol) || (IsInternalNode(node) && !propertySymbol.IsOverridable() && generator_.IsAutoProperty(propertySymbol));
    }

    // Whether the name is written in the code of the type that has the property: a get-only auto-property is written only
    // there (in a constructor or an initializer), and C# writes its backing field.
    private static bool IsNameWritten(IdentifierNameSyntax node) {
      ExpressionSyntax target = node;
      if (node.Parent is MemberAccessExpressionSyntax memberAccess && memberAccess.Name == node && memberAccess.Expression.IsKind(SyntaxKind.ThisExpression)) {
        target = memberAccess;
      }
      switch (target.Parent) {
        case AssignmentExpressionSyntax assignment:
          return assignment.Left == target;
        case PrefixUnaryExpressionSyntax prefix:
          return prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression;
        case PostfixUnaryExpressionSyntax postfix:
          return postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression;
        case ArgumentSyntax { Parent: TupleExpressionSyntax tuple }:
          // (A, B) = (1, 2)
          return tuple.Parent is AssignmentExpressionSyntax deconstruction && deconstruction.Left == tuple;
        default:
          return false;
      }
    }

    private LuaExpressionSyntax VisitPropertyOrEventIdentifierName(IdentifierNameSyntax node, ISymbol symbol, bool isProperty, out bool isField) {
      bool isReadOnly;
      if (isProperty) {
        var propertySymbol = (IPropertySymbol)symbol;
        isField = IsPropertyField(node, propertySymbol);
        isReadOnly = propertySymbol.IsReadOnly;
        if (IsPropertyTemplate(propertySymbol)) {
          var (get, set) = generator_.GetPropertyTemplateFromAttribute(symbol);
          return new LuaPropertyTemplateExpressionSyntax(get, set);
        }

        // A get-only auto-property that can be overridden is an accessor over an inner field and has no setter, as the one
        // that overrides an abstract property has: its constructor sets the inner field, as C# sets the backing field.
        if (!isField && propertySymbol.SetMethod == null && !propertySymbol.IsStatic && propertySymbol.IsOverridable()
          && IsInternalNode(node) && IsNameWritten(node) && generator_.IsAutoProperty(propertySymbol)) {
          isField = true;
          return LuaIdentifierNameSyntax.This.MemberAccess(generator_.GetInnerName(propertySymbol));
        }
      } else {
        var eventSymbol = (IEventSymbol)symbol;
        isField = IsEventField(eventSymbol);
        isReadOnly = false;
        if (!isField) {
          if (!IsEventAddOrRemoveIdentifierName(node)) {
            isField = true;
          }
        }
      }

      if (isField) {
        if (symbol.IsStatic) {
          return BuildStaticFieldName(symbol, isReadOnly, node);
        }

        // A field-like event that is not kept as a plain field (one that overrides or may be overridden) keeps its handlers
        // under its inner name, which is another than the event's where a base type has the name (System.event("Fired1")).
        LuaIdentifierNameSyntax fieldName = !isProperty && !IsEventField((IEventSymbol)symbol)
          ? generator_.GetInnerName(symbol)
          : GetMemberName(symbol);
        if (IsInternalNode(node)) {
          return LuaIdentifierNameSyntax.This.MemberAccess(fieldName);
        }

        return fieldName;
      }

      if (isProperty) {
        var propertySymbol = (IPropertySymbol)symbol;
        if (IsWantInline(propertySymbol)) {
          if (InliningPropertyGetExpression(node, propertySymbol.GetMethod, out var inlineExpression)) {
            return inlineExpression;
          }
        }
      }

      var name = GetMemberName(symbol);
      var identifierName = new LuaPropertyOrEventIdentifierNameSyntax(isProperty, name);
      if (symbol.IsStatic) {
        var identifierExpression = new LuaPropertyAdapterExpressionSyntax(identifierName);
        if (CheckUsingStaticNameSyntax(symbol, node, identifierExpression, out var newExpression)) {
          if (symbol.IsPrivate()) {
            generator_.AddForcePublicSymbol(symbol);
          }
          return newExpression;
        }

        if (symbol.IsPrivate() && !CurTypeSymbol.IsContainsInternalSymbol(symbol)) {
          generator_.AddForcePublicSymbol(symbol);
          var usingStaticType = GetTypeName(symbol.ContainingType);
          identifierExpression.Update(usingStaticType, false);
        }
        return identifierExpression;
      }

      if (IsInternalMember(symbol)) {
        var propertyAdapter = new LuaPropertyAdapterExpressionSyntax(identifierName);
        propertyAdapter.ArgumentList.AddArgument(LuaIdentifierNameSyntax.This);
        return propertyAdapter;
      }

      if (IsInternalNode(node)) {
        return new LuaPropertyAdapterExpressionSyntax(LuaIdentifierNameSyntax.This, identifierName, true);
      }

      if (symbol.IsPrivate() && !CurTypeSymbol.IsContainsInternalSymbol(symbol)) {
        generator_.AddForcePublicSymbol(symbol);
      }
      return new LuaPropertyAdapterExpressionSyntax(identifierName);
    }

    private static bool IsParentDelegateName(NameSyntax node) {
      var kind = node.Parent.Kind();
      return kind switch {
        SyntaxKind.SimpleMemberAccessExpression or
        SyntaxKind.InvocationExpression or
        SyntaxKind.MemberBindingExpression => false,
        _ => true
      };
    }

    private sealed class GenericPlaceholder {
      public ITypeSymbol Symbol { get; }
      private readonly int index_;
      public int TypeParameterIndex => index_ + 1;
      public bool IsTypeParameter => index_ != -1;
      public bool IsSwapped { get; private set; }

      public GenericPlaceholder(ITypeSymbol symbol, int index = -1) {
        Symbol = symbol;
        index_ = index;
      }

      public LuaExpressionSyntax Build(LuaSyntaxNodeTransform transform) {
        return IsTypeParameter ? TypeParameterIndex.ToString(CultureInfo.InvariantCulture) : transform.GetTypeName(Symbol);
      }

      public static void Swap(List<GenericPlaceholder> placeholders, int x, int y) {
        var itemX = placeholders[x];
        var itemY = placeholders[y];
        placeholders[x] = itemY;
        placeholders[y] = itemX;

        itemX.IsSwapped = true;
        itemY.IsSwapped = true;
      }

      public static bool IsEnable(List<GenericPlaceholder> placeholders) {
        int index = 0;
        foreach (var placeholder in placeholders) {
          if (!placeholder.IsTypeParameter) {
            return true;
          }

          if (placeholder.index_ != index) {
            return true;
          }

          ++index;
        }

        return false;
      }
    }

    private sealed class TypeParameterPlaceholder {
      public ITypeSymbol Symbol;
      public int ParameterIndex;
    }

    private IMethodSymbol GetDelegateTargetMethodSymbol(CSharpSyntaxNode node) {
      // Compiled code passes a delegate's type arguments when it calls it, so its own definition's parameter can leave them
      // to the call; the core's Lua passes none, so a method of the core takes the parameter of its given type arguments.
      if (node.Parent is ArgumentSyntax argument && semanticModel_.GetSymbolInfo(argument.Parent.Parent).Symbol is IMethodSymbol symbol) {
        var parameter = GetParameterSymbol(generator_.IsFromLuaModule(symbol) ? symbol.OriginalDefinition : symbol, argument);
        return ((INamedTypeSymbol)parameter.Type).DelegateInvokeMethod;
      }
      while (node.Parent is ParenthesizedExpressionSyntax parenthesized) {
        node = parenthesized;
      }
      var typeInfo = node.Parent is CastExpressionSyntax cast ? semanticModel_.GetTypeInfo(cast).Type : semanticModel_.GetTypeInfo(node).ConvertedType;
      return (typeInfo as INamedTypeSymbol)?.DelegateInvokeMethod ?? throw new InvalidProgramException();
    }

    private void CheckDelegateBind(IMethodSymbol symbol, CSharpSyntaxNode node, ref LuaExpressionSyntax nameExpression) {
      const int kReturnParameterIndex = int.MaxValue;
      if (symbol.IsGenericMethod) {
        var originalDefinition = symbol.OriginalDefinition;
        if (!originalDefinition.EQ(symbol)) {
          var targetMethodSymbol = GetDelegateTargetMethodSymbol(node);
          var targetTypeParameters = new List<TypeParameterPlaceholder>();
          foreach (var typeArgument in targetMethodSymbol.ContainingType.TypeArguments) {
            if (typeArgument.TypeKind == TypeKind.TypeParameter) {
              int parameterIndex = targetMethodSymbol.Parameters.IndexOf(i => i.Type.IsTypeParameterExists(typeArgument));
              if (parameterIndex == -1) {
                Contract.Assert(targetMethodSymbol.ReturnType != null && targetMethodSymbol.ReturnType.IsTypeParameterExists(typeArgument));
                parameterIndex = kReturnParameterIndex;
              }
              targetTypeParameters.Add(new TypeParameterPlaceholder {
                Symbol = typeArgument,
                ParameterIndex = parameterIndex,
              });
            }
          }

          int j = 0;
          var originalTypeParameters = new List<TypeParameterPlaceholder>();
          foreach (var originalTypeArgument in originalDefinition.TypeArguments) {
            Contract.Assert(originalTypeArgument.TypeKind == TypeKind.TypeParameter);
            int parameterIndex = originalDefinition.Parameters.IndexOf(i => i.Type.IsTypeParameterExists(originalTypeArgument));
            if (parameterIndex != -1) {
              originalTypeParameters.Add(new TypeParameterPlaceholder {
                Symbol = originalTypeArgument,
                ParameterIndex = parameterIndex,
              });
            } else {
              if (originalDefinition.ReturnType != null && originalDefinition.ReturnType.IsTypeParameterExists(originalTypeArgument)) {
                originalTypeParameters.Add(new TypeParameterPlaceholder {
                  Symbol = originalTypeArgument,
                  ParameterIndex = kReturnParameterIndex,
                });
              } else {
                var typeArgument = symbol.TypeArguments[j];
                Contract.Assert(typeArgument.TypeKind != TypeKind.TypeParameter);
                originalTypeParameters.Add(new TypeParameterPlaceholder {
                  Symbol = typeArgument,
                  ParameterIndex = -1,
                });
              }
            }
            ++j;
          }

          var placeholders = new List<GenericPlaceholder>();
          foreach (var originalTypeParameter in originalTypeParameters) {
            int parameterIndex = originalTypeParameter.ParameterIndex;
            if (parameterIndex != -1) {
              int index = targetTypeParameters.FindIndex(i => i.ParameterIndex == parameterIndex);
              if (index != -1) {
                placeholders.Add(new GenericPlaceholder(originalTypeParameter.Symbol, index));
              } else {
                ITypeSymbol parameterType;
                if (parameterIndex == kReturnParameterIndex) {
                  Contract.Assert(targetMethodSymbol.ReturnType != null);
                  parameterType = targetMethodSymbol.ReturnType;
                } else {
                  var parameter = targetMethodSymbol.Parameters[parameterIndex];
                  parameterType = parameter.Type;
                }
                placeholders.Add(new GenericPlaceholder(parameterType));
              }
            } else {
              placeholders.Add(new GenericPlaceholder(originalTypeParameter.Symbol));
            }
          }

          if (GenericPlaceholder.IsEnable(placeholders)) {
            if (placeholders.TrueForAll(i => !i.IsTypeParameter)) {
              if (placeholders.Count <= 3 && symbol.Parameters.Length == 1) {
                string bindMethodName = LuaIdentifierNameSyntax.DelegateBind.ValueText + placeholders.Count;
                var invocationExpression = new LuaInvocationExpressionSyntax(bindMethodName, nameExpression);
                invocationExpression.AddArguments(placeholders.Select(i => i.Build(this)));
                nameExpression = invocationExpression;
                return;
              }
            } else if (symbol.Parameters.Length == 2) {
              switch (placeholders.Count)
              {
                case 2 when placeholders[0].TypeParameterIndex == 2 && placeholders[1].TypeParameterIndex == 1:
                {
                  string bindMethodName = LuaIdentifierNameSyntax.DelegateBind.ValueText + "2_1";
                  nameExpression = new LuaInvocationExpressionSyntax(bindMethodName, nameExpression);
                  return;
                }
                case 1 when placeholders.First().TypeParameterIndex == 2:
                {
                  string bindMethodName = LuaIdentifierNameSyntax.DelegateBind.ValueText + "0_2";
                  nameExpression = new LuaInvocationExpressionSyntax(bindMethodName, nameExpression);
                  return;
                }
              }
            }

            var invocation = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.DelegateBind, nameExpression, symbol.Parameters.Length.ToString(CultureInfo.InvariantCulture));
            invocation.AddArguments(placeholders.Select(i => i.Build(this)));
            nameExpression = invocation;
          }
        }
      }
    }

    private LuaExpressionSyntax BuildDelegateNameExpression(IMethodSymbol symbol, LuaExpressionSyntax target, LuaExpressionSyntax name, CSharpSyntaxNode node) {
      var nameExpression = symbol.IsStatic
        ? name
        : new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.DelegateMake, target, name);
      CheckDelegateBind(symbol, node, ref nameExpression);
      return CloneStructParameters(symbol, nameExpression);
    }

    private LuaExpressionSyntax BuildDelegateNameExpression(IMethodSymbol symbol, LuaExpressionSyntax name, CSharpSyntaxNode node) {
      return BuildDelegateNameExpression(symbol, LuaIdentifierNameSyntax.This, name, node);
    }

    // The methods of a type are locals of the chunk it is written in, which the types nested in it see. A method of a nested
    // type, or of a type between, that has the name of the outer type's hides that local there, and a call of the outer one
    // (owner.Accepts(unit) in the nested type) ran the nested type's: it is read through a local of another name.
    private LuaIdentifierNameSyntax GetInternalMethodName(IMethodSymbol symbol, LuaIdentifierNameSyntax methodName) {
      if (symbol.ContainingType.EQ(CurTypeSymbol)) {
        return methodName;
      }
      bool isHidden = false;
      for (var type = CurTypeSymbol; type != null && !type.EQ(symbol.ContainingType); type = type.ContainingType) {
        if (type.GetMembers().Any(i => i is IMethodSymbol && GetMemberName(i).TextOfName() == methodName.TextOfName())) {
          isHidden = true;
        }
      }
      if (!isHidden) {
        return methodName;
      }
      var outer = typeDeclarations_.FirstOrDefault(i => i.TypeSymbol.EQ(symbol.ContainingType));
      return outer == null ? methodName : outer.TypeDeclaration.GetOuterAlias(methodName);
    }

    private LuaExpressionSyntax GetMethodNameExpression(IMethodSymbol symbol, NameSyntax node, bool isFromIdentifier) {
      LuaIdentifierNameSyntax methodName = GetMemberName(symbol);
      if (symbol.IsStatic) {
        if (CheckUsingStaticNameSyntax(symbol, node, methodName, out var outExpression)) {
          if (symbol.IsPrivate()) {
            generator_.AddForcePublicSymbol(symbol);
          }
          if (IsParentDelegateName(node)) {
            return BuildDelegateNameExpression(symbol, outExpression, node);
          }
          return outExpression;
        }
        if (IsInternalMember(symbol)) {
          methodName = GetInternalMethodName(symbol, methodName);
          if (IsParentDelegateName(node)) {
            return BuildDelegateNameExpression(symbol, methodName, node);
          }
          return new LuaInternalMethodExpressionSyntax(methodName);
        }
        if (CurTypeSymbol.IsContainsInternalSymbol(symbol) && IsMoreThanLocalVariables(symbol)) {
          return LuaIdentifierNameSyntax.MoreManyLocalVarTempTable.MemberAccess(methodName);
        }

        if (isFromIdentifier && IsMaxUpValues(symbol, out bool isNeedImport)) {
          var name = LuaIdentifierNameSyntax.MoreManyLocalVarTempTable.MemberAccess(methodName);
          if (isNeedImport) {
            CurType.AddMaxUpvalue(name, methodName);
          }
          return name;
        }

        return methodName;
      }

      if (IsInternalMember(symbol)) {
        methodName = GetInternalMethodName(symbol, methodName);
        if (IsParentDelegateName(node)) {
          return BuildDelegateNameExpression(symbol, methodName, node);
        }

        return new LuaInternalMethodExpressionSyntax(methodName);
      }

      if (IsInternalNode(node)) {
        if (IsParentDelegateName(node)) {
          return BuildDelegateNameExpression(symbol, LuaIdentifierNameSyntax.This.MemberAccess(methodName), node);
        }
        return LuaIdentifierNameSyntax.This.MemberAccess(methodName, true);
      }

      if (symbol.IsPrivate() && !CurTypeSymbol.IsContainsInternalSymbol(symbol)) {
        generator_.AddForcePublicSymbol(symbol);
      }
      return methodName;
    }

    private LuaExpressionSyntax GetFieldNameExpression(IFieldSymbol symbol, IdentifierNameSyntax node) {
      if (symbol.IsStatic) {
        if (symbol.HasConstantValue) {
          if (symbol.Type.SpecialType == SpecialType.System_String) {
            if (((string)symbol.ConstantValue).Length <= kStringConstInlineCount) {
              return GetConstLiteralExpression(symbol);
            }
          } else {
            return GetConstLiteralExpression(symbol);
          }
        }
        return BuildStaticFieldName(symbol, symbol.IsReadOnly, node);
      }

      if (IsInternalNode(node)) {
        return LuaIdentifierNameSyntax.This.MemberAccess(GetMemberName(symbol));
      }

      return GetMemberName(symbol);
    }

    public override LuaSyntaxNode VisitIdentifierName(IdentifierNameSyntax node) {
      LuaIdentifierNameSyntax GetSampleName(ISymbol nodeSymbol) {
        LuaIdentifierNameSyntax nameIdentifier = nodeSymbol.Name;
        CheckLocalSymbolName(nodeSymbol, ref nameIdentifier);
        return nameIdentifier;
      }

      SymbolInfo symbolInfo = semanticModel_.GetSymbolInfo(node);
      ISymbol symbol = symbolInfo.Symbol;
      if (symbol == null) {  // dynamic
        return (LuaIdentifierNameSyntax)node.Identifier.ValueText;
      }

      LuaExpressionSyntax identifier;
      switch (symbol.Kind) {
        case SymbolKind.Local: {
          var localSymbol = (ILocalSymbol)symbol;
          if (refElementLocals_.TryGetValue(localSymbol, out var element)) {
            identifier = element.GetClone();
            CheckValueTypeClone(localSymbol.Type, node, ref identifier);
            break;
          }
          if (localSymbol.IsConst) {
            if (localSymbol.Type.SpecialType == SpecialType.System_String) {
              if (((string)localSymbol.ConstantValue).Length <= kStringConstInlineCount || inlinedConstLocals_.Contains(localSymbol)) {
                return GetConstLiteralExpression(localSymbol);
              }
            } else {
              return GetConstLiteralExpression(localSymbol);
            }
          }

          identifier = GetSampleName(symbol);
          CheckValueTypeClone(localSymbol.Type, node, ref identifier);
          break;
        }
        case SymbolKind.Parameter: {
          var parameterSymbol = (IParameterSymbol)symbol;
          if (parameterSymbol.OriginalDefinition.DeclaringSyntaxReferences.Any(r => r.GetSyntax().Parent?.Parent is TypeDeclarationSyntax)
              && SymbolEqualityComparer.Default.Equals(parameterSymbol.ContainingSymbol?.ContainingType, CurTypeSymbol)
              && !IsInsidePrimaryConstructor(node)) {
            LuaIdentifierNameSyntax name = GetSampleName(symbol);
            name = CurTypeSymbol.IsRecord
              ? GetRecordParameterField(CurTypeSymbol, parameterSymbol.Name, name)
              : GetPrimaryParameterField(CurTypeSymbol, parameterSymbol.Name, name);
            identifier = LuaIdentifierNameSyntax.This.MemberAccess(name);
          } else {
            identifier = GetSampleName(symbol);
          }
          CheckValueTypeClone(parameterSymbol.Type, node, ref identifier);
          break;
        }
        case SymbolKind.RangeVariable: {
          identifier = GetRangeIdentifierName(node);
          break;
        }
        case SymbolKind.TypeParameter:
        case SymbolKind.Label: {
          identifier = symbol.Name;
          break;
        }
        case SymbolKind.NamedType: {
          identifier = GetTypeName(symbol);
          break;
        }
        case SymbolKind.Field: {
          var fieldSymbol = (IFieldSymbol)symbol;
          var codeTemplate = generator_.GetCodeTemplateFromAttribute(fieldSymbol);
          if (codeTemplate != null) {
            identifier = BuildCodeTemplateExpression(codeTemplate, fieldSymbol.IsStatic ? null : LuaIdentifierNameSyntax.This);
            break;
          }

          identifier = GetFieldNameExpression(fieldSymbol, node);
          CheckValueTypeClone(fieldSymbol.Type, node, ref identifier);
          break;
        }
        case SymbolKind.Method: {
          var methodSymbol = (IMethodSymbol)symbol;
          identifier = methodSymbol.MethodKind == MethodKind.LocalFunction
            ? GetLocalMethodName(methodSymbol, node)
            : GetMethodNameExpression(methodSymbol, node, true);
          break;
        }
        case SymbolKind.Property: {
          var propertyField = (IPropertySymbol)symbol;
          identifier = VisitPropertyOrEventIdentifierName(node, propertyField, true, out bool isField);
          if (identifier is LuaPropertyTemplateExpressionSyntax propertyTemplate && !IsMemberNameOfAccess(node)) {
            // Written with no receiver, the template's {this} is the instance itself.
            identifier = BuildFieldOrPropertyMemberAccessExpression(GetPropertyTemplateReceiver(propertyField), propertyTemplate, propertyField.IsStatic);
          }
          if (isField) {
            CheckValueTypeClone(propertyField.Type, node, ref identifier, true);
          }
          break;
        }
        case SymbolKind.Event: {
          identifier = VisitPropertyOrEventIdentifierName(node, symbol, false, out _);
          break;
        }
        case SymbolKind.Discard: {
          identifier = LuaIdentifierNameSyntax.Placeholder;
          break;
        }
        default: {
          throw new NotSupportedException();
        }
      }

      return identifier;
    }

    public override LuaSyntaxNode VisitQualifiedName(QualifiedNameSyntax node) {
      return node.Right.Accept(this);
    }

    private void FillInvocationArgument(List<LuaExpressionSyntax> arguments, ArgumentSyntax node, ImmutableArray<IParameterSymbol> parameters, List<RefOrOutArgument> refOrOutArguments, WrittenOrderArguments writtenOrder = null) {
      var expression = node.Expression.AcceptExpression(this);
      Contract.Assert(expression != null);
      if (node.RefKindKeyword.IsKind(SyntaxKind.RefKeyword)) {
        refOrOutArguments.Add(new RefOrOutArgument(expression));
      } else if (node.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)) {
        refOrOutArguments.Add(new RefOrOutArgument(expression, node));
        expression = LuaIdentifierNameSyntax.Nil;
      } else {
        CheckConversion(node.Expression, ref expression);
      }
      if (writtenOrder != null && !node.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && !IsSteadyArgument(node.Expression, node.Parent)) {
        expression = writtenOrder.Hold(GetTempIdentifier(), expression);
      }
      if (node.NameColon != null) {
        string name = node.NameColon.Name.Identifier.ValueText;
        int index = parameters.IndexOf(i => i.Name == name);
        if (index == -1) {
          throw new InvalidOperationException();
        }
        arguments.AddAt(index, expression);
      } else {
        arguments.Add(expression);
      }
    }

    /// <param name="writtenOrder">
    /// Where the caller can run arguments ahead of the call (see <see cref="WrittenOrderArguments"/>): when the arguments
    /// must be run in the order written, those that can do something are given temps there and the list holds the temps.
    /// </param>
    private List<LuaExpressionSyntax> BuildArgumentList(ISymbol symbol, ImmutableArray<IParameterSymbol> parameters, BaseArgumentListSyntax node, List<RefOrOutArgument> refOrOutArguments = null, WrittenOrderArguments writtenOrder = null) {
      Contract.Assert(node != null);
      if (writtenOrder != null && !IsRunOutOfWrittenOrder(node.Arguments, parameters)) {
        writtenOrder = null;
      }
      List<LuaExpressionSyntax> arguments = new List<LuaExpressionSyntax>();
      List<int> refOrOutOrdinals = null;
      for (int i = 0; i < node.Arguments.Count; ++i) {
        var argument = node.Arguments[i];
        int refOrOutCount = refOrOutArguments?.Count ?? 0;
        FillInvocationArgument(arguments, argument, parameters, refOrOutArguments, writtenOrder);
        if (refOrOutArguments != null && refOrOutArguments.Count > refOrOutCount) {
          (refOrOutOrdinals ??= new List<int>()).Add(GetArgumentOrdinal(argument, i, parameters));
        }
      }
      // The Lua function gives the values of its ref and out parameters back in the order of the parameters, whatever
      // order the call names them in.
      if (refOrOutOrdinals is { Count: > 1 }) {
        int start = refOrOutArguments.Count - refOrOutOrdinals.Count;
        var sorted = refOrOutArguments.Skip(start).Zip(refOrOutOrdinals, (argument, ordinal) => (argument, ordinal)).OrderBy(i => i.ordinal).Select(i => i.argument).ToList();
        refOrOutArguments.RemoveRange(start, sorted.Count);
        refOrOutArguments.AddRange(sorted);
      }
      CheckTextArguments(symbol, node, arguments);
      CheckInvocationDefaultArguments(symbol, parameters, arguments, node);
      return arguments;
    }

    /// <summary>
    /// The arguments of one call that C# runs in the order written while the Lua call takes them in the order of the
    /// parameters: each is run into a temp, in the order written, by a function that makes the call, as in
    /// (function (default, extern) return F(extern, default) end)(Next("b"), Next("a")). Being a call itself, the function
    /// keeps its place in any expression (a condition, an operand of and, a lambda's body, a field's initializer).
    /// </summary>
    private sealed class WrittenOrderArguments {
      public readonly List<LuaIdentifierNameSyntax> Temps = new();
      public readonly List<LuaExpressionSyntax> Values = new();

      public bool IsEmpty => Temps.Count == 0;

      public LuaIdentifierNameSyntax Hold(LuaIdentifierNameSyntax temp, LuaExpressionSyntax value) {
        Temps.Add(temp);
        Values.Add(value);
        return temp;
      }

      // What stands before the dot is run before the arguments.
      public LuaIdentifierNameSyntax HoldFirst(LuaIdentifierNameSyntax temp, LuaExpressionSyntax value) {
        Temps.Insert(0, temp);
        Values.Insert(0, value);
        return temp;
      }

      public LuaExpressionSyntax Wrap(LuaExpressionSyntax call) {
        if (IsEmpty) {
          return call;
        }
        var function = new LuaFunctionExpressionSyntax();
        function.AddParameters(Temps);
        function.AddStatement(new LuaReturnStatementSyntax(call));
        return new LuaInvocationExpressionSyntax(new LuaParenthesizedExpressionSyntax(function), Values);
      }
    }

    // The parameter an argument is given to: the one it names, else the one at its place (the params one past the end).
    private static int GetArgumentOrdinal(ArgumentSyntax argument, int position, ImmutableArray<IParameterSymbol> parameters) {
      if (argument.NameColon != null) {
        string name = argument.NameColon.Name.Identifier.ValueText;
        return parameters.IndexOf(i => i.Name == name);
      }
      return Math.Min(position, parameters.Length - 1);
    }

    /// <summary>
    /// Whether named arguments are written out of the order of their parameters and two or more of them can do something
    /// or be changed by another, so that the Lua, which runs them in the order of the parameters, would differ. A constant,
    /// a literal, this, a lambda, and a local or parameter that no argument of the call and no lambda or local function
    /// writes, cannot; with no more than one other argument the call is written as it always was.
    /// </summary>
    private bool IsRunOutOfWrittenOrder(SeparatedSyntaxList<ArgumentSyntax> arguments, ImmutableArray<IParameterSymbol> parameters) {
      if (parameters.IsEmpty || !arguments.Any(i => i.NameColon != null)) {
        return false;
      }
      int last = -1;
      bool isInOrder = true;
      for (int i = 0; i < arguments.Count; ++i) {
        int ordinal = GetArgumentOrdinal(arguments[i], i, parameters);
        if (ordinal < last) {
          isInOrder = false;
          break;
        }
        last = ordinal;
      }
      if (isInOrder) {
        return false;
      }
      return arguments.Count(i => !i.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && !IsSteadyArgument(i.Expression, i.Parent)) > 1;
    }

    /// <summary>
    /// Whether <paramref name="expression"/>, an argument of <paramref name="argumentList"/>, gives the same value whether
    /// it is run before or after the call's other arguments, and does nothing itself.
    /// </summary>
    private bool IsSteadyArgument(ExpressionSyntax expression, SyntaxNode argumentList) {
      expression = WithoutParentheses(expression);
      if (semanticModel_.GetConstantValue(expression).HasValue) {
        return true;
      }
      switch (expression) {
        case LiteralExpressionSyntax:
        case DefaultExpressionSyntax:
        case TypeOfExpressionSyntax:
        case ThisExpressionSyntax:
        case BaseExpressionSyntax:
        case AnonymousFunctionExpressionSyntax:
          return true;
        case IdentifierNameSyntax name: {
          var symbol = semanticModel_.GetSymbolInfo(name).Symbol;
          bool isPlain = symbol is ILocalSymbol { IsRef: false } or IParameterSymbol { RefKind: RefKind.None };
          if (!isPlain) {
            return false;
          }
          var member = argumentList.Ancestors().FirstOrDefault(i => i is MemberDeclarationSyntax and not GlobalStatementSyntax) ?? argumentList.SyntaxTree.GetRoot();
          var functions = member.DescendantNodes().Where(i => i is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
          return !IsWrittenIn(argumentList, symbol) && !functions.Any(i => IsWrittenIn(i, symbol));
        }
        default:
          return false;
      }
    }

    private static ExpressionSyntax WithoutParentheses(ExpressionSyntax expression) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      return expression;
    }

    // Whether something within node assigns symbol, steps it (++, --) or passes it by ref or out.
    private bool IsWrittenIn(SyntaxNode node, ISymbol symbol) {
      bool IsSymbol(ExpressionSyntax expression) => SymbolEqualityComparer.Default.Equals(semanticModel_.GetSymbolInfo(WithoutParentheses(expression)).Symbol, symbol);
      foreach (var descendant in node.DescendantNodes()) {
        switch (descendant) {
          case AssignmentExpressionSyntax assignment when IsSymbol(assignment.Left):
          case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } prefix when IsSymbol(prefix.Operand):
          case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } postfix when IsSymbol(postfix.Operand):
          case ArgumentSyntax argument when argument.RefKindKeyword.IsOutOrRef() && IsSymbol(argument.Expression):
            return true;
        }
      }
      return false;
    }

    // A call written as a function called in place starts with a bracket, which Lua would read as a call of what ends the
    // statement before it.
    private LuaExpressionSyntax WrapInWrittenOrder(WrittenOrderArguments writtenOrder, LuaExpressionSyntax call, ExpressionSyntax node) {
      if (writtenOrder == null || writtenOrder.IsEmpty) {
        return call;
      }
      CheckPrevIsInvokeStatement(node);
      return writtenOrder.Wrap(call);
    }

    // An argument run ahead of the call needs what stands before the call's dot run ahead of it too, when that can do
    // something or be changed by the argument.
    private bool IsSteadyReceiver(ExpressionSyntax receiver, SyntaxNode argumentList) {
      var symbol = semanticModel_.GetSymbolInfo(receiver).Symbol;
      return symbol is ITypeSymbol or INamespaceSymbol || IsSteadyArgument(receiver, argumentList);
    }

    // A char or an enum given as an object to a method that writes it as text: in Lua both are numbers, and an object keeps
    // no type, so it goes in the core's box, whose ToString writes it as .NET does.
    private void CheckTextArguments(ISymbol symbol, BaseArgumentListSyntax node, List<LuaExpressionSyntax> arguments) {
      if (symbol?.ContainingType is not { } type || arguments.Count != node.Arguments.Count) {
        return;
      }
      string typeName = type.ToDisplayString();
      if (typeName is not ("string" or "System.Console" or "System.Text.StringBuilder")) {
        return;
      }

      for (int i = 0; i < arguments.Count; ++i) {
        var expression = node.Arguments[i].Expression;
        var typeInfo = semanticModel_.GetTypeInfo(expression);
        ITypeSymbol valueType = null;
        if (expression is CastExpressionSyntax cast && IsBoxType(typeInfo.Type)) {
          valueType = semanticModel_.GetTypeInfo(cast.Expression).Type;
        } else if (typeInfo.ConvertedType?.SpecialType == SpecialType.System_Object) {
          valueType = typeInfo.Type;
        }
        if (valueType == null) {
          continue;
        }
        if (valueType.IsNullableType(out var nullableElement)) {
          valueType = nullableElement;
        }
        if (valueType.SpecialType == SpecialType.System_Char) {
          arguments[i] = LuaIdentifierNameSyntax.System.MemberAccess("charText").Invocation(arguments[i]);
        } else if (valueType.IsEnumType(out var enumType, out _)) {
          AddExportEnum(enumType);
          arguments[i] = LuaIdentifierNameSyntax.System.MemberAccess("enumText").Invocation(arguments[i], GetTypeShortName(enumType));
        }
      }
    }

    private LuaArgumentListSyntax BuildArgumentList(SeparatedSyntaxList<ArgumentSyntax> arguments) {
      var argumentList = new LuaArgumentListSyntax();
      foreach (var argument in arguments) {
        var newNode = argument.AcceptExpression(this);
        argumentList.Arguments.Add(newNode);
      }
      return argumentList;
    }

    public override LuaSyntaxNode VisitArgumentList(ArgumentListSyntax node) {
      return BuildArgumentList(node.Arguments);
    }

    public override LuaSyntaxNode VisitArgument(ArgumentSyntax node) {
      Contract.Assert(node.NameColon == null);
      return node.Expression.AcceptExpression(this);
    }

    // x / -1 and x % -1 with the -1 written (a constant), of an int or a long: .NET throws OverflowException for the least value,
    // which a divisor held in a variable does too, but a check in every division is dear; the constant costs none, as the call is
    // cheaper than System.div's.
    private LuaIdentifierNameSyntax GetByMinusOneFunction(ITypeSymbol type, ExpressionSyntax dividend, ExpressionSyntax divisor, bool isModulo) {
      if (semanticModel_.GetTypeInfo(dividend).Type is not { } dividendType || dividendType.IsNullableType()) {
        return null;
      }
      var value = semanticModel_.GetConstantValue(divisor).Value;
      if (!((value is int i && i == -1) || (value is long l && l == -1L))) {
        return null;
      }
      return type.SpecialType switch {
        SpecialType.System_Int32 => isModulo ? "System.modMinusOne32" : "System.divMinusOne32",
        SpecialType.System_Int64 => isModulo ? "System.modMinusOne64" : "System.divMinusOne64",
        _ => null,
      };
    }

    private bool IsExtremelyZero(LiteralExpressionSyntax node, string value) {
      object v = semanticModel_.GetConstantValue(node).Value;
      var isFloatZero = (v is float and 0 or double and 0);
      return isFloatZero && value.Length > 5;
    }

    private LuaExpressionSyntax InternalVisitLiteralExpression(LiteralExpressionSyntax node) {
      switch (node.Kind()) {
        case SyntaxKind.NumericLiteralExpression: {
          bool hasTransform = false;
          string value = node.Token.Text;
          value = value.Replace("_", "");
          if (value.StartsWith("0b", StringComparison.Ordinal) || value.StartsWith("0B", StringComparison.Ordinal)) {
            value = node.Token.ValueText;
            hasTransform = true;
          } else {
            int len = value.Length;
            int removeCount = 0;
            bool isFloatSuffix = false;
            switch (value[len - 1]) {
              case 'f':
              case 'F':
              case 'd':
              case 'D': {
                if (!value.StartsWith("0x", StringComparison.Ordinal) && !value.StartsWith("0X", StringComparison.Ordinal)) {
                  if (IsExtremelyZero(node, value)) {
                    value = LuaNumberLiteralExpressionSyntax.ZeroFloat.Text;
                    hasTransform = true;
                  } else {
                    removeCount = 1;
                    isFloatSuffix = true;
                  }
                }
                break;
              }
              case 'L':
              case 'l': {
                removeCount = 1;
                if (len > 2) {
                  if (value[len - 2] == 'U' || value[len - 2] == 'u') {
                    removeCount = 2;
                  }
                }
                break;
              }
              case 'u':
              case 'U':
              case 'm':
              case 'M': {
                removeCount = 1;
                break;
              }
            }
            if (removeCount > 0) {
              value = value.Remove(len - removeCount);
              if (isFloatSuffix) {
                value = LuaNumberLiteralExpressionSyntax.WithPoint(value);
              }
            }
          }
          if (hasTransform) {
            return new LuaConstLiteralExpression(value, node.Token.Text);
          }

          return new LuaIdentifierLiteralExpressionSyntax(value);
        }
        case SyntaxKind.StringLiteralExpression: {
          return BuildStringLiteralTokenExpression(node.Token);
        }
        case SyntaxKind.Utf8StringLiteralExpression: {
          return BuildUtf8StringLiteralExpression(node);
        }
        case SyntaxKind.CharacterLiteralExpression: {
          return new LuaCharacterLiteralExpression((char)node.Token.Value);
        }
        case SyntaxKind.NullLiteralExpression: {
          return LuaIdentifierLiteralExpressionSyntax.Nil;
        }
        case SyntaxKind.DefaultLiteralExpression: {
          var type = semanticModel_.GetTypeInfo(node).Type;
          return GetDefaultValueExpression(type);
        }
        default: {
          return new LuaIdentifierLiteralExpressionSyntax(node.Token.ValueText);
        }
      }
    }

    public override LuaSyntaxNode VisitLiteralExpression(LiteralExpressionSyntax node) {
      return InternalVisitLiteralExpression(node);
    }

    public override LuaSyntaxNode VisitLocalDeclarationStatement(LocalDeclarationStatementSyntax node) {
      var declaration = node.Declaration.Accept<LuaVariableDeclarationSyntax>(this);
      if (node.UsingKeyword.IsKeyword()) {
        var block = CurBlock;
        block.UsingDeclarations ??= new List<int>();
        block.UsingDeclarations.Add(block.Statements.Count);
      }
      return new LuaLocalDeclarationStatementSyntax(declaration);
    }

    // A struct declared with no value is nil in Lua until given one, so it gets its default unless the first statement of
    // its block that names it gives it a whole value (p = ...): a field set first (p.X = 1), a use in a nested block and
    // a use in another switch section need the default.
    private bool IsValueTypeVariableDeclarationWithoutAssignment(VariableDeclaratorSyntax variable) {
      var symbol = semanticModel_.GetDeclaredSymbol(variable);
      var declaration = (StatementSyntax)variable.Parent.Parent;
      SyntaxList<StatementSyntax> statements;
      switch (declaration.Parent) {
        case BlockSyntax block:
          statements = block.Statements;
          break;
        case SwitchSectionSyntax section:
          if (((SwitchStatementSyntax)section.Parent).Sections.Any(i => i != section && IsNaming(i, symbol))) {
            return true;
          }
          statements = section.Statements;
          break;
        default:
          return true;
      }

      foreach (var statement in statements.Skip(statements.IndexOf(declaration) + 1)) {
        if (statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Left: IdentifierNameSyntax name } assignment }
          && assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) && symbol.EQ(semanticModel_.GetSymbolInfo(name).Symbol)) {
          return false;
        }
        if (IsNaming(statement, symbol)) {
          return true;
        }
      }
      return false;
    }

    private bool IsNaming(SyntaxNode node, ISymbol symbol) {
      return node.DescendantNodes().OfType<IdentifierNameSyntax>()
        .Any(i => i.Identifier.ValueText == symbol.Name && symbol.EQ(semanticModel_.GetSymbolInfo(i).Symbol));
    }

    public override LuaSyntaxNode VisitVariableDeclaration(VariableDeclarationSyntax node) {
      ITypeSymbol typeSymbol = null;
      var variableListDeclaration = new LuaVariableListDeclarationSyntax();
      foreach (var variable in node.Variables) {
        bool isRefIgnore = false;
        if (variable.Initializer != null && variable.Initializer.Value.IsKind(SyntaxKind.RefExpression)) {
          var value = (RefExpressionSyntax)variable.Initializer.Value;
          var refExpression = value.AcceptExpression(this);
          if (value.Expression.IsKind(SyntaxKind.InvocationExpression)) {
            var invocationExpression = (LuaInvocationExpressionSyntax)refExpression;
            AddRefInvocationVariableMapping((InvocationExpressionSyntax)value.Expression, invocationExpression, variable);
          } else if (value.Expression.IsKind(SyntaxKind.ElementAccessExpression) && refExpression is LuaPropertyAdapterExpressionSyntax element) {
            AddRefElementLocal(element, variable);
            isRefIgnore = true;
          } else if (semanticModel_.GetSymbolInfo(value.Expression).Symbol is ILocalSymbol other && refElementLocals_.TryGetValue(other, out var otherElement)) {
            refElementLocals_.Add(semanticModel_.GetDeclaredSymbol(variable), otherElement);
            isRefIgnore = true;
          } else {
            AddLocalVariableMapping(new LuaSymbolNameSyntax(refExpression), variable);
            isRefIgnore = true;
          }
        }

        if (!isRefIgnore) {
          bool isConst = false;
          if (node.Parent is LocalDeclarationStatementSyntax {IsConst: true}) {
            isConst = true;
            // A string too long to be written where it is read is read by its name, so it is declared.
            if (semanticModel_.GetDeclaredSymbol(variable) is ILocalSymbol { ConstantValue: string str } && str.Length > kStringConstInlineCount) {
              isConst = false;
            }
          }
          if (!isConst) {
            var variableDeclarator = variable.Accept<LuaVariableDeclaratorSyntax>(this);
            LuaExpressionSyntax defaultValue = null;
            if (variableDeclarator.Initializer == null) {
              typeSymbol ??= semanticModel_.GetTypeInfo(node.Type).Type;
              if (typeSymbol.IsCustomValueType() && IsValueTypeVariableDeclarationWithoutAssignment(variable)) {
                defaultValue = BuildDefaultValue(GetTypeName(typeSymbol));
              }
            }
            // Captured by a local function defined above it, or used in another switch section: declared at the head of
            // the block, with its default there, and assigned here.
            if (movedLocalVariables_.Count > 0 && movedLocalVariables_.TryGetValue(semanticModel_.GetDeclaredSymbol(variable), out var headBlock)) {
              if (defaultValue != null) {
                headBlock.AddHeadVariable(variableDeclarator.Identifier, defaultValue);
                continue;
              }
              headBlock.AddHeadVariable(variableDeclarator.Identifier);
              if (variableDeclarator.Initializer == null) {
                continue;
              }
              variableDeclarator.IsLocalDeclaration = false;
            } else if (defaultValue != null) {
              variableDeclarator.Initializer = new LuaEqualsValueClauseSyntax(defaultValue);
            }
            variableListDeclaration.Variables.Add(variableDeclarator);
          }
        }
      }

      bool isMultiNil = variableListDeclaration.Variables.Count > 0 && variableListDeclaration.Variables.All(i => i.Initializer == null);
      if (isMultiNil) {
        LuaLocalVariablesSyntax declarationStatement = new LuaLocalVariablesSyntax();
        foreach (var variable in variableListDeclaration.Variables) {
          declarationStatement.Variables.Add(variable.Identifier);
        }
        return declarationStatement;
      }

      return variableListDeclaration;
    }

    public override LuaSyntaxNode VisitVariableDeclarator(VariableDeclaratorSyntax node) {
      LuaIdentifierNameSyntax identifier = node.Identifier.ValueText;
      CheckLocalVariableName(ref identifier, node);
      var variableDeclarator = new LuaVariableDeclaratorSyntax(identifier);
      if (node.Initializer != null) {
        variableDeclarator.Initializer = node.Initializer.Accept<LuaEqualsValueClauseSyntax>(this);
      }
      return variableDeclarator;
    }

    public override LuaSyntaxNode VisitEqualsValueClause(EqualsValueClauseSyntax node) {
      var expression = VisitExpression(node.Value);
      return new LuaEqualsValueClauseSyntax(expression);
    }

    public override LuaSyntaxNode VisitPredefinedType(PredefinedTypeSyntax node) {
      ISymbol symbol = semanticModel_.GetSymbolInfo(node).Symbol;
      return GetTypeShortName(symbol);
    }

    private void WriteStatementOrBlock(StatementSyntax statement, LuaBlockSyntax block) {
      if (statement.IsKind(SyntaxKind.Block)) {
        var blockNode = statement.Accept<LuaBlockSyntax>(this);
        block.Statements.AddRange(blockNode.Statements);
      } else {
        PushBlock(block);
        var statementNode = statement.Accept<LuaStatementSyntax>(this);
        block.Statements.Add(statementNode);
        PopBlock();
      }
    }

#region if else switch

    // A condition of a type with its own operator true is that operator's answer, as C# asks it.
    private LuaExpressionSyntax VisitCondition(ExpressionSyntax condition) {
      var expression = VisitExpression(condition);
      var type = semanticModel_.GetTypeInfo(condition).Type;
      if (type is { SpecialType: not SpecialType.System_Boolean, TypeKind: TypeKind.Class or TypeKind.Struct } && !type.IsNullableType()
        && !semanticModel_.Compilation.ClassifyConversion(type, semanticModel_.Compilation.GetSpecialType(SpecialType.System_Boolean)).IsImplicit) {
        for (var i = type; i != null; i = i.BaseType) {
          if (i.GetMembers("op_True").OfType<IMethodSymbol>().FirstOrDefault() is { } operatorTrue) {
            return GetUserDefinedOperatorExpression(operatorTrue, new Func<LuaExpressionSyntax>[] { () => expression });
          }
        }
      }
      return expression;
    }

    // a && b and a || b of a type with its own &, |, true and false: a when false(a) (true(a) for ||), else a & b (a | b),
    // where b is worked out only then.
    private LuaExpressionSyntax BuildUserDefinedLogicExpression(BinaryExpressionSyntax node, IMethodSymbol bitOperator, bool isAnd) {
      var test = bitOperator.ContainingType.GetMembers(isAnd ? "op_False" : "op_True").OfType<IMethodSymbol>().First();
      var temp = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp, VisitExpression(node.Left)));
      var ifStatement = new LuaIfStatementSyntax(GetUserDefinedOperatorExpression(test, new Func<LuaExpressionSyntax>[] { () => temp }).Not());
      PushBlock(ifStatement.Body);
      var right = VisitExpression(node.Right);
      PopBlock();
      ifStatement.Body.AddStatement(temp.Assignment(GetUserDefinedOperatorExpression(bitOperator, new Func<LuaExpressionSyntax>[] { () => temp, () => right })));
      CurBlock.AddStatement(ifStatement);
      return temp;
    }

    public override LuaSyntaxNode VisitIfStatement(IfStatementSyntax node) {
      var condition = VisitCondition(node.Condition);
      LuaIfStatementSyntax ifStatement = new LuaIfStatementSyntax(condition);
      WriteStatementOrBlock(node.Statement, ifStatement.Body);
      ifStatements_.Push(ifStatement);
      node.Else?.Accept(this);
      ifStatements_.Pop();
      return ifStatement;
    }

    public override LuaSyntaxNode VisitElseClause(ElseClauseSyntax node) {
      if (node.Statement.IsKind(SyntaxKind.IfStatement)) {
        var ifStatement = (IfStatementSyntax)node.Statement;

        LuaBlockSyntax conditionBody = new LuaBlockSyntax();
        PushBlock(conditionBody);
        var condition = VisitExpression(ifStatement.Condition);
        PopBlock();

        if (conditionBody.Statements.Count == 0) {
          var elseIfStatement = new LuaElseIfStatementSyntax(condition);
          WriteStatementOrBlock(ifStatement.Statement, elseIfStatement.Body);
          ifStatements_.Peek().ElseIfStatements.Add(elseIfStatement);
          ifStatement.Else?.Accept(this);
          return elseIfStatement;
        } else {
          var elseClause = new LuaElseClauseSyntax();
          elseClause.Body.Statements.AddRange(conditionBody.Statements);
          var elseIfStatement = new LuaIfStatementSyntax(condition);
          WriteStatementOrBlock(ifStatement.Statement, elseIfStatement.Body);
          elseClause.Body.AddStatement(elseIfStatement);
          ifStatements_.Peek().Else = elseClause;
          ifStatements_.Push(elseIfStatement);
          ifStatement.Else?.Accept(this);
          ifStatements_.Pop();
          return elseClause;
        }
      }

      {
        LuaElseClauseSyntax elseClause = new LuaElseClauseSyntax();
        WriteStatementOrBlock(node.Statement, elseClause.Body);
        ifStatements_.Peek().Else = elseClause;
        return elseClause;
      }
    }

    public override LuaSyntaxNode VisitSwitchStatement(SwitchStatementSyntax node) {
      var switchStatement = new LuaSwitchAdapterStatementSyntax();
      switches_.Push(switchStatement);
      PushBlock(switchStatement.Body);
      var expression = node.Expression.AcceptExpression(this);
      if (expression is LuaIdentifierNameSyntax name) {
        switchStatement.Temp = name;
      } else {
        var temp = GetTempIdentifier();
        switchStatement.Temp = temp;
        switchStatement.Body.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, expression));
      }
      MoveSwitchLocals(node, switchStatement.Body, MoveSwitchLocalFunctions(node, switchStatement.Body));
      switchStatement.Fill(node.Sections.Select(i => i.Accept<LuaStatementSyntax>(this)));
      PopBlock();
      switches_.Pop();
      if (IsContinueOfOuterLoop(node)) {
        // The switch is a repeat block, so a continue inside it left only the switch: the loop body is left after it too.
        var statements = new LuaStatementListSyntax();
        statements.Statements.Add(switchStatement);
        var ifStatement = new LuaIfStatementSyntax(LuaIdentifierNameSyntax.Continue);
        ifStatement.Body.AddStatement(BuildContinueAdapter(node));
        statements.Statements.Add(ifStatement);
        return statements;
      }
      return switchStatement;
    }

    // Whether a continue inside the switch is of a loop around it, not of a loop inside it.
    private static bool IsContinueOfOuterLoop(SwitchStatementSyntax node) {
      var descendants = node.DescendantNodes(i => i is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));
      return descendants.OfType<ContinueStatementSyntax>().Any(i => {
        var loop = i.Ancestors().First(j => j is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax);
        return loop.Span.Contains(node.Span);
      });
    }

    private void FillSwitchSectionStatements(LuaBlockSyntax block, SwitchSectionSyntax node) {
      if (node.Statements.Count == 1 && node.Statements.First().IsKind(SyntaxKind.Block)) {
        var luaBlock = node.Statements.First().Accept<LuaBlockSyntax>(this);
        block.Statements.AddRange(luaBlock.Statements);
      } else {
        PushBlock(block);
        var definitions = MoveLocalFunctionsAboveUse(node.Statements, block);
        var statements = VisitTriviaAndNode(node, node.Statements, true, definitions);
        block.AddStatements(statements);
        PopBlock();
      }
    }

    public override LuaSyntaxNode VisitSwitchSection(SwitchSectionSyntax node) {
      bool isDefault = node.Labels.Any(i => i.Kind() == SyntaxKind.DefaultSwitchLabel);
      if (isDefault) {
        var block = new LuaBlockSyntax();
        FillSwitchSectionStatements(block, node);
        return block;
      }

      var expressions = node.Labels.Select(i => i.AcceptExpression(this));
      var condition = expressions.Aggregate((x, y) => x.Or(y));
      var ifStatement = new LuaIfStatementSyntax(condition);
      FillSwitchSectionStatements(ifStatement.Body, node);
      return ifStatement;
    }

    public override LuaSyntaxNode VisitCaseSwitchLabel(CaseSwitchLabelSyntax node) {
      var left = switches_.Peek().Temp;
      var symbol = semanticModel_.GetSymbolInfo(node.Value).Symbol;
      if (symbol is ITypeSymbol) {
        var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
        return BuildTypePattern(node.Value, left, switchStatement.Expression, null); 
      } else {
        var right = node.Value.AcceptExpression(this);
        return left.EqualsEquals(right);
      }
    }

    private LuaExpressionSyntax BuildSwitchLabelWhenClause(LuaExpressionSyntax expression, WhenClauseSyntax whenClause) {
      if (whenClause != null) {
        var whenExpression = whenClause.AcceptExpression(this);
        if (expression != null) {
          CheckBinaryParenthesized(ref expression);
          CheckBinaryParenthesized(ref whenExpression);
          return expression.And(whenExpression);
        } else {
          return whenExpression;
        }
      }
      return expression;
    }

    private LuaExpressionSyntax BuildDeclarationPattern(DeclarationPatternSyntax declarationPattern, LuaIdentifierNameSyntax left, ExpressionSyntax expressionType, WhenClauseSyntax whenClause) {
      if (!declarationPattern.Designation.IsKind(SyntaxKind.DiscardDesignation)) {
        AddLocalVariableMapping(left, declarationPattern.Designation);
      }

      return BuildTypePattern(declarationPattern.Type, left, expressionType, whenClause);
    }

    private LuaExpressionSyntax BuildTypePattern(ExpressionSyntax typePattern, LuaIdentifierNameSyntax left, ExpressionSyntax expressionType, WhenClauseSyntax whenClause) {
      var isExpression = BuildIsPatternExpression(expressionType, typePattern, left);
      if (isExpression == LuaIdentifierLiteralExpressionSyntax.True) {
        return whenClause != null ? whenClause.AcceptExpression(this) : LuaIdentifierLiteralExpressionSyntax.True;
      }

      return BuildSwitchLabelWhenClause(isExpression, whenClause);
    } 
    
    public override LuaSyntaxNode VisitCasePatternSwitchLabel(CasePatternSwitchLabelSyntax node) {
      var left = switches_.Peek().Temp;
      switch (node.Pattern.Kind()) {
        case SyntaxKind.DeclarationPattern: {
          var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
          var declarationPattern = (DeclarationPatternSyntax)node.Pattern;
          return BuildDeclarationPattern(declarationPattern, left, switchStatement.Expression, node.WhenClause);
        }
        case SyntaxKind.VarPattern: {
          var varPattern = (VarPatternSyntax)node.Pattern;
          AddLocalVariableMapping(left, varPattern.Designation);
          return BuildSwitchLabelWhenClause(null, node.WhenClause);
        }
        case SyntaxKind.RecursivePattern: {
          var recursivePattern = (RecursivePatternSyntax)node.Pattern;
          var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
          if (recursivePattern.Designation != null && !recursivePattern.Designation.IsKind(SyntaxKind.DiscardDesignation)) {
            AddLocalVariableMapping(left, recursivePattern.Designation);
          }
          LuaLocalVariablesSyntax deconstruct = null;
          var expression = BuildRecursivePatternExpression(recursivePattern, left, ref deconstruct, switchStatement.Expression);
          if (deconstruct != null) {
            AddSwitchDeconstruct(deconstruct);
          }
          return BuildSwitchLabelWhenClause(expression, node.WhenClause);
        }
        case SyntaxKind.AndPattern:
        case SyntaxKind.OrPattern: {
          var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
          var expression = BuildPatternExpression(left, node.Pattern, switchStatement.Expression);
          return BuildSwitchLabelWhenClause(expression, node.WhenClause);
        }
        case SyntaxKind.TypePattern: {
          var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
          var typePattern = (TypePatternSyntax)node.Pattern;
          return BuildTypePattern(typePattern.Type, left, switchStatement.Expression, node.WhenClause);
        }
        case SyntaxKind.ConstantPattern: {
          var constantPattern = (ConstantPatternSyntax)node.Pattern;
          if (IsTypeName(constantPattern)) {
            var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
            return BuildTypePattern(constantPattern.Expression, left, switchStatement.Expression, node.WhenClause);
          }
          var patternExpression = node.Pattern.AcceptExpression(this);
          var expression = left.EqualsEquals(patternExpression);
          return BuildSwitchLabelWhenClause(expression, node.WhenClause);
        }
        default: {
          // A relational, not, parenthesized or list pattern, as in an is expression.
          var switchStatement = (SwitchStatementSyntax)FindParent(node, SyntaxKind.SwitchStatement);
          var expression = BuildPatternExpression(left, node.Pattern, switchStatement.Expression);
          return BuildSwitchLabelWhenClause(expression, node.WhenClause);
        }
      }
    }

    public override LuaSyntaxNode VisitWhenClause(WhenClauseSyntax node) {
      return node.Condition.AcceptExpression(this);
    }

    public override LuaSyntaxNode VisitConstantPattern(ConstantPatternSyntax node) {
      return node.Expression.AcceptExpression(this);
    }

    private void FillSwitchPatternSyntax(ref LuaIfStatementSyntax ifStatement, LuaExpressionSyntax condition, WhenClauseSyntax whenClause, LuaIdentifierNameSyntax assignmentLeft, ExpressionSyntax assignmentRight) {
      if (condition == null && whenClause == null) {
        condition = LuaIdentifierLiteralExpressionSyntax.True;
      } else {
        condition = BuildSwitchLabelWhenClause(condition, whenClause);
      }
      if (ifStatement == null) {
        ifStatement = new LuaIfStatementSyntax(condition);
        PushBlock(ifStatement.Body);
        var rightExpression = assignmentRight.AcceptExpression(this);
        PopBlock();
        ifStatement.Body.AddStatement(assignmentLeft.Assignment(rightExpression));
      } else {
        var elseIfStatement = new LuaElseIfStatementSyntax(condition);
        PushBlock(elseIfStatement.Body);
        var rightExpression = assignmentRight.AcceptExpression(this);
        PopBlock();
        elseIfStatement.Body.AddStatement(assignmentLeft.Assignment(rightExpression));
        ifStatement.ElseIfStatements.Add(elseIfStatement);
      }
    }

    // The checks a switch's value passes before its Deconstruct is called: it is not nil, or is of the pattern's type.
    private readonly Dictionary<LuaLocalVariablesSyntax, LuaExpressionSyntax> deconstructChecks_ = new();

    private void CheckSwitchDeconstruct(ref LuaLocalVariablesSyntax deconstruct, LuaIdentifierNameSyntax identifier, ExpressionSyntax type, ExpressionSyntax value, int count) {
      if (deconstruct == null) {
        var typeSymbol = semanticModel_.GetTypeInfo(type).Type;
        var deconstructInvocation = BuildDeconstructExpression(typeSymbol, identifier, type);
        deconstruct = new LuaLocalVariablesSyntax();
        for (int i = 0; i < count; ++i) {
          deconstruct.Variables.Add(GetTempIdentifier());
        }
        deconstruct.Initializer = new LuaEqualsValueClauseListSyntax();
        deconstruct.Initializer.Values.Add(deconstructInvocation);

        var valueType = semanticModel_.GetTypeInfo(value).Type;
        var check = valueType.IsNullableType() ? identifier.NotEquals(LuaIdentifierNameSyntax.Nil) : BuildIsPatternExpression(valueType, type, identifier);
        if (check != LuaIdentifierLiteralExpressionSyntax.True) {
          deconstructChecks_.Add(deconstruct, check);
        }
      }
    }

    // A positional pattern inside another pattern ({ Pair: (5, 6) }): the member is read into a local and deconstructed before
    // the condition, behind the checks on the way to it and its own.
    private LuaLocalVariablesSyntax BuildMemberDeconstruct(RecursivePatternSyntax pattern, LuaExpressionSyntax member, ITypeSymbol inputType, int count) {
      var value = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(value));
      AddBehindPatternChecks(value.Assignment(member));
      var type = pattern.Type != null ? semanticModel_.GetTypeInfo(pattern.Type).Type : inputType;
      var deconstruct = new LuaLocalVariablesSyntax();
      for (int i = 0; i < count; ++i) {
        deconstruct.Variables.Add(GetTempIdentifier());
      }
      deconstruct.Initializer = new LuaEqualsValueClauseListSyntax();
      deconstruct.Initializer.Values.Add(BuildDeconstructExpression(type, value, pattern));
      if (patternChecks_.Count > 0) {
        deconstructChecks_.Add(deconstruct, patternChecks_.Aggregate((x, y) => x.And(y)));
      }
      return deconstruct;
    }

    private void AddSwitchDeconstruct(LuaLocalVariablesSyntax deconstruct) {
      if (!deconstructChecks_.Remove(deconstruct, out var check)) {
        CurBlock.AddStatement(deconstruct);
        return;
      }

      var assignment = new LuaMultipleAssignmentExpressionSyntax();
      assignment.Lefts.AddRange(deconstruct.Variables);
      assignment.Rights.AddRange(deconstruct.Initializer.Values);
      deconstruct.Initializer = null;
      CurBlock.AddStatement(deconstruct);
      var ifStatement = new LuaIfStatementSyntax(check);
      ifStatement.Body.AddStatement(assignment);
      CurBlock.AddStatement(ifStatement);
    }

    public LuaExpressionSyntax BuildPropertyPatternNameExpression(LuaExpressionSyntax governingIdentifier, IdentifierNameSyntax nameIdentifier) {
      var symbol = semanticModel_.GetSymbolInfo(nameIdentifier).Symbol;
      if (symbol.Kind == SymbolKind.Field) {
        var name = GetMemberName(symbol);
        return governingIdentifier.MemberAccess(name);
      } else {
        var propertySymbol = (IPropertySymbol)symbol;
        var codeTemplate = XmlMetaProvider.GetPropertyCodeTemplate(propertySymbol, true);
        if (codeTemplate != null) {
          return InternalBuildCodeTemplateExpression(codeTemplate, null, null, null, governingIdentifier as LuaIdentifierNameSyntax ?? new LuaSymbolNameSyntax(governingIdentifier));
        }

        var name = nameIdentifier.AcceptExpression(this);
        return governingIdentifier.MemberAccess(name, name is LuaPropertyAdapterExpressionSyntax);
      }
    }

    public override LuaSyntaxNode VisitRelationalPattern(RelationalPatternSyntax node) {
      return node.Expression.AcceptExpression(this);
    }

    // The property or positional pattern of an is expression or a not pattern. A positional part reads the value's
    // Deconstruct into locals before the condition, behind the checks a switch makes (not nil, of the pattern's type).
    private LuaExpressionSyntax BuildRecursivePatternExpression(RecursivePatternSyntax recursivePattern, LuaIdentifierNameSyntax governingIdentifier, ExpressionSyntax governingExpression) {
      LuaLocalVariablesSyntax deconstruct = null;
      var condition = BuildRecursivePatternExpression(recursivePattern, governingIdentifier, ref deconstruct, governingExpression);
      if (deconstruct != null) {
        AddSwitchDeconstruct(deconstruct);
      }
      return condition;
    }

    // governingExpression is the C# expression tested, or null for a pattern inside another one (a subpattern), where
    // governingIdentifier is the member read.
    private LuaExpressionSyntax BuildRecursivePatternExpression(RecursivePatternSyntax recursivePattern, LuaExpressionSyntax governingIdentifier, ref LuaLocalVariablesSyntax deconstruct, ExpressionSyntax governingExpression) {
      var inputType = governingExpression != null ? semanticModel_.GetTypeInfo(governingExpression).Type : GetPatternInputType(recursivePattern);
      var subpatterns = recursivePattern.PropertyPatternClause?.Subpatterns ?? recursivePattern.PositionalPatternClause.Subpatterns;
      var subpatternExpressions = new List<LuaExpressionSyntax>();
      bool mayBeNil = governingIdentifier != null && (inputType is not { IsValueType: true } || inputType.IsNullableType());
      var isExpression = recursivePattern.Type != null ? BuildIsPatternExpression(inputType, recursivePattern.Type, governingIdentifier) : null;
      var check = isExpression != null && isExpression != LuaIdentifierLiteralExpressionSyntax.True
        ? isExpression
        : mayBeNil ? governingIdentifier.NotEquals(LuaIdentifierNameSyntax.Nil) : null;
      if (check != null) {
        patternChecks_.Add(check);
      }
      int subpatternIndex = 0;
      foreach (var subpattern in subpatterns) {
        LuaExpressionSyntax expression = null;
        // In a positional pattern a name only labels its position: (A: 1, B: 2).
        if (subpattern.NameColon != null && recursivePattern.PositionalPatternClause == null) {
          LuaExpressionSyntax left;
          if (governingIdentifier != null) {
            left = BuildPropertyPatternNameExpression(governingIdentifier, subpattern.NameColon.Name);
          } else {
            var fieldSymbol = (IFieldSymbol)semanticModel_.GetSymbolInfo(subpattern.NameColon.Name).Symbol;
            Contract.Assert(fieldSymbol.ContainingType.IsTupleType);
            left = deconstruct.Variables[subpatternIndex];
          }
          expression = BuildSubpatternExpression(left, subpattern.Pattern);
        } else if (subpattern.ExpressionColon != null && recursivePattern.PositionalPatternClause == null) {
          // { A.B: p } is { A: { B: p } }: each member read on the way is checked not to be nil first.
          var checks = new List<LuaExpressionSyntax>();
          var left = BuildExtendedPropertyPatternMember(governingIdentifier, subpattern.ExpressionColon.Expression, checks);
          patternChecks_.AddRange(checks);
          var memberExpression = BuildSubpatternExpression(left, subpattern.Pattern);
          patternChecks_.RemoveRange(patternChecks_.Count - checks.Count, checks.Count);
          checks.Add(memberExpression);
          expression = checks.Aggregate((x, y) => {
            CheckBinaryParenthesized(ref y);
            return x.And(y);
          });
        } else if (!subpattern.Pattern.IsKind(SyntaxKind.DiscardPattern)) {
          if (governingExpression == null) {
            deconstruct ??= BuildMemberDeconstruct(recursivePattern, governingIdentifier, inputType, subpatterns.Count);
          } else {
            CheckSwitchDeconstruct(ref deconstruct, (LuaIdentifierNameSyntax)governingIdentifier, recursivePattern.Type ?? governingExpression, governingExpression, subpatterns.Count);
          }
          var variable = deconstruct.Variables[subpatternIndex];
          expression = BuildSubpatternExpression(variable, subpattern.Pattern);
        }
        if (expression != null && expression != LuaIdentifierLiteralExpressionSyntax.True) {
          CheckBinaryParenthesized(ref expression);
          subpatternExpressions.Add(expression);
        }
        ++subpatternIndex;
      }
      if (check != null) {
        patternChecks_.RemoveAt(patternChecks_.Count - 1);
      }
      var condition = subpatternExpressions.Count > 0
        ? subpatternExpressions.Aggregate((x, y) => x.And(y))
        : governingIdentifier.NotEquals(LuaIdentifierNameSyntax.Nil);
      if (recursivePattern.Type != null) {
        if (isExpression != LuaIdentifierLiteralExpressionSyntax.True) {
          condition = isExpression.And(condition);
        }
      } else if (subpatternExpressions.Count > 0 && mayBeNil) {
        // A property pattern does not match null.
        condition = governingIdentifier.NotEquals(LuaIdentifierNameSyntax.Nil).And(condition);
      }
      return condition;
    }

    private LuaExpressionSyntax BuildExtendedPropertyPatternMember(LuaExpressionSyntax governing, ExpressionSyntax expression, List<LuaExpressionSyntax> checks) {
      switch (expression) {
        case IdentifierNameSyntax name: {
          return BuildPropertyPatternNameExpression(governing, name);
        }
        case MemberAccessExpressionSyntax { Name: IdentifierNameSyntax name } memberAccess: {
          var receiver = BuildExtendedPropertyPatternMember(governing, memberAccess.Expression, checks);
          var receiverType = semanticModel_.GetSymbolInfo(memberAccess.Expression).Symbol switch {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null,
          };
          if (receiverType is not { IsValueType: true } || receiverType.IsNullableType()) {
            checks.Add(receiver.NotEquals(LuaIdentifierNameSyntax.Nil));
          }
          return BuildPropertyPatternNameExpression(receiver, name);
        }
        default: {
          throw new CompilationErrorException(expression, $"the member '{expression}' in a property pattern is not supported");
        }
      }
    }

    public override LuaSyntaxNode VisitSwitchExpression(SwitchExpressionSyntax node) {
      const string kNewSwitchExpressionException = "System.SwitchExpressionException()";

      var result = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(result));

      LuaIdentifierNameSyntax governingIdentifier;
      LuaLocalVariablesSyntax deconstruct = null;
      var typeDeconstructs = new List<LuaLocalVariablesSyntax>();
      var governingExpression = node.GoverningExpression.AcceptExpression(this);
      if (node.GoverningExpression.IsKind(SyntaxKind.TupleExpression)) {
        governingIdentifier = null;
        var invocation = (LuaInvocationExpressionSyntax)governingExpression;
        deconstruct = new LuaLocalVariablesSyntax();
        for (int i = 0; i < invocation.ArgumentList.Arguments.Count; ++i) {
          deconstruct.Variables.Add(GetTempIdentifier());
        }
        deconstruct.Initializer = new LuaEqualsValueClauseListSyntax();
        deconstruct.Initializer.Values.AddRange(invocation.ArgumentList.Arguments);
      } else {
        governingIdentifier = GetTempIdentifier();
        CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(governingIdentifier, governingExpression));
      }

      LuaIfStatementSyntax ifStatement = null;
      foreach (var arm in node.Arms) {
        switch (arm.Pattern.Kind()) {
          case SyntaxKind.ConstantPattern: {
            var constantPattern = (ConstantPatternSyntax)arm.Pattern;
            if (IsTypeName(constantPattern)) {
              var typeCondition = BuildTypePattern(constantPattern.Expression, governingIdentifier, node.GoverningExpression, arm.WhenClause);
              FillSwitchPatternSyntax(ref ifStatement, typeCondition, null, result, arm.Expression);
              break;
            }
            var patternExpression = arm.Pattern.AcceptExpression(this);
            var condition = governingIdentifier.EqualsEquals(patternExpression);
            FillSwitchPatternSyntax(ref ifStatement, condition, arm.WhenClause, result, arm.Expression);
            break;
          }
          case SyntaxKind.TypePattern: {
            var typePattern = (TypePatternSyntax)arm.Pattern;
            var condition = BuildTypePattern(typePattern.Type, governingIdentifier, node.GoverningExpression, arm.WhenClause);
            FillSwitchPatternSyntax(ref ifStatement, condition, null, result, arm.Expression);
            break;
          }
          case SyntaxKind.RecursivePattern: {
            var recursivePattern = (RecursivePatternSyntax)arm.Pattern;
            if (recursivePattern.Designation != null) {
              AddLocalVariableMapping(governingIdentifier, recursivePattern.Designation);
            }
            LuaExpressionSyntax condition;
            if (recursivePattern.Type != null) {
              // A pattern with a type deconstructs as that type, so arms of different types each have their own.
              LuaLocalVariablesSyntax typeDeconstruct = null;
              condition = BuildRecursivePatternExpression(recursivePattern, governingIdentifier, ref typeDeconstruct, node.GoverningExpression);
              if (typeDeconstruct != null) {
                typeDeconstructs.Add(typeDeconstruct);
              }
            } else {
              condition = BuildRecursivePatternExpression(recursivePattern, governingIdentifier, ref deconstruct, node.GoverningExpression);
            }
            FillSwitchPatternSyntax(ref ifStatement, condition, arm.WhenClause, result, arm.Expression);
            break;
          }
          case SyntaxKind.DeclarationPattern: {
            var declarationPattern = (DeclarationPatternSyntax)arm.Pattern;
            var condition = BuildDeclarationPattern(declarationPattern, governingIdentifier, node.GoverningExpression, arm.WhenClause);
            FillSwitchPatternSyntax(ref ifStatement, condition, null, result, arm.Expression);
            break;
          }
          case SyntaxKind.VarPattern when ((VarPatternSyntax)arm.Pattern).Designation is SingleVariableDesignationSyntax designation && governingIdentifier != null: {
            AddLocalVariableMapping(governingIdentifier, designation);
            FillSwitchPatternSyntax(ref ifStatement, null, arm.WhenClause, result, arm.Expression);
            break;
          }
          case SyntaxKind.VarPattern: {
            var varPatternSyntax = (VarPatternSyntax)arm.Pattern;
            var parenthesizedVariable = (ParenthesizedVariableDesignationSyntax)varPatternSyntax.Designation;
            int variableIndex = 0;
            foreach (var variable in parenthesizedVariable.Variables) {
              if (!variable.IsKind(SyntaxKind.DiscardDesignation)) {
                CheckSwitchDeconstruct(ref deconstruct, governingIdentifier, node.GoverningExpression, node.GoverningExpression, parenthesizedVariable.Variables.Count);
                var variableName = deconstruct.Variables[variableIndex];
                AddLocalVariableMapping(variableName, variable);
              }
              ++variableIndex;
            }
            FillSwitchPatternSyntax(ref ifStatement, null, arm.WhenClause, result, arm.Expression);
            break;
          }
          case SyntaxKind.OrPattern:
          case SyntaxKind.AndPattern:
          case SyntaxKind.NotPattern:
          case SyntaxKind.RelationalPattern:
          case SyntaxKind.ParenthesizedPattern:
          case SyntaxKind.ListPattern: {
            var condition = BuildPatternExpression(governingIdentifier, arm.Pattern, node.GoverningExpression);
            FillSwitchPatternSyntax(ref ifStatement, condition, arm.WhenClause, result, arm.Expression);
            break; 
          }
          case SyntaxKind.DiscardPattern: {
            var elseClause = new LuaElseClauseSyntax();
            PushBlock(elseClause.Body);
            var rightExpression = arm.Expression.AcceptExpression(this);
            PopBlock();
            elseClause.Body.AddStatement(result.Assignment(rightExpression));
            ifStatement.Else = elseClause;
            break;
          }
          default: {
            throw new NotImplementedException();
          }
        }
      }

      if (ifStatement.Else == null) {
        var elseClause = new LuaElseClauseSyntax();
        elseClause.Body.AddStatement(LuaIdentifierNameSyntax.Throw.Invocation(kNewSwitchExpressionException));
        ifStatement.Else = elseClause;
      }

      if (deconstruct != null) {
        AddSwitchDeconstruct(deconstruct);
      }
      typeDeconstructs.ForEach(AddSwitchDeconstruct);

      CurBlock.AddStatement(ifStatement);
      return result;
    }

#endregion

    private enum LoopExitKind {
      None,
      Try,
      UsingDeclaration,
    }

    // The first function between node and the loop or switch a break or continue there leaves: none, the function a try or
    // a using statement is written into, which is the current one, or the rest of a block after a using declaration, which
    // becomes a function when its block is done.
    private static LoopExitKind GetLoopExitKind(SyntaxNode node) {
      for (var child = node; child.Parent != null; child = child.Parent) {
        switch (child.Parent) {
          case WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax or SwitchStatementSyntax:
            return LoopExitKind.None;
          case TryStatementSyntax or UsingStatementSyntax:
            return LoopExitKind.Try;
          case BlockSyntax block when block.Statements.TakeWhile(i => i != child).Any(IsUsingDeclaration):
            return LoopExitKind.UsingDeclaration;
        }
      }
      return LoopExitKind.None;
    }

    private static bool IsUsingDeclaration(StatementSyntax statement) {
      return statement is LocalDeclarationStatementSyntax declaration && declaration.UsingKeyword.IsKeyword();
    }

    // Whether a break or continue at node, or one passed on there, is inside a function within its loop: then it leaves
    // that function with false, and the function's caller passes it on.
    private bool IsLoopExitInFunction(SyntaxNode node, bool isContinue) {
      switch (GetLoopExitKind(node)) {
        case LoopExitKind.Try: {
          var check = (LuaCheckLoopControlExpressionSyntax)CurFunction;
          if (isContinue) {
            check.HasContinue = true;
          } else {
            check.HasBreak = true;
          }
          return true;
        }
        case LoopExitKind.UsingDeclaration: {
          FindUsingDeclarationsBlock().HasUsingLoopExit = true;
          return true;
        }
        default: {
          return false;
        }
      }
    }

    // A break or continue that leaves the function the current using is written into: it leaves it with false, and the function's caller passes it on.
    private bool MarkLoopExitInFunction(bool isContinue) {
      var check = (LuaCheckLoopControlExpressionSyntax)CurFunction;
      if (isContinue) {
        check.HasContinue = true;
      } else {
        check.HasBreak = true;
      }
      return true;
    }

    private bool CheckBreakLastBlockStatement(BreakStatementSyntax node) {
      if (IsLuaClassic) {
        switch (node.Parent.Kind()) {
          case SyntaxKind.Block: {
            var block = (BlockSyntax)node.Parent;
            if (block.Statements.Last() != node) {
              return true;
            } else if (block.Parent.IsKind(SyntaxKind.ForStatement)) {
              var forStatement = (ForStatementSyntax)block.Parent;
              if (forStatement.Incrementors.Count > 0) {
                return true;
              }
            }
            break;
          }
          case SyntaxKind.SwitchSection: {
            var switchSection = (SwitchSectionSyntax)node.Parent;
            return switchSection.Statements.Last() != node;
          }
          case SyntaxKind.ForStatement: {
            var forStatement = (ForStatementSyntax)node.Parent;
            if (forStatement.Incrementors.Count > 0) {
              return true;
            }
            break;
          }
        }
      }
      return false;
    }

    public override LuaSyntaxNode VisitBreakStatement(BreakStatementSyntax node) {
      if (IsLoopExitInFunction(node, false)) {
        return new LuaReturnStatementSyntax(LuaIdentifierLiteralExpressionSyntax.False);
      }

      if (CheckBreakLastBlockStatement(node)) {
        var blockStatement = new LuaBlockStatementSyntax();
        blockStatement.Statements.Add(LuaBreakStatementSyntax.Instance);
        return blockStatement;
      }

      return LuaBreakStatementSyntax.Instance;
    }

    private LuaExpressionSyntax BuildEnumToStringExpression(ITypeSymbol typeInfo, bool isNullable, LuaExpressionSyntax original, ExpressionSyntax node, LuaExpressionSyntax format = null) {
      // A constant that is one member read is its name; another ((Color)5, F.A | F.B) is named by the core when it runs.
      if (format == null && original is LuaLiteralExpressionSyntax && semanticModel_.GetSymbolInfo(node).Symbol is IFieldSymbol member) {
        return new LuaConstLiteralExpression(new LuaStringLiteralExpressionSyntax(member.Name), typeInfo.ToString());
      }

      AddExportEnum(typeInfo);
      var typeName = GetTypeShortName(typeInfo);
      if (IsPreventDebug || isNullable) {
        var invocation = LuaIdentifierNameSyntax.System.MemberAccess(LuaIdentifierNameSyntax.EnumToString).Invocation(original, typeName);
        if (format != null) {
          invocation.AddArgument(format);
        }
        return invocation;
      }

      var call = original.MemberAccess(LuaIdentifierNameSyntax.EnumToString, true).Invocation(typeName);
      if (format != null) {
        call.AddArgument(format);
      }
      return call;
    }

    // The types a char or an enum is boxed as when it is cast to one: object, Enum, ValueType and the interfaces it has.
    private static bool IsBoxType(ITypeSymbol type) {
      return type is { SpecialType: SpecialType.System_Object or SpecialType.System_Enum or SpecialType.System_ValueType }
        || type is { TypeKind: TypeKind.Interface, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }, Name: "IComparable" or "IFormattable" or "IConvertible" };
    }

    private static bool IsCharOrEnum(ITypeSymbol type) {
      if (type.IsNullableType(out var elementType)) {
        type = elementType;
      }
      return type.SpecialType == SpecialType.System_Char || type.TypeKind == TypeKind.Enum;
    }

    private LuaExpressionSyntax WrapStringConcatExpression(ExpressionSyntax expression, LuaExpressionSyntax format = null, LuaExpressionSyntax alignment = null) {
      // "x" + (object)c: the box of a char or an enum names it, as the char or enum does; in Lua the box is the number, so
      // the text is made as the char's or the enum's.
      // The same for a cast to Enum, IComparable and the like, and of a nullable enum or char.
      while ((expression is ParenthesizedExpressionSyntax parenthesized ? parenthesized.Expression : expression) is CastExpressionSyntax cast
        && IsBoxType(semanticModel_.GetTypeInfo(cast).Type)
        && semanticModel_.GetTypeInfo(cast.Expression).Type is { } inner && IsCharOrEnum(inner)) {
        expression = cast.Expression;
      }
      ITypeSymbol typeInfo = semanticModel_.GetTypeInfo(expression).Type;
      var original = expression.AcceptExpression(this);
      // Lua's .. binds tighter than its comparisons, logic and bitwise operators, so a hole such as {a & b} used bare, or with
      // a method called on it, keeps its brackets. One given to a call as an argument needs none.
      var bare = original is LuaBinaryExpressionSyntax { OperatorToken: not (LuaSyntaxNode.Tokens.Plus or LuaSyntaxNode.Tokens.Sub
          or LuaSyntaxNode.Tokens.Multiply or LuaSyntaxNode.Tokens.Div or LuaSyntaxNode.Tokens.IntegerDiv or LuaSyntaxNode.Tokens.Mod
          or LuaSyntaxNode.Tokens.Concatenation or "^") } ? original.Parenthesized() : original;
      switch (typeInfo.SpecialType) {
        case SpecialType.System_String: {
            if ((IsPreventDebug 
              && !expression.IsKind(SyntaxKind.AddExpression)
              && !expression.IsKind(SyntaxKind.StringLiteralExpression)) || alignment != null) {
              return FormatAlignment(original, null, alignment);
            }

            return bare;
        }
        case SpecialType.System_Char: {
          var constValue = semanticModel_.GetConstantValue(expression);
          if (constValue.HasValue) {
            string text = SyntaxFactory.Literal((char)constValue.Value).Text;
            // C# writes a control char as '\u0085', which Lua cannot read: such a char is written as a string is.
            if (text.Contains("\\u") || text.Contains("\\U")) {
              return BuildQuotedStringExpression(((char)constValue.Value).ToString());
            }
            return new LuaIdentifierLiteralExpressionSyntax(text);
          }
          // A char from 256 up is no byte: the core's Char.ToString writes it as its UTF-8, where string.char stopped. A
          // plain name is tested where it stands, so a char below 256 (most) still costs only string.char:
          // (c < 256 and string.char(c) or System.Char.ToString(c)).
          var wide = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.CharToString, original);
          if (original is LuaIdentifierNameSyntax { ValueText: var name } && SyntaxFacts.IsValidIdentifier(name)) {
            var isByte = original.Binary("<", (LuaIdentifierNameSyntax)"256");
            return isByte.And(new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.StringChar, original)).Or(wide).Parenthesized();
          }
          return wide;
        }
        case SpecialType.System_Boolean: {
          if (IsPreventDebug || alignment != null) {
             return FormatAlignment(original, null, alignment);
          }
          return bare;
        }
        case >= SpecialType.System_SByte and <= SpecialType.System_Double:
          if (format == null && alignment == null && typeInfo.IsDoubleOrFloatType(false)) {
            // Lua writes a whole float as 4.0, and C# as 4.
            return FormatAlignment(original, null, null);
          }
          if (format != null || alignment != null) {
            if (IsPreventDebug) {
              return FormatAlignment(original, format, alignment);
            } else {
              if (alignment == null) {
                if (bare is LuaLiteralExpressionSyntax) {
                  bare = bare.Parenthesized();
                }
                return bare.MemberAccess(LuaIdentifierNameSyntax.ToStr, true).Invocation(format);
              } else {
                return FormatAlignment(original, format, alignment);
              }
            }
          }
          return bare;
      }

      if (typeInfo.IsEnumType(out var enumTypeSymbol, out bool isNullable)) {
        var text = BuildEnumToStringExpression(enumTypeSymbol, isNullable, original, expression, format);
        return alignment != null ? FormatAlignment(text, null, alignment) : text;
      }

      if (typeInfo.IsNullableType(out var nullableElementType)) {
        return WrapNullableStringConcatExpression(original, nullableElementType, format, alignment);
      }

      if (typeInfo.IsValueType) {
        if (alignment == null) {
          var formatMethod = format != null ? GetFormatToStringMethod(typeInfo) : null;
          if (formatMethod != null) {
            return BuildFormatToStringExpression(bare, formatMethod, format);
          }

          var invocation = bare.MemberAccess(LuaIdentifierNameSyntax.ToStr, true).Invocation();
          if (format != null) {
            invocation.AddArgument(format);
          }
          return invocation;
        }
      }

      return FormatAlignment(original, format, alignment);
    }

    // A nullable value made text: "" when it is nil. A value's own ToString is a method of the Lua value, which a number or a
    // boolean has only where the core gives it one through debug.setmetatable, and nil never has one, so System.toString
    // (which looks at the type of the value) is called instead.
    private LuaExpressionSyntax WrapNullableStringConcatExpression(LuaExpressionSyntax original, ITypeSymbol elementType, LuaExpressionSyntax format, LuaExpressionSyntax alignment) {
      if (elementType.SpecialType == SpecialType.System_Char) {
        // System.toString gives the code of a char; a char? gives the character, as a char does (a format is left out for it).
        var character = BuildCodeTemplateExpression(
          "(function(c) if c == nil then return \"\" end return System.Char.ToString(c) end)({0})", new[] { original }, null);
        return alignment == null ? character : FormatAlignment(character, null, alignment);
      }

      var formatMethod = format != null && alignment == null ? GetFormatToStringMethod(elementType) : null;
      if (formatMethod != null) {
        var providerArgument = formatMethod.Parameters.Length == 2 ? ", nil" : string.Empty;
        return BuildCodeTemplateExpression(
          "(function(s, f) if s == nil then return \"\" end return s:{2}(f" + providerArgument + ") end)({0}, {1})",
          new[] { original, format, GetMemberName(formatMethod) }, null);
      }

      return FormatAlignment(original, format, alignment);
    }

    // The ToString(string) or ToString(string, IFormatProvider) of a struct of the code that implements IFormattable, which a
    // format reaches: CSharp.lua numbers the overloads of ToString, and a call by name reaches the first.
    private IMethodSymbol GetFormatToStringMethod(ITypeSymbol type) {
      if (type.TypeKind != TypeKind.Struct || !generator_.IsFromCode(type) || !type.AllInterfaces.Any(i => i.SpecialType == SpecialType.None && i.Name == "IFormattable" && i.ContainingNamespace.ToString() == "System")) {
        return null;
      }

      return type.GetMembers("ToString").OfType<IMethodSymbol>().FirstOrDefault(i =>
        !i.IsStatic && i.DeclaredAccessibility == Accessibility.Public
        && i.Parameters.Length is 1 or 2
        && i.Parameters[0].Type.SpecialType == SpecialType.System_String
        && (i.Parameters.Length == 1 || i.Parameters[1].Type.Name == "IFormatProvider"));
    }

    private LuaExpressionSyntax BuildFormatToStringExpression(LuaExpressionSyntax original, IMethodSymbol method, LuaExpressionSyntax format) {
      var invocation = original.MemberAccess(GetMemberName(method), true).Invocation(format);
      if (method.Parameters.Length == 2) {
        invocation.AddArgument(LuaIdentifierLiteralExpressionSyntax.Nil);
      }
      return invocation;
    }

    private LuaInvocationExpressionSyntax FormatAlignment(LuaExpressionSyntax e, LuaExpressionSyntax format, LuaExpressionSyntax alignment) {
      var invocation = LuaIdentifierNameSyntax.SystemToString.Invocation(e);
      if (format != null) {
        invocation.AddArgument(format);
      }

      if (alignment != null) {
        if (format == null) {
          invocation.AddArgument(LuaIdentifierLiteralExpressionSyntax.Nil);
        }
        invocation.AddArgument(alignment);
      }

      return invocation;
    }

    private LuaExpressionSyntax BuildStringConcatExpression(BinaryExpressionSyntax node) {
      return BuildStringConcatExpression(node.Left, node.Right);
    }

    private LuaExpressionSyntax BuildStringConcatExpression(ExpressionSyntax leftNode, ExpressionSyntax rightNode) {
      // A null written as a side of a + that makes text is the empty text: it has no type, and the core cannot name one for it.
      var left = IsNullLiteral(leftNode) ? new LuaStringLiteralExpressionSyntax(string.Empty) : WrapStringConcatExpression(leftNode);
      var right = IsNullLiteral(rightNode) ? new LuaStringLiteralExpressionSyntax(string.Empty) : WrapStringConcatExpression(rightNode);
      // Text joined with nothing is the text, when it is already made by a join or a literal.
      if (right is LuaStringLiteralExpressionSyntax { Text: "" } && (left is LuaStringLiteralExpressionSyntax || left is LuaBinaryExpressionSyntax { OperatorToken: LuaSyntaxNode.Tokens.Concatenation })) {
        return left;
      }
      if (left is LuaStringLiteralExpressionSyntax { Text: "" } && (right is LuaStringLiteralExpressionSyntax || right is LuaBinaryExpressionSyntax { OperatorToken: LuaSyntaxNode.Tokens.Concatenation })) {
        return right;
      }
      return left.Binary(LuaSyntaxNode.Tokens.Concatenation, right);
    }

    private static bool IsNullLiteral(ExpressionSyntax expression) {
      while (expression is ParenthesizedExpressionSyntax parenthesized) {
        expression = parenthesized.Expression;
      }
      return expression.IsKind(SyntaxKind.NullLiteralExpression);
    }

    private LuaExpressionSyntax BuildBinaryInvokeExpression(BinaryExpressionSyntax node, LuaExpressionSyntax name) {
      var left = node.Left.AcceptExpression(this);
      var right = node.Right.AcceptExpression(this);
      return new LuaInvocationExpressionSyntax(name, left, right);
    }

    private LuaBinaryExpressionSyntax BuildBinaryExpression(BinaryExpressionSyntax node, string operatorToken) {
      var left = VisitExpression(node.Left);
      var right = VisitExpression(node.Right);
      return left.Binary(operatorToken, right);
    }

    private bool IsNullableType(BinaryExpressionSyntax node, out bool isLeftNullable, out bool isRightNullable) {
      var leftType = semanticModel_.GetTypeInfo(node.Left).Type;
      var rightType = semanticModel_.GetTypeInfo(node.Right).Type;
      isLeftNullable = leftType != null && leftType.IsNullableType();
      isRightNullable = rightType != null && rightType.IsNullableType();
      return isLeftNullable || isRightNullable;
    }

    private bool IsNullableType(BinaryExpressionSyntax node) => IsNullableType(node, out _, out _);

    private LuaExpressionSyntax BuildBoolXorOfNullExpression(BinaryExpressionSyntax node, bool isLeftNullable, bool isRightNullable) {
      var left = VisitExpression(node.Left);
      var right = VisitExpression(node.Right);
      if (left.IsNil() || right.IsNil()) {
        return new LuaConstLiteralExpression(LuaIdentifierLiteralExpressionSyntax.Nil, node.ToString());
      }

      var temp = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
      var identifiers = BuildNumberNullableIdentifiers(ref left, ref right, isLeftNullable, isRightNullable);
      LuaExpressionSyntax condition = identifiers.Count == 1
        ? identifiers.First().NotEquals(LuaIdentifierNameSyntax.Nil)
        : left.NotEquals(LuaIdentifierNameSyntax.Nil).And(right.NotEquals(LuaIdentifierNameSyntax.Nil));

      var ifStatement = new LuaIfStatementSyntax(condition);
      ifStatement.Body.AddStatement(temp.Assignment(left.NotEquals(right)));
      CurBlock.AddStatement(ifStatement);
      return temp;
    }

    private LuaExpressionSyntax BuildLeftNullableBoolLogicExpression(BinaryExpressionSyntax node, string boolOperatorToken) {
      var left = VisitExpression(node.Left);
      var right = VisitExpression(node.Right);
      var temp = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
      var identifier = BuildNullableExpressionIdentifier(left, new List<LuaExpressionSyntax>());
      var ifStatement = new LuaIfStatementSyntax(identifier.EqualsEquals(LuaIdentifierNameSyntax.Nil));
      ifStatement.Body.AddStatement(temp.Assignment(right.Binary(boolOperatorToken, identifier)));
      ifStatement.Else = new LuaElseClauseSyntax();
      ifStatement.Else.Body.AddStatement(temp.Assignment(identifier.Binary(boolOperatorToken, right)));
      CurBlock.AddStatement(ifStatement);
      return temp;
    }

    private LuaExpressionSyntax BuildBitExpression(BinaryExpressionSyntax node, string boolOperatorToken, LuaIdentifierNameSyntax bitMethodName) {
      if (semanticModel_.GetSymbolInfo(node).Symbol is IMethodSymbol methodSymbol) {
        var containingType = methodSymbol.ContainingType;
        if (containingType != null) {
          if (containingType.IsBoolType(false)) {
            switch (node.Kind()) {
              case SyntaxKind.ExclusiveOrExpression: {
                if (IsNullableType(node, out bool isLeftNullable, out bool isRightNullable)) {
                  return BuildBoolXorOfNullExpression(node, isLeftNullable, isRightNullable);
                }
                break;
              }
              case SyntaxKind.BitwiseOrExpression:
              case SyntaxKind.BitwiseAndExpression: {
                if (IsNullableType(node, out bool isLeftNullable, out _) && isLeftNullable) {
                  return BuildLeftNullableBoolLogicExpression(node, boolOperatorToken);
                }
                break;
              }
            }
            return BuildBinaryExpression(node, boolOperatorToken);
          }

          if (containingType.IsIntegerType(false) || containingType.TypeKind == TypeKind.Enum) {
            if (IsLuaClassic) {
              if (IsNullableBinaryExpression(node, null, out var result, bitMethodName)) {
                return result;
              }

              return BuildBinaryInvokeExpression(node, bitMethodName);
            } else if (IsPreventDebug && IsNullableBinaryExpression(node, null, out var result, bitMethodName)) {
              return result;
            }
          }
        }
      }
      return null;
    }

    private LuaExpressionSyntax BuildLogicOrBinaryExpression(BinaryExpressionSyntax node) {
      var left = VisitExpression(node.Left);
      // Taken before the right side's block, whose end frees its names: a || b || c had two locals of one name.
      var temp = GetTempIdentifier();
      LuaBlockSyntax rightBody = new LuaBlockSyntax();
      PushBlock(rightBody);
      var right = VisitExpression(node.Right);
      PopBlock();
      if (rightBody.Statements.Count == 0) {
        PopTempCount(1);
        return left.Or(right);
      }

      CurBlock.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, LuaIdentifierNameSyntax.False));
      LuaIfStatementSyntax leftIfStatement = new LuaIfStatementSyntax(left);
      CurBlock.Statements.Add(leftIfStatement);
      leftIfStatement.Body.AddStatement(temp.Assignment(LuaIdentifierNameSyntax.True));
      leftIfStatement.Else = new LuaElseClauseSyntax();
      leftIfStatement.Else.Body.Statements.AddRange(rightBody.Statements);
      LuaIfStatementSyntax rightIfStatement = new LuaIfStatementSyntax(right);
      leftIfStatement.Else.Body.AddStatement(rightIfStatement);
      rightIfStatement.Body.AddStatement(temp.Assignment(LuaIdentifierNameSyntax.True));
      return temp;
    }

    private LuaExpressionSyntax BuildLogicAndBinaryExpression(BinaryExpressionSyntax node) {
      var temp = GetTempIdentifier();
      var left = VisitExpression(node.Left);
      LuaBlockSyntax rightBody = new LuaBlockSyntax();
      PushBlock(rightBody);
      var right = VisitExpression(node.Right);
      PopBlock();
      if (rightBody.Statements.Count == 0) {
        PopTempCount(1);
        return left.And(right);
      }

      CurBlock.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, LuaIdentifierNameSyntax.False));
      LuaIfStatementSyntax leftIfStatement = new LuaIfStatementSyntax(left);
      CurBlock.Statements.Add(leftIfStatement);
      leftIfStatement.Body.Statements.AddRange(rightBody.Statements);
      LuaIfStatementSyntax rightIfStatement = new LuaIfStatementSyntax(right);
      leftIfStatement.Body.AddStatement(rightIfStatement);
      rightIfStatement.Body.AddStatement(temp.Assignment(LuaIdentifierNameSyntax.True));
      return temp;
    }

    private bool IsNullableBinaryExpression(BinaryExpressionSyntax node, string operatorToken, out LuaExpressionSyntax result, LuaIdentifierNameSyntax method = null) {
      if (IsNullableType(node, out bool isLeftNullable, out bool isRightNullable)) {
        var left = node.Left.AcceptExpression(this);
        var right = node.Right.AcceptExpression(this);
        result = BuildNumberNullableExpression(left, right, operatorToken, isLeftNullable, isRightNullable, method);
        return true;
      }
      result = null;
      return false;
    }

    private bool IsNumberNullableBinaryExpression(INamedTypeSymbol containingType, BinaryExpressionSyntax node, string operatorToken, out LuaExpressionSyntax result, LuaIdentifierNameSyntax method = null) {
      if (containingType.IsNumberType(false)) {
        if (IsNullableBinaryExpression(node, operatorToken, out result, method)) {
          return true;
        }
      }
      result = null;
      return false;
    }

    private LuaExpressionSyntax BuildNumberBinaryExpression(BinaryExpressionSyntax node, SyntaxKind kind) {
      if (semanticModel_.GetSymbolInfo(node).Symbol is IMethodSymbol methodSymbol) {
        var containingType = methodSymbol.ContainingType;
        if (containingType != null) {
          if (kind == SyntaxKind.AddExpression && containingType.IsStringType()) {
            return BuildStringConcatExpression(node);
          }

          if (IsPreventDebug) {
            switch (kind) {
              case SyntaxKind.AddExpression:
              case SyntaxKind.SubtractExpression: {
                bool isPlus = node.IsKind(SyntaxKind.AddExpression);
                if (containingType.IsDelegateType()) {
                  return BuildBinaryInvokeExpression(node, isPlus ? LuaIdentifierNameSyntax.DelegateCombine : LuaIdentifierNameSyntax.DelegateRemove);
                }

                if (IsNumberNullableBinaryExpression(containingType, node, isPlus ? LuaSyntaxNode.Tokens.Plus : LuaSyntaxNode.Tokens.Sub, out var result)) {
                  return result;
                }
                break;
              }
              case SyntaxKind.MultiplyExpression: {
                if (IsNumberNullableBinaryExpression(containingType, node, LuaSyntaxNode.Tokens.Multiply, out var result)) {
                  return result;
                }
                break;
              }
              case SyntaxKind.LessThanExpression:
              case SyntaxKind.LessThanOrEqualExpression:
              case SyntaxKind.GreaterThanExpression:
              case SyntaxKind.GreaterThanOrEqualExpression: {
                var operatorToken = GetOperatorToken(node.OperatorToken);
                if (IsNumberNullableBinaryExpression(containingType, node, operatorToken, out var result)) {
                  return result.Or(LuaIdentifierNameSyntax.False);
                }
                break;
              }
            }
          }

          switch (kind) {
            case SyntaxKind.DivideExpression: {
              if (IsPreventDebug && containingType.IsDoubleOrFloatType(false)) {
                if (IsNullableBinaryExpression(node, LuaSyntaxNode.Tokens.Div, out var result)) {
                  return result;
                }
              }

              if (containingType.IsIntegerType(false)) {
                if (IsNullableType(node)) {
                  if (IsLuaClassic || IsPreventDebug) {
                    bool success = IsNullableBinaryExpression(node, null, out var result, LuaIdentifierNameSyntax.IntegerDiv);
                    Contract.Assert(success);
                    return result;
                  }
                }

                return BuildBinaryInvokeExpression(node, GetByMinusOneFunction(containingType, node.Left, node.Right, false) ?? LuaIdentifierNameSyntax.IntegerDiv);
              }
              break;
            }
            case SyntaxKind.ModuloExpression: {
              if (containingType.IsNumberType(false)) {
                if (IsLuaClassic) {
                  var method = containingType.IsIntegerType(false) ? LuaIdentifierNameSyntax.Mod : LuaIdentifierNameSyntax.ModFloat;
                  if (IsNullableBinaryExpression(node, null, out var result, method)) {
                    return result;
                  }

                  return BuildBinaryInvokeExpression(node, GetByMinusOneFunction(containingType, node.Left, node.Right, true) ?? method);
                } else {
                  if (IsPreventDebug && IsNullableBinaryExpression(node, null, out var result, LuaIdentifierNameSyntax.Mod)) {
                    return result;
                  }

                  return BuildBinaryInvokeExpression(node, GetByMinusOneFunction(containingType, node.Left, node.Right, true) ?? LuaIdentifierNameSyntax.Mod);
                }
              }
              break;
            }
            case SyntaxKind.LeftShiftExpression:
            case SyntaxKind.RightShiftExpression: {
              if (containingType.IsIntegerType(false)) {
                bool isLeftShift = kind == SyntaxKind.LeftShiftExpression;
                // C#'s >> of an int keeps its sign; Lua's shifts in zeros.
                bool isArithmetic = !isLeftShift && containingType.SpecialType == SpecialType.System_Int32;
                string operatorToken = isLeftShift ? LuaSyntaxNode.Tokens.ShiftLeft : LuaSyntaxNode.Tokens.ShiftRight;
                if (IsLuaClassic || isArithmetic) {
                  var method = isLeftShift ? LuaIdentifierNameSyntax.ShiftLeft : isArithmetic ? LuaIdentifierNameSyntax.ShiftRightArithmetic : LuaIdentifierNameSyntax.ShiftRight;
                  if (IsNullableBinaryExpression(node, operatorToken, out var result, method)) {
                    return result;
                  }

                  return BuildBinaryInvokeExpression(node, method);
                } else if (isLeftShift && containingType.SpecialType == SpecialType.System_Int32 && !IsShiftCountBelow32(node.Right)) {
                  return BuildIntLeftShiftExpression(node);
                } else if (IsPreventDebug && IsNullableBinaryExpression(node, operatorToken, out var result)) {
                  return result;
                }
              }
              break;
            }
            case SyntaxKind.UnsignedRightShiftExpression: {
              if (containingType.IsIntegerType(false)) {
                // An int's >>> shifts its 32 bits; any other's is Lua's >>, which shifts in zeros too.
                if (IsLuaClassic || containingType.SpecialType == SpecialType.System_Int32) {
                  var method = containingType.SpecialType == SpecialType.System_Int32 ? LuaIdentifierNameSyntax.ShiftRightLogical : LuaIdentifierNameSyntax.ShiftRight;
                  if (IsNullableBinaryExpression(node, null, out var result, method)) {
                    return result;
                  }
                  return BuildBinaryInvokeExpression(node, method);
                }
                if (IsPreventDebug && IsNullableBinaryExpression(node, LuaSyntaxNode.Tokens.ShiftRight, out var nullableResult)) {
                  return nullableResult;
                }
                return BuildBinaryExpression(node, LuaSyntaxNode.Tokens.ShiftRight);
              }
              break;
            }
          }
        }
      }

      return null;
    }

    public override LuaSyntaxNode VisitBinaryExpression(BinaryExpressionSyntax node) {
      LuaExpressionSyntax resultExpression = GetConstExpression(node);
      if (resultExpression != null) {
        return resultExpression;
      }

      var kind = node.Kind();
      if (kind is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.MultiplyExpression && IsCheckedIntArithmetic(node)) {
        return BuildCheckedArithmetic(VisitExpression(node.Left), GetOperatorToken(node.OperatorToken), VisitExpression(node.Right));
      }
      switch (kind) {
        case SyntaxKind.AddExpression:
        case SyntaxKind.SubtractExpression:
        case SyntaxKind.MultiplyExpression:
        case SyntaxKind.DivideExpression:
        case SyntaxKind.ModuloExpression:
        case SyntaxKind.LeftShiftExpression:
        case SyntaxKind.RightShiftExpression:
        case SyntaxKind.UnsignedRightShiftExpression:
        case SyntaxKind.LessThanExpression:
        case SyntaxKind.LessThanOrEqualExpression:
        case SyntaxKind.GreaterThanExpression:
        case SyntaxKind.GreaterThanOrEqualExpression:
          resultExpression = BuildNumberBinaryExpression(node, kind);
          break;

        case SyntaxKind.BitwiseOrExpression: {
          resultExpression = BuildBitExpression(node, LuaSyntaxNode.Tokens.Or, LuaIdentifierNameSyntax.BitOr);
          break;
        }
        case SyntaxKind.BitwiseAndExpression: {
          resultExpression = BuildBitExpression(node, LuaSyntaxNode.Tokens.And, LuaIdentifierNameSyntax.BitAnd);
          break;
        }
        case SyntaxKind.ExclusiveOrExpression: {
          resultExpression = BuildBitExpression(node, LuaSyntaxNode.Tokens.NotEquals, LuaIdentifierNameSyntax.BitXor);
          break;
        }
        case SyntaxKind.IsExpression: {
          var rightType = semanticModel_.GetTypeInfo(node.Right).Type;
          if (rightType.IsNullableType(out var nullElementType)) {
            var left = node.Left.AcceptExpression(this);
            var right = GetTypeName(nullElementType);
            return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Is, left, right);
          }

          var leftType = semanticModel_.GetTypeInfo(node.Left).Type;
          if (leftType.Is(rightType)) {
            if (leftType.IsValueType) {
              return LuaIdentifierLiteralExpressionSyntax.True;
            }

            return node.Left.AcceptExpression(this).NotEquals(LuaIdentifierNameSyntax.Nil);
          }

          var constValue = semanticModel_.GetConstantValue(node.Right);
          if (constValue.HasValue) {
            var leftExpression = node.Left.AcceptExpression(this);
            return BuildIsConstantExpression(leftExpression, node.Right, constValue);
          }

          return BuildBinaryInvokeExpression(node, LuaIdentifierNameSyntax.Is);
        }
        case SyntaxKind.AsExpression: {
          if (node.Left.IsKind(SyntaxKind.NullLiteralExpression)) {
            return LuaIdentifierLiteralExpressionSyntax.Nil;
          }

          var leftType = semanticModel_.GetTypeInfo(node.Left).Type;
          var rightType = semanticModel_.GetTypeInfo(node.Right).Type;
          if (leftType.Is(rightType)) {
            return node.Left.Accept(this);
          }

          var left = node.Left.AcceptExpression(this);
          var right = node.Right.AcceptExpression(this);
          if (rightType.IsNullableType()) {
            right = ((LuaInvocationExpressionSyntax)right).Arguments.First();
          }
          return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.As, left, right);
        }
        case SyntaxKind.LogicalOrExpression: {
          if (IsUserDefinedOperator(node, out var orOperator)) {
            return BuildUserDefinedLogicExpression(node, orOperator, false);
          }
          return BuildLogicOrBinaryExpression(node);
        }
        case SyntaxKind.LogicalAndExpression: {
          if (IsUserDefinedOperator(node, out var andOperator)) {
            return BuildUserDefinedLogicExpression(node, andOperator, true);
          }
          return BuildLogicAndBinaryExpression(node);
        }
        case SyntaxKind.CoalesceExpression: {
          var left = node.Left.AcceptExpression(this);
          var temp = GetTempIdentifier();
          var block = new LuaBlockSyntax();
          PushBlock(block);
          var right = node.Right.AcceptExpression(this);
          PopBlock();
          if (block.Statements.Count == 0) {
            var typeSymbol = semanticModel_.GetTypeInfo(node.Left).Type;
            bool isBool = typeSymbol != null && typeSymbol.IsBoolType();
            if (!isBool) {
              AddReleaseTempIdentifier();
              return left.Binary(GetOperatorToken(node.OperatorToken), right);
            }
          }

          CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp, left));
          var ifStatement = new LuaIfStatementSyntax(temp.EqualsEquals(LuaIdentifierNameSyntax.Nil));
          ifStatement.Body.AddStatements(block.Statements);
          ifStatement.Body.AddStatement(temp.Assignment(right));
          CurBlock.AddStatement(ifStatement);
          return temp;
        }
      }

      if (resultExpression != null) {
        return resultExpression;
      }

      if (IsUserDefinedOperator(node, out var methodSymbol)) {
        if (IsLiftedEqualityWithNull(node, methodSymbol, out var result) || IsNullableTypeUserDefinedOperator(node, methodSymbol, out result)) {
          return result;
        }
        return GetUserDefinedOperatorExpression(methodSymbol, node.Left, node.Right);
      }

      string operatorToken = GetOperatorToken(node.OperatorToken);
      return BuildBinaryExpression(node, operatorToken);
    }

    // A struct's own == or != against null is lifted, and C# never calls the operator then: the answer is whether the other
    // side is nil. It is lifted only when both parameters are the same non-nullable struct; with a second parameter that can
    // be null (string b) or a nullable one, C# calls the operator with the null.
    private bool IsLiftedEqualityWithNull(BinaryExpressionSyntax node, IMethodSymbol methodSymbol, out LuaExpressionSyntax result) {
      bool isEquals = node.IsKind(SyntaxKind.EqualsExpression);
      if ((isEquals || node.IsKind(SyntaxKind.NotEqualsExpression)) && methodSymbol.Parameters.Length == 2) {
        var parameterType = methodSymbol.Parameters[0].Type;
        bool isLifted = semanticModel_.GetOperation(node) is not Microsoft.CodeAnalysis.Operations.IBinaryOperation { IsLifted: false };
        if (isLifted && parameterType.IsValueType && !parameterType.IsNullableType()) {
          bool IsNull(ExpressionSyntax expression) => semanticModel_.GetConstantValue(expression) is { HasValue: true, Value: null };
          var other = IsNull(node.Right) ? node.Left : IsNull(node.Left) ? node.Right : null;
          if (other != null) {
            var expression = VisitExpression(other);
            result = isEquals ? expression.EqualsEquals(LuaIdentifierNameSyntax.Nil) : expression.NotEquals(LuaIdentifierNameSyntax.Nil);
            return true;
          }
        }
      }
      result = null;
      return false;
    }

    private bool IsNullableTypeUserDefinedOperator(BinaryExpressionSyntax node, IMethodSymbol methodSymbol, out LuaExpressionSyntax result) {
      // An operator whose parameters take the nullables themselves (Vector? a, int? b) is no lifted one: C# calls it with
      // the null, and it answers.
      bool isLifted = semanticModel_.GetOperation(node) is not Microsoft.CodeAnalysis.Operations.IBinaryOperation { IsLifted: false };
      if (isLifted && IsNullableType(node, out bool isLeftNullable, out bool isRightNullable)) {
        var arguments = new List<Func<LuaExpressionSyntax>>();
        var identifiers = new List<LuaExpressionSyntax>();
        if (isLeftNullable) {
          if (isRightNullable) {
            arguments.Add(() => BuildNullableExpressionIdentifier(node.Left, identifiers));
            arguments.Add(() => BuildNullableExpressionIdentifier(node.Right, identifiers));
          } else {
            arguments.Add(() => BuildNullableExpressionIdentifier(node.Left, identifiers));
            arguments.Add(() => VisitExpression(node.Right));
          }
        } else {
          arguments.Add(() => VisitExpression(node.Left));
          arguments.Add(() => BuildNullableExpressionIdentifier(node.Right, identifiers));
        }
        var operatorExpression = GetUserDefinedOperatorExpression(methodSymbol, arguments);
        switch (node.Kind()) {
          case SyntaxKind.EqualsExpression:
          case SyntaxKind.NotEqualsExpression: {
            var prevIdentifiers = identifiers.ToList();
            TransformIdentifiersForCompareExpression(identifiers);
            var temp = GetTempIdentifier();
            CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
            var ifStatement = new LuaIfStatementSyntax(identifiers.Aggregate((x, y) => x.And(y)));
            ifStatement.Body.AddStatement(temp.Assignment(operatorExpression));
            ifStatement.Else = new LuaElseClauseSyntax();
            LuaExpressionSyntax right;
            if (node.IsKind(SyntaxKind.EqualsExpression)) {
              if (identifiers.Count == 1) {
                right = LuaIdentifierLiteralExpressionSyntax.False;
              } else {
                Contract.Assert(identifiers.Count == 2);
                right = prevIdentifiers.First().EqualsEquals(prevIdentifiers.Last());
              }
            } else {
              if (identifiers.Count == 1) {
                right = LuaIdentifierLiteralExpressionSyntax.True;
              } else {
                Contract.Assert(identifiers.Count == 2);
                right = prevIdentifiers.First().NotEquals(prevIdentifiers.Last());
              }
            }
            ifStatement.Else.Body.AddStatement(temp.Assignment(right));
            CurBlock.AddStatement(ifStatement);
            result = temp;
            return true;
          }
          case SyntaxKind.LessThanExpression:
          case SyntaxKind.LessThanOrEqualExpression:
          case SyntaxKind.GreaterThanExpression:
          case SyntaxKind.GreaterThanOrEqualExpression: {
            TransformIdentifiersForCompareExpression(identifiers);
            break;
          }
        }
        result = identifiers.Aggregate((x, y) => x.And(y)).And(operatorExpression);
        return true;
      }

      result = null;
      return false;
    }

    private LuaExpressionSyntax BuildNullableExpressionIdentifier(ExpressionSyntax node, List<LuaExpressionSyntax> identifiers) {
      var expression = node.AcceptExpression(this);
      return BuildNullableExpressionIdentifier(expression, identifiers);
    }

    private LuaIdentifierNameSyntax BuildNullableExpressionIdentifier(LuaExpressionSyntax expression, List<LuaExpressionSyntax> identifiers) {
      if (expression is LuaIdentifierNameSyntax identifierName) {
        identifiers.Add(identifierName);
        return identifierName;
      }

      var temp = GetTempIdentifier();
      CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp, expression));
      identifiers.Add(temp);
      return temp;
    }

    private bool IsSingleLineUnary(ExpressionSyntax node) {
      switch (node.Parent.Kind()) {
        case SyntaxKind.ExpressionStatement:
        case SyntaxKind.ForStatement: {
          return true;
        }
        case SyntaxKind.SimpleLambdaExpression:
        case SyntaxKind.ParenthesizedLambdaExpression: {
          var method = CurMethodInfoOrNull.Symbol;
          if (method.ReturnsVoid) {
            return true;
          }
          break;
        }
      }

      return false;
    }

    private void CheckIncrementExpression(ExpressionSyntax operand, ref LuaExpressionSyntax expression, bool isAddOrAssignment) {
      var symbol = semanticModel_.GetTypeInfo(operand).Type;
      if (!symbol.IsNumberType()) {
        var method = symbol.GetMembers("op_Implicit").OfType<IMethodSymbol>();
        var methodSymbol = method.FirstOrDefault(i => isAddOrAssignment ? i.ReturnType.IsIntegerType() : i.ReturnType.EQ(symbol));
        if (methodSymbol != null) {
          expression = BuildConversionExpression(methodSymbol, expression);
        }
      } else if (!isAddOrAssignment && IsNarrowedIntegerType(symbol)) {
        expression = GetCastToNumberExpression(expression, symbol, false);
      } else if (!isAddOrAssignment && IsCurChecked && symbol.SpecialType == SpecialType.System_Int32) {
        expression = ToCheckedArithmetic(expression);
      }
    }

    // An int's +, - or * in a checked context, which the core's checked functions do: an overflow throws.
    private bool IsCheckedIntArithmetic(ExpressionSyntax node) {
      return IsCurChecked && semanticModel_.GetTypeInfo(node).Type?.SpecialType == SpecialType.System_Int32
        && semanticModel_.GetSymbolInfo(node).Symbol is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator };
    }

    private static LuaExpressionSyntax BuildCheckedArithmetic(LuaExpressionSyntax left, string operatorToken, LuaExpressionSyntax right) {
      string name = operatorToken switch {
        LuaSyntaxNode.Tokens.Plus => "checkedAdd",
        LuaSyntaxNode.Tokens.Sub => "checkedSub",
        _ => "checkedMul",
      };
      return LuaIdentifierNameSyntax.System.MemberAccess(name).Invocation(left, right);
    }

    // The value of ++, -- or a compound assignment, x + 1 or x - y, as its checked call.
    private static LuaExpressionSyntax ToCheckedArithmetic(LuaExpressionSyntax value) {
      if (value is LuaParenthesizedExpressionSyntax parenthesized) {
        value = parenthesized.Expression;
      }
      if (value is LuaBinaryExpressionSyntax { OperatorToken: LuaSyntaxNode.Tokens.Plus or LuaSyntaxNode.Tokens.Sub or LuaSyntaxNode.Tokens.Multiply } binary) {
        return BuildCheckedArithmetic(binary.Left, binary.OperatorToken, binary.Right);
      }
      return value;
    }

    // C# makes the value of ++, -- and a compound assignment the variable's type, so a byte, sbyte, short or ushort wraps,
    // where a Lua number keeps the whole value.
    private static bool IsNarrowedIntegerType(ITypeSymbol type) {
      return type?.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16;
    }

    private LuaExpressionSyntax CheckNarrowedAssignment(SyntaxKind kind, ExpressionSyntax leftNode, LuaExpressionSyntax assignment) {
      if (kind is not (SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression or SyntaxKind.MultiplyAssignmentExpression
        or SyntaxKind.DivideAssignmentExpression or SyntaxKind.LeftShiftAssignmentExpression)) {
        return assignment;
      }

      var type = semanticModel_.GetTypeInfo(leftNode).Type;
      Func<LuaExpressionSyntax, LuaExpressionSyntax> narrow;
      if (IsNarrowedIntegerType(type)) {
        narrow = value => GetCastToNumberExpression(value, type, false);
      } else if (IsCurChecked && type?.SpecialType == SpecialType.System_Int32 && kind != SyntaxKind.DivideAssignmentExpression && kind != SyntaxKind.LeftShiftAssignmentExpression) {
        narrow = ToCheckedArithmetic;
      } else {
        return assignment;
      }

      switch (assignment) {
        case LuaAssignmentExpressionSyntax simple:
          return simple.Left.Assignment(narrow(simple.Right));
        case LuaPropertyAdapterExpressionSyntax property: {
          var arguments = property.ArgumentList.Arguments;
          arguments[arguments.Count - 1] = narrow(arguments[arguments.Count - 1]);
          return property;
        }
        default:
          return assignment;
      }
    }

    // The value ++ or -- gives the operand: one more or less, or what the type's own operator ++ or -- returns.
    private LuaExpressionSyntax BuildIncrementValue(ExpressionSyntax node, LuaExpressionSyntax value, string operatorToken) {
      if (IsUserDefinedOperator(node, out var methodSymbol)) {
        return GetUserDefinedOperatorExpression(methodSymbol, new Func<LuaExpressionSyntax>[] { () => value });
      }
      return value.Binary(operatorToken, LuaIdentifierNameSyntax.One);
    }

    private LuaSyntaxNode BuildPrefixUnaryExpression(bool isSingleLine, string operatorToken, LuaExpressionSyntax operand, PrefixUnaryExpressionSyntax node, bool isLocalVar = false) {
      var left = operand;
      CheckIncrementExpression(node.Operand, ref left, true);
      LuaExpressionSyntax binary = BuildIncrementValue(node, left, operatorToken);
      CheckIncrementExpression(node.Operand, ref binary, false);
      if (isSingleLine) {
        return operand.Assignment(binary);
      }

      if (isLocalVar) {
        CurBlock.Statements.Add(operand.Assignment(binary));
        return operand;
      }

      var temp = GetTempIdentifier();
      CurBlock.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, binary));
      CurBlock.Statements.Add(operand.Assignment(temp));
      return temp;
    }

    private LuaSyntaxNode BuildPropertyPrefixUnaryExpression(bool isSingleLine, string operatorToken, LuaPropertyAdapterExpressionSyntax get, LuaPropertyAdapterExpressionSyntax set, PrefixUnaryExpressionSyntax node) {
      set.IsGetOrAdd = false;
      LuaExpressionSyntax left = get;
      CheckIncrementExpression(node.Operand, ref left, true);
      LuaExpressionSyntax binary = BuildIncrementValue(node, left, operatorToken);
      CheckIncrementExpression(node.Operand, ref binary, false);
      if (isSingleLine) {
        set.ArgumentList.AddArgument(binary);
        return set;
      }

      var temp = GetTempIdentifier();
      CurBlock.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, binary));
      set.ArgumentList.AddArgument(temp);
      CurBlock.Statements.Add(set);
      return temp;
    }

    private LuaMemberAccessExpressionSyntax GetTempUnaryExpression(LuaMemberAccessExpressionSyntax memberAccess, out LuaLocalVariableDeclaratorSyntax localTemp) {
      var temp = GetTempIdentifier();
      localTemp = new LuaLocalVariableDeclaratorSyntax(temp, memberAccess.Expression);
      return temp.MemberAccess(memberAccess.Name, memberAccess.IsObjectColon);
    }

    private LuaPropertyAdapterExpressionSyntax GetTempPropertyUnaryExpression(LuaPropertyAdapterExpressionSyntax propertyAdapter, out LuaLocalVariableDeclaratorSyntax localTemp) {
      var temp = GetTempIdentifier();
      localTemp = new LuaLocalVariableDeclaratorSyntax(temp, propertyAdapter.Expression);
      var result = new LuaPropertyAdapterExpressionSyntax(temp, propertyAdapter.Name, propertyAdapter.IsObjectColon);
      result.ArgumentList.AddArguments(propertyAdapter.ArgumentList.Arguments);
      return result;
    }

    private bool IsNullablePrefixUnaryExpression(PrefixUnaryExpressionSyntax node, LuaExpressionSyntax operand, string operatorToken, out LuaExpressionSyntax result, LuaIdentifierNameSyntax method = null) {
      var type = semanticModel_.GetTypeInfo(node.Operand).Type;
      if (type.IsNullableType()) {
        var identifier = BuildNullableExpressionIdentifier(operand, new List<LuaExpressionSyntax>());
        result = operatorToken != null
          ? identifier.And(new LuaPrefixUnaryExpressionSyntax(identifier, operatorToken))
          : identifier.And(new LuaInvocationExpressionSyntax(method, identifier));
        return true;
      }
      result = null;
      return false;
    }

    public override LuaSyntaxNode VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node) {
      SyntaxKind kind = node.Kind();
      if (kind == SyntaxKind.IndexExpression) {
        var expression = VisitExpression(node.Operand);
        var v = semanticModel_.GetConstantValue(node.Operand);
        if (v.HasValue && (int)v.Value > 0) {
          return new LuaPrefixUnaryExpressionSyntax(expression, LuaSyntaxNode.Tokens.Sub);
        }
        return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Index, expression, LuaIdentifierNameSyntax.True);
      }

      if (kind is not (SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression) && IsUserDefinedOperator(node, out var methodSymbol)) {
        var type = semanticModel_.GetTypeInfo(node.Operand).Type;
        if (type != null && type.IsNullableType()) {
          var arguments = new List<Func<LuaExpressionSyntax>>();
          var identifiers = new List<LuaExpressionSyntax>();
          arguments.Add(() => BuildNullableExpressionIdentifier(node.Operand, identifiers));
          var operatorExpression = GetUserDefinedOperatorExpression(methodSymbol, arguments);
          return identifiers.First().And(operatorExpression);
        }
        return GetUserDefinedOperatorExpression(methodSymbol, node.Operand);
      }

      LuaExpressionSyntax operand;
      if (kind is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression) {
        // The object and the index are taken once, as the operand is read and written.
        operand = VisitTarget(node.Operand, null);
        stableTargets_.Remove(node.Operand);
      } else {
        operand = VisitExpression(node.Operand);
      }
      switch (kind) {
        case SyntaxKind.PreIncrementExpression:
        case SyntaxKind.PreDecrementExpression: {
          bool isSingleLine = IsSingleLineUnary(node);
          string operatorToken = kind == SyntaxKind.PreIncrementExpression ? LuaSyntaxNode.Tokens.Plus : LuaSyntaxNode.Tokens.Sub;
          switch (operand)
          {
            case LuaMemberAccessExpressionSyntax memberAccess:
            {
              if (memberAccess.Expression != LuaIdentifierNameSyntax.This && !IsTargetTemp(memberAccess.Expression)) {
                memberAccess = GetTempUnaryExpression(memberAccess, out var localTemp);
                CurBlock.Statements.Add(localTemp);
              }
              return BuildPrefixUnaryExpression(isSingleLine, operatorToken, memberAccess, node);
            }
            case LuaPropertyAdapterExpressionSyntax propertyAdapter when propertyAdapter.Expression != null && !IsTargetTemp(propertyAdapter.Expression):
            {
              var getAdapter = GetTempPropertyUnaryExpression(propertyAdapter, out var localTemp);
              CurBlock.Statements.Add(localTemp);
              return BuildPropertyPrefixUnaryExpression(isSingleLine, operatorToken, getAdapter, getAdapter.GetClone(), node);
            }
            case LuaPropertyAdapterExpressionSyntax propertyAdapter:
              return BuildPropertyPrefixUnaryExpression(isSingleLine, operatorToken, propertyAdapter, propertyAdapter.GetClone(), node);
          }

          bool isLocalVar = false;
          if (!isSingleLine) {
            SymbolKind symbolKind = semanticModel_.GetSymbolInfo(node.Operand).Symbol.Kind;
            if (symbolKind is SymbolKind.Parameter or SymbolKind.Local) {
              isLocalVar = true;
            }
          }
          return BuildPrefixUnaryExpression(isSingleLine, operatorToken, operand, node, isLocalVar);
        }
        case SyntaxKind.PointerIndirectionExpression: {
          var identifier = new LuaPropertyOrEventIdentifierNameSyntax(true, LuaIdentifierNameSyntax.Empty);
          return new LuaPropertyAdapterExpressionSyntax(operand, identifier, true);
        }
        case SyntaxKind.BitwiseNotExpression: {
          if (IsLuaClassic) {
            if (IsNullablePrefixUnaryExpression(node, operand, null, out var result, LuaIdentifierNameSyntax.BitNot)) {
              return result;
            }
            return LuaIdentifierNameSyntax.BitNot.Invocation(operand);
          } else if (IsPreventDebug && IsNullablePrefixUnaryExpression(node, operand, LuaSyntaxNode.Tokens.BitNot, out var result)) {
            return result;
          }
          break;
        }
        case SyntaxKind.UnaryPlusExpression: {
          return operand;
        }
        case SyntaxKind.UnaryMinusExpression: {
          if (operand is LuaLiteralExpressionSyntax {Text: "0"}) {
            return operand;
          }
          if (semanticModel_.GetConstantValue(node) is { HasValue: true, Value: int.MinValue or (long)int.MinValue }) {
            return IntMinimumLiteral;
          }
          if (IsCheckedIntArithmetic(node)) {
            return LuaIdentifierNameSyntax.System.MemberAccess("checkedNeg").Invocation(operand);
          }
          if (IsPreventDebug && IsNullablePrefixUnaryExpression(node, operand, LuaSyntaxNode.Tokens.Sub, out var result)) {
            return result;
          }
          break;
        }
        case SyntaxKind.LogicalNotExpression: {
          var symbol = semanticModel_.GetTypeInfo(node.Operand).Type;
          if (symbol != null && symbol.IsNullableType() && symbol.IsBoolType()) {
            var temp = GetTempIdentifier();
            CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
            var identifier = BuildNullableExpressionIdentifier(operand, new List<LuaExpressionSyntax>());
            var ifStatement = new LuaIfStatementSyntax(identifier.NotEquals(LuaIdentifierNameSyntax.Nil));
            ifStatement.Body.AddStatement(temp.Assignment(new LuaPrefixUnaryExpressionSyntax(identifier, LuaSyntaxNode.Tokens.Not)));
            CurBlock.AddStatement(ifStatement);
            return temp;
          }
          break;
        }
      }

      var unaryExpression = new LuaPrefixUnaryExpressionSyntax(operand, GetOperatorToken(node.OperatorToken));
      return unaryExpression;
    }

    private LuaSyntaxNode BuildPostfixUnaryExpression(bool isSingleLine, string operatorToken, LuaExpressionSyntax operand, PostfixUnaryExpressionSyntax node) {
      if (isSingleLine) {
        var left = operand;
        CheckIncrementExpression(node.Operand, ref left, true);
        LuaExpressionSyntax binary = BuildIncrementValue(node, left, operatorToken);
        CheckIncrementExpression(node.Operand, ref binary, false);
        return operand.Assignment(binary);
      } else {
        var temp = GetTempIdentifier();
        CurBlock.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, operand));
        LuaExpressionSyntax left = temp;
        CheckIncrementExpression(node.Operand, ref left, true);
        LuaExpressionSyntax binary = BuildIncrementValue(node, left, operatorToken);
        CheckIncrementExpression(node.Operand, ref binary, false);
        CurBlock.Statements.Add(operand.Assignment(binary));
        return temp;
      }
    }

    private LuaSyntaxNode BuildPropertyPostfixUnaryExpression(bool isSingleLine, string operatorToken, LuaPropertyAdapterExpressionSyntax get, LuaPropertyAdapterExpressionSyntax set, PostfixUnaryExpressionSyntax node) {
      set.IsGetOrAdd = false;
      if (isSingleLine) {
        LuaExpressionSyntax left = get;
        CheckIncrementExpression(node.Operand, ref left, true);
        LuaExpressionSyntax binary = BuildIncrementValue(node, left, operatorToken);
        CheckIncrementExpression(node.Operand, ref binary, false);
        set.ArgumentList.AddArgument(binary);
        return set;
      } else {
        var temp = GetTempIdentifier();
        CurBlock.Statements.Add(new LuaLocalVariableDeclaratorSyntax(temp, get));
        LuaExpressionSyntax left = temp;
        CheckIncrementExpression(node.Operand, ref left, true);
        LuaExpressionSyntax binary = BuildIncrementValue(node, left, operatorToken);
        CheckIncrementExpression(node.Operand, ref binary, false);
        set.ArgumentList.AddArgument(binary);
        CurBlock.AddStatement(set);
        return temp;
      }
    }

    public override LuaSyntaxNode VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node) {
      SyntaxKind kind = node.Kind();
      LuaExpressionSyntax operand;
      if (kind is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression) {
        // The object and the index are taken once, as the operand is read and written.
        operand = VisitTarget(node.Operand, null, false);
        stableTargets_.Remove(node.Operand);
      } else {
        operand = node.Operand.AcceptExpression(this);
      }
      if (kind == SyntaxKind.SuppressNullableWarningExpression) {
        return operand;
      }

      Contract.Assert(kind is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression);
      bool isSingleLine = IsSingleLineUnary(node);
      string operatorToken = kind == SyntaxKind.PostIncrementExpression ? LuaSyntaxNode.Tokens.Plus : LuaSyntaxNode.Tokens.Sub;
      switch (operand)
      {
        case LuaMemberAccessExpressionSyntax memberAccess:
        {
          if (memberAccess.Expression != LuaIdentifierNameSyntax.This && !IsTargetTemp(memberAccess.Expression)) {
            memberAccess = GetTempUnaryExpression(memberAccess, out var localTemp);
            CurBlock.Statements.Add(localTemp);
          }
          return BuildPostfixUnaryExpression(isSingleLine, operatorToken, memberAccess, node);
        }
        case LuaPropertyAdapterExpressionSyntax propertyAdapter when propertyAdapter.Expression != null && !IsTargetTemp(propertyAdapter.Expression):
        {
          var getAdapter = GetTempPropertyUnaryExpression(propertyAdapter, out var localTemp);
          CurBlock.Statements.Add(localTemp);
          return BuildPropertyPostfixUnaryExpression(isSingleLine, operatorToken, getAdapter, getAdapter.GetClone(), node);
        }
        case LuaPropertyAdapterExpressionSyntax propertyAdapter:
          return BuildPropertyPostfixUnaryExpression(isSingleLine, operatorToken, propertyAdapter, propertyAdapter.GetClone(), node);
        default:
          return BuildPostfixUnaryExpression(isSingleLine, operatorToken, operand, node);
      }
    }

    public override LuaSyntaxNode VisitContinueStatement(ContinueStatementSyntax node) {
      return BuildContinueAdapter(node);
    }

    // A continue at the place of node: continue = true, then a break, or a return false out of a try's or a using's function.
    private LuaContinueAdapterStatementSyntax BuildContinueAdapter(SyntaxNode node) {
      return new LuaContinueAdapterStatementSyntax(IsLoopExitInFunction(node, true));
    }

    private static bool IsLastBreakStatement(LuaStatementSyntax lastStatement) {
      if (lastStatement == LuaBreakStatementSyntax.Instance) {
        return true;
      }

      switch (lastStatement)
      {
        case LuaContinueAdapterStatementSyntax:
        case LuaLabeledStatement labeledStatement when IsLastBreakStatement(labeledStatement.Statement):
          return true;
        default:
          return false;
      }
    }

    private void VisitLoopBody(StatementSyntax bodyStatement, LuaBlockSyntax block) {
      bool hasContinue = IsContinueExists(bodyStatement);
      if (hasContinue) {
        // http://lua-users.org/wiki/ContinueProposal
        var continueIdentifier = LuaIdentifierNameSyntax.Continue;
        block.Statements.Add(new LuaLocalVariableDeclaratorSyntax(continueIdentifier));
        LuaRepeatStatementSyntax repeatStatement = new LuaRepeatStatementSyntax(LuaIdentifierNameSyntax.One);
        WriteStatementOrBlock(bodyStatement, repeatStatement.Body);
        // A comment after the last return or break is not a statement: continue = true after a return is a Lua syntax error.
        var lastStatement = repeatStatement.Body.Statements.LastOrDefault(i => !i.IsNoCode()) ?? repeatStatement.Body.Statements.Last();
        bool isLastFinal = lastStatement is LuaBaseReturnStatementSyntax || IsLastBreakStatement(lastStatement);
        if (!isLastFinal) {
          repeatStatement.Body.Statements.Add(continueIdentifier.Assignment(LuaIdentifierNameSyntax.True));
        }
        block.Statements.Add(repeatStatement);
        LuaIfStatementSyntax ifStatement = new LuaIfStatementSyntax(new LuaPrefixUnaryExpressionSyntax(continueIdentifier, LuaSyntaxNode.Tokens.Not));
        ifStatement.Body.Statements.Add(LuaBreakStatementSyntax.Instance);
        block.Statements.Add(ifStatement);
      } else {
        WriteStatementOrBlock(bodyStatement, block);
      }
    }

    private void CheckForeachCast(LuaIdentifierNameSyntax identifier, ForEachStatementSyntax node, LuaForInStatementSyntax forInStatement, bool isAsync) {
      var sourceType = semanticModel_.GetTypeInfo(node.Expression).Type;
      var targetType = semanticModel_.GetTypeInfo(node.Type).Type;
      bool hasCast = false;
      var elementType = !isAsync ? sourceType.GetIEnumerableElementType() : sourceType.GetIAsyncEnumerableElementType();
      if (elementType != null) {
        if (elementType.IsCastIntegerType() && targetType.IsDoubleOrFloatType(false)) {
          // The integers of the collection are taken as floats, which Lua does not do on its own.
          forInStatement.Body.AddStatement(identifier.Assignment(BuildFloatFromIntegerExpression(identifier)));
        } else if (!elementType.EQ(targetType) && !elementType.Is(targetType)) {
          hasCast = true;
        }
      } else {
        if (targetType.SpecialType != SpecialType.System_Object) {
          hasCast = true;
        }
      }
      if (hasCast && !IsIgnoredClass(targetType)) {
        var cast = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Cast, GetTypeName(targetType), identifier);
        forInStatement.Body.AddStatement(identifier.Assignment(cast));
      }
    }

    // Whether a foreach disposes its enumerator: when it can be left early (a break of its own, a return or a yield break)
    // and what it loops over may be an iterator (an interface, or a type of the code's own). C# disposes the enumerator
    // then, and an iterator runs the finally blocks it is inside; a loop over the framework's collections is written as it
    // was.
    private bool IsForeachDisposing(CommonForEachStatementSyntax node) {
      if (node.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword)) {
        return false;
      }
      var type = semanticModel_.GetTypeInfo(node.Expression).Type;
      if (type == null) {
        return false;
      }
      if (type.TypeKind != TypeKind.Interface) {
        var getEnumerator = semanticModel_.GetForEachStatementInfo(node).GetEnumeratorMethod;
        if (getEnumerator == null || getEnumerator.ContainingType.DeclaringSyntaxReferences.IsEmpty) {
          return false;
        }
      }
      var descendants = node.Statement.DescendantNodesAndSelf(i => i is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));
      foreach (var descendant in descendants) {
        switch (descendant) {
          case ReturnStatementSyntax:
          case YieldStatementSyntax yield when yield.IsKind(SyntaxKind.YieldBreakStatement):
            return true;
          case BreakStatementSyntax: {
            var owner = descendant.Ancestors().First(i => i is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax);
            if (owner == node) {
              return true;
            }
            break;
          }
        }
      }
      return false;
    }

    // The loop of a foreach that disposes its enumerator: what each gives is kept in locals of the do block, and the
    // enumerator is disposed after the loop and, through foreachEnumerators_, before a return inside it.
    private LuaForInStatementSyntax BuildDisposingForIn(LuaIdentifierNameSyntax identifier, LuaExpressionSyntax expression, LuaBlockStatementSyntax block, out LuaIdentifierNameSyntax enumerator) {
      var iterator = GetTempIdentifier();
      enumerator = GetTempIdentifier();
      var start = GetTempIdentifier();
      var names = new[] { iterator, enumerator, start };
      block.AddStatement(new LuaLocalVariablesSyntax(names, new[] { new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Each, expression) }));
      return new LuaForInStatementSyntax(identifier, new LuaSequenceListExpressionSyntax(names));
    }

    private void VisitDisposingLoopBody(StatementSyntax bodyStatement, LuaBlockSyntax body, LuaIdentifierNameSyntax enumerator) {
      if (enumerator == null) {
        VisitLoopBody(bodyStatement, body);
      } else {
        foreachEnumerators_.Push((CurMethodInfoOrNull, enumerator));
        VisitLoopBody(bodyStatement, body);
        foreachEnumerators_.Pop();
      }
    }

    private LuaStatementSyntax EndDisposingForIn(LuaForInStatementSyntax forInStatement, LuaBlockStatementSyntax block, LuaIdentifierNameSyntax enumerator) {
      if (block == null) {
        return forInStatement;
      }
      block.AddStatement(forInStatement);
      block.AddStatement(new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Dispose, enumerator));
      PopBlock();
      return block;
    }

    // A return or yield break inside foreach loops that dispose their enumerators disposes them, the innermost first, after
    // the values it gives are worked out.
    private LuaStatementSyntax DisposeForeachEnumerators(LuaStatementSyntax statement) {
      if (foreachEnumerators_.Count == 0 || statement is not LuaReturnStatementSyntax returnStatement) {
        return statement;
      }
      var method = CurMethodInfoOrNull;
      var enumerators = foreachEnumerators_.Where(i => i.Method == method).Select(i => i.Enumerator).ToList();
      if (enumerators.Count == 0) {
        return statement;
      }
      if (returnStatement.Expressions.Count == 0) {
        var statements = new LuaStatementListSyntax();
        foreach (var enumerator in enumerators) {
          statements.Statements.Add(new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Dispose, enumerator));
        }
        statements.Statements.Add(returnStatement);
        return statements;
      }
      IEnumerable<LuaExpressionSyntax> values = returnStatement.Expressions;
      foreach (var enumerator in enumerators) {
        var invocation = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.DisposeOf, enumerator);
        invocation.AddArguments(values);
        values = new[] { invocation };
      }
      return new LuaReturnStatementSyntax(values);
    }

    public override LuaSyntaxNode VisitForEachStatement(ForEachStatementSyntax node) {
      LuaIdentifierNameSyntax identifier = node.Identifier.ValueText;
      CheckLocalVariableName(ref identifier, node);
      var expression = node.Expression.AcceptExpression(this);
      bool isAsync = node.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword);
      LuaBlockStatementSyntax block = null;
      LuaIdentifierNameSyntax enumerator = null;
      LuaForInStatementSyntax forInStatement;
      if (IsForeachDisposing(node)) {
        block = new LuaBlockStatementSyntax();
        PushBlock(block);
        forInStatement = BuildDisposingForIn(identifier, expression, block, out enumerator);
      } else {
        forInStatement = new LuaForInStatementSyntax(identifier, expression, isAsync);
      }
      CheckForeachCast(identifier, node, forInStatement, isAsync);
      VisitDisposingLoopBody(node.Statement, forInStatement.Body, enumerator);
      return EndDisposingForIn(forInStatement, block, enumerator);
    }

    public override LuaSyntaxNode VisitForEachVariableStatement(ForEachVariableStatementSyntax node) {
      var temp = GetTempIdentifier();
      var expression = node.Expression.AcceptExpression(this);
      LuaBlockStatementSyntax block = null;
      LuaIdentifierNameSyntax enumerator = null;
      LuaForInStatementSyntax forInStatement;
      if (IsForeachDisposing(node)) {
        block = new LuaBlockStatementSyntax();
        PushBlock(block);
        forInStatement = BuildDisposingForIn(temp, expression, block, out enumerator);
      } else {
        forInStatement = new LuaForInStatementSyntax(temp, expression);
      }
      var left = node.Variable.AcceptExpression(this);
      var sourceType = semanticModel_.GetTypeInfo(node.Expression).Type;
      var elementType = sourceType.GetIEnumerableElementType();
      var right = BuildDeconstructExpression(elementType, temp, node.Expression);
      forInStatement.Body.AddStatement(left.Assignment(right));
      VisitDisposingLoopBody(node.Statement, forInStatement.Body, enumerator);
      return EndDisposingForIn(forInStatement, block, enumerator);
    }

    private LuaWhileStatementSyntax BuildWhileStatement(ExpressionSyntax nodeCondition, StatementSyntax nodeStatement) {
      LuaBlockSyntax conditionBody = new LuaBlockSyntax();
      PushBlock(conditionBody);
      var condition = nodeCondition != null ? VisitCondition(nodeCondition) : LuaIdentifierNameSyntax.True;
      PopBlock();

      LuaWhileStatementSyntax whileStatement;
      if (conditionBody.Statements.Count == 0) {
        whileStatement = new LuaWhileStatementSyntax(condition);
      } else {
        whileStatement = new LuaWhileStatementSyntax(LuaIdentifierNameSyntax.True);
        if (condition is LuaBinaryExpressionSyntax) {
          condition = condition.Parenthesized();
        }
        LuaIfStatementSyntax ifStatement = new LuaIfStatementSyntax(new LuaPrefixUnaryExpressionSyntax(condition, LuaSyntaxNode.Tokens.Not));
        ifStatement.Body.AddStatement(LuaBreakStatementSyntax.Instance);
        whileStatement.Body.Statements.AddRange(conditionBody.Statements);
        whileStatement.Body.Statements.Add(ifStatement);
      }
      VisitLoopBody(nodeStatement, whileStatement.Body);
      return whileStatement;
    }

    public override LuaSyntaxNode VisitWhileStatement(WhileStatementSyntax node) {
      return BuildWhileStatement(node.Condition, node.Statement);
    }

    public override LuaSyntaxNode VisitForStatement(ForStatementSyntax node) {
      var numericalForStatement = GetNumericalForStatement(node);
      if (numericalForStatement != null) {
        return numericalForStatement;
      }

      LuaBlockSyntax forBlock = new LuaBlockStatementSyntax();
      PushBlock(forBlock);

      if (node.Declaration != null) {
        forBlock.AddStatement(node.Declaration.Accept<LuaVariableDeclarationSyntax>(this));
      }
      var initializers = node.Initializers.Select(i => i.AcceptExpression(this));
      forBlock.AddStatements(initializers);

      var whileStatement = BuildWhileStatement(node.Condition, node.Statement);
      PushBlock(whileStatement.Body);
      var incrementors = node.Incrementors.Select(i => i.AcceptExpression(this));
      whileStatement.Body.AddStatements(incrementors);
      PopBlock();

      forBlock.Statements.Add(whileStatement);
      PopBlock();

      return forBlock;
    }

    public override LuaSyntaxNode VisitDoStatement(DoStatementSyntax node) {
      LuaBlockSyntax body = new LuaBlockSyntax();
      PushBlock(body);
      VisitLoopBody(node.Statement, body);
      var condition = VisitCondition(node.Condition);
      if (node.Condition is BinaryExpressionSyntax) {
        condition = condition.Parenthesized();
      }
      var newCondition = new LuaPrefixUnaryExpressionSyntax(condition, LuaSyntaxNode.Tokens.Not);
      PopBlock();
      return new LuaRepeatStatementSyntax(newCondition, body);
    }

    public override LuaSyntaxNode VisitYieldStatement(YieldStatementSyntax node) {
      var curMethod = CurMethodInfoOrNull;
      curMethod.HasYield = true;
      if (node.IsKind(SyntaxKind.YieldBreakStatement)) {
        return DisposeForeachEnumerators(new LuaReturnStatementSyntax());
      }

      string yieldToken = node!.YieldKeyword.ValueText;
      var expression = VisitExpression(node.Expression);
      LuaExpressionSyntax targetMethod = curMethod.Symbol.IsAsync
        ? LuaIdentifierNameSyntax.Async.MemberAccess(yieldToken, true)
        : LuaIdentifierNameSyntax.System.MemberAccess(yieldToken);
      return new LuaExpressionStatementSyntax(targetMethod.Invocation(expression));
    }

    public override LuaSyntaxNode VisitParenthesizedExpression(ParenthesizedExpressionSyntax node) {
      var expression = node.Expression.AcceptExpression(this);
      if (expression is LuaIdentifierNameSyntax or LuaMemberAccessExpressionSyntax) {
        return expression;
      }

      CheckPrevIsInvokeStatement(node);
      return expression.Parenthesized();
    }

    /// <summary>
    /// http://lua-users.org/wiki/TernaryOperator
    /// </summary>
    public override LuaSyntaxNode VisitConditionalExpression(ConditionalExpressionSyntax node) {
      bool mayBeNullOrFalse = MayBeNullOrFalse(node.WhenTrue);
      if (mayBeNullOrFalse) {
        var temp = GetTempIdentifier();
        var condition = VisitCondition(node.Condition);
        LuaIfStatementSyntax ifStatement = new LuaIfStatementSyntax(condition);
        PushBlock(ifStatement.Body);
        var whenTrue = VisitExpression(node.WhenTrue);
        PopBlock();
        ifStatement.Body.AddStatement(temp.Assignment(whenTrue));

        LuaElseClauseSyntax elseClause = new LuaElseClauseSyntax();
        PushBlock(elseClause.Body);
        var whenFalse = VisitExpression(node.WhenFalse);
        PopBlock();
        elseClause.Body.AddStatement(temp.Assignment(whenFalse));

        ifStatement.Else = elseClause;
        CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
        CurBlock.AddStatement(ifStatement);
        return temp;
      } else {
        LuaExpressionSyntax Parenthesized(LuaExpressionSyntax expression) {
          return expression is LuaBinaryExpressionSyntax ? expression.Parenthesized() : expression;
        }

        LuaExpressionSyntax Accept(ExpressionSyntax expressionNode) => Parenthesized(VisitExpression(expressionNode));

        // A branch that needs statements of its own, such as a call with an out argument, runs them only when it is
        // taken: the conditional is then an if. The temporary is taken before the branches, whose own are given back.
        var condition = Parenthesized(VisitCondition(node.Condition));
        var temp = GetTempIdentifier();
        var ifStatement = new LuaIfStatementSyntax(condition);
        PushBlock(ifStatement.Body);
        var whenTrue = Accept(node.WhenTrue);
        PopBlock();
        var elseClause = new LuaElseClauseSyntax();
        PushBlock(elseClause.Body);
        var whenFalse = Accept(node.WhenFalse);
        PopBlock();
        if (ifStatement.Body.Statements.Count == 0 && elseClause.Body.Statements.Count == 0) {
          PopTempCount(1);
          return condition.And(whenTrue).Or(whenFalse);
        }

        ifStatement.Body.AddStatement(temp.Assignment(whenTrue));
        elseClause.Body.AddStatement(temp.Assignment(whenFalse));
        ifStatement.Else = elseClause;
        CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(temp));
        CurBlock.AddStatement(ifStatement);
        return temp;
      }
    }

    public override LuaSyntaxNode VisitGotoStatement(GotoStatementSyntax node) {
      if (node.CaseOrDefaultKeyword.IsKind(SyntaxKind.CaseKeyword)) {
        const string kCaseLabel = "caseLabel";
        var switchStatement = switches_.Peek();
        int caseIndex = GetCaseLabelIndex(node);
        var labelIdentifier = switchStatement.CaseLabels.GetOrDefault(caseIndex);
        if (labelIdentifier == null) {
          string uniqueName = GetUniqueIdentifier(kCaseLabel + caseIndex, node);
          labelIdentifier = uniqueName;
          switchStatement.CaseLabels.Add(caseIndex, labelIdentifier);
        }
        return new LuaGotoCaseAdapterStatement(labelIdentifier);
      }

      if (node.CaseOrDefaultKeyword.IsKind(SyntaxKind.DefaultKeyword)) {
        const string kDefaultLabel = "defaultLabel";
        var switchStatement = switches_.Peek();
        switchStatement.DefaultLabel ??= GetUniqueIdentifier(kDefaultLabel, node);
        return new LuaGotoCaseAdapterStatement(switchStatement.DefaultLabel);
      }

      if (node.Expression is IdentifierNameSyntax labelName) {
        return new LuaGotoStatement(GetLabelName(labelName.Identifier.ValueText, node));
      }
      var identifier = node.Expression.Accept<LuaIdentifierNameSyntax>(this);
      return new LuaGotoStatement(identifier);
    }

    public override LuaSyntaxNode VisitLabeledStatement(LabeledStatementSyntax node) {
      string label = GetLabelName(node.Identifier.ValueText, node);
      CheckLabelJumpLocalVariables(label);
      var luaStatement = node.Statement.Accept<LuaStatementSyntax>(this);
      return new LuaLabeledStatement(label, luaStatement);
    }

    private void CheckLabelJumpLocalVariables(string label) {
      var jumpLocalVariables = new List<LuaIdentifierNameSyntax>();
      var luaBlock = CurBlock;
      int begin = luaBlock.Statements.FindIndex(i => IsGotoStatementExists(i, label));
      if (begin != -1) {
        int end = luaBlock.Statements.Count;
        for (int i = begin + 1; i < end; ++i) {
          var statement = luaBlock.Statements[i];
          if (statement is LuaLocalDeclarationStatementSyntax declaration) {
            LuaStatementSyntax replace = null;
            if (declaration.Declaration is LuaVariableListDeclarationSyntax variableList) {
              var multipleAssignment = new LuaMultipleAssignmentExpressionSyntax();
              foreach (var variable in variableList.Variables) {
                jumpLocalVariables.Add(variable.Identifier);
                if (variable.Initializer != null) {
                  multipleAssignment.Lefts.Add(variable.Identifier);
                  multipleAssignment.Rights.Add(variable.Initializer.Value);
                }
              }
              replace = multipleAssignment;
            } else if (declaration.Declaration is LuaLocalVariablesSyntax localVariables) {
              Contract.Assert(localVariables.Initializer == null);
              jumpLocalVariables.AddRange(localVariables.Variables);
              replace = LuaStatementSyntax.Empty;
            } else {
              Contract.Assert(false);
            }
            luaBlock.Statements[i] = replace;
          } else if (statement is LuaLocalVariableDeclaratorSyntax localVariable) {
            jumpLocalVariables.Add(localVariable.Declarator.Identifier);
            if (localVariable.Declarator.Initializer != null) {
              luaBlock.Statements[i] = new LuaAssignmentExpressionSyntax(localVariable.Declarator.Identifier, localVariable.Declarator.Initializer.Value);
            } else {
              luaBlock.Statements[i] = LuaStatementSyntax.Empty;
            }
          }
        }

        if (jumpLocalVariables.Count > 0) {
          luaBlock.Statements.Insert(0, new LuaLocalVariablesSyntax(jumpLocalVariables));
        }
      }
    }

    public override LuaSyntaxNode VisitEmptyStatement(EmptyStatementSyntax node) {
      return LuaStatementSyntax.Empty;
    }

    private LuaExpressionSyntax BuildEnumCastExpression(LuaExpressionSyntax expression, ITypeSymbol originalType, ITypeSymbol targetType) {
      if (targetType.TypeKind == TypeKind.Enum) {
        LuaExpressionSyntax result = null;
        var targetEnumUnderlyingType = ((INamedTypeSymbol)targetType).EnumUnderlyingType;
        if (originalType.TypeKind == TypeKind.Enum || originalType.IsCastIntegerType()) {
          var originalIntegerType = originalType.TypeKind == TypeKind.Enum ? ((INamedTypeSymbol)originalType).EnumUnderlyingType : originalType;
          result = targetEnumUnderlyingType.IsNumberTypeAssignableFrom(originalIntegerType)
            ? expression
            : GetCastToNumberExpression(expression, targetEnumUnderlyingType, false);
        } else if (originalType.IsDoubleOrFloatType(false)) {
          result = GetCastToNumberExpression(expression, targetEnumUnderlyingType, true);
        }
        if (result != null) {
          if (!generator_.IsConstantEnum(targetType) && !originalType.EQ(targetType)) {
            result = GetTypeName(targetType).Invocation(expression);
          }
          return result;
        }
      } else if (originalType.TypeKind == TypeKind.Enum) {
        var originalEnumUnderlyingType = ((INamedTypeSymbol)originalType).EnumUnderlyingType;
        if (targetType.IsCastIntegerType()) {
          if (!generator_.IsConstantEnum(originalType)) {
            return GetEnumNoConstantToNumberExpression(expression, targetType);
          }

          if (targetType.IsNumberTypeAssignableFrom(originalEnumUnderlyingType)) {
            return expression;
          }
          return GetCastToNumberExpression(expression, targetType, false);
        }

        // An enum made a float or double is a float in Lua too, as an integer made one is.
        if (targetType.IsDoubleOrFloatType(false)) {
          var number = generator_.IsConstantEnum(originalType) ? expression : GetEnumNoConstantToNumberExpression(expression, originalEnumUnderlyingType);
          return BuildFloatFromIntegerExpression(number);
        }
      }

      return null;
    }

    private LuaExpressionSyntax BuildNumberCastExpression(LuaExpressionSyntax expression, ITypeSymbol originalType, ITypeSymbol targetType) {
      if (targetType.IsCastIntegerType()) {
        if (originalType.IsCastIntegerType()) {
          if (targetType.IsNumberTypeAssignableFrom(originalType)) {
            return expression;
          }
          return GetCastToNumberExpression(expression, targetType, false);
        }

        if (originalType.IsDoubleOrFloatType(false)) {
          return GetCastToNumberExpression(expression, targetType, true);
        }
      } else if (originalType.IsCastIntegerType()) {
        if (targetType.IsDoubleOrFloatType(false)) {
          return BuildFloatFromIntegerExpression(expression);
        }
      } else if (targetType.SpecialType == SpecialType.System_Single && originalType.SpecialType == SpecialType.System_Double) {
        return GetCastToNumberExpression(expression, targetType, true);
      }
      return null;
    }

    private LuaExpressionSyntax BuildEnumAndNumberCastExpression(LuaExpressionSyntax expression, ITypeSymbol originalType, ITypeSymbol targetType) {
      return BuildEnumCastExpression(expression, originalType, targetType) ?? BuildNumberCastExpression(expression, originalType, targetType);
    }

    private LuaExpressionSyntax BuildNullableCastExpression(LuaExpressionSyntax expression, ITypeSymbol originalType, ITypeSymbol targetType) {
      var targetNullableElementType = targetType.NullableElementType();
      var originalNullableElementType = originalType.NullableElementType();
      if (targetNullableElementType != null) {
        if (originalNullableElementType != null) {
          bool isIdentifier = false;
          LuaIdentifierNameSyntax identifier;
          if (expression is LuaIdentifierNameSyntax identifierName) {
            identifier = identifierName;
            isIdentifier = true;
          } else {
            identifier = GetTempIdentifier();
          }
          var castExpression = BuildEnumAndNumberCastExpression(identifier, originalNullableElementType, targetNullableElementType);
          if (castExpression != null) {
            if (castExpression == identifier) {
              return expression;
            }
            if (!isIdentifier) {
              CurBlock.AddStatement(new LuaLocalVariableDeclaratorSyntax(identifier, expression));
            }
            return identifier.And(castExpression);
          }
        } else {
          return BuildEnumAndNumberCastExpression(expression, originalType, targetNullableElementType);
        }
      } else if (originalNullableElementType != null) {
        var explicitMethod = (IMethodSymbol)originalType.GetMembers("op_Explicit").First();
        expression = BuildConversionExpression(explicitMethod, expression);
        return BuildEnumAndNumberCastExpression(expression, originalNullableElementType, targetType);
      }
      return null;
    }

    public override LuaSyntaxNode VisitCastExpression(CastExpressionSyntax node) {
      var constExpression = GetConstExpression(node);
      if (constExpression != null) {
        return constExpression;
      }

      var targetType = semanticModel_.GetTypeInfo(node.Type).Type;
      Contract.Assert(targetType != null);
      var expression = node.Expression.AcceptExpression(this);
      if (targetType.SpecialType == SpecialType.System_Object || targetType.Kind == SymbolKind.DynamicType) {
        return expression;
      }

      var originalType = semanticModel_.GetTypeInfo(node.Expression).Type;
      if (originalType == null) {
        Contract.Assert(targetType.IsDelegateType());
        return expression;
      }

      if (originalType.Is(targetType) || IsIgnoredClass(targetType)) {
        return expression;
      }

      var result = BuildEnumAndNumberCastExpression(expression, originalType, targetType);
      if (result != null) {
        return result;
      }

      result = BuildNullableCastExpression(expression, originalType, targetType);
      if (result != null) {
        return result;
      }

      var explicitSymbol = (IMethodSymbol)semanticModel_.GetSymbolInfo(node).Symbol;
      if (explicitSymbol != null) {
        CheckUserConversionFloatArgument(node.Expression, explicitSymbol, ref expression);
        return BuildConversionExpression(explicitSymbol, expression);
      }

      return BuildCastExpression(targetType, expression);
    }

    // A class marked @CSharpLua.Ignore is given by someone else, such as the type of a game's own values (userdata), which
    // carry no CSharp.lua class to check, so a cast to one checks nothing.
    private bool IsIgnoredClass(ITypeSymbol type) {
      return type.TypeKind == TypeKind.Class
        && type.DeclaringSyntaxReferences.Any(i => generator_.HasCSharpLuaAttribute(i.GetSyntax(), LuaDocumentStatement.AttributeFlags.Ignore));
    }

    private LuaExpressionSyntax BuildCastExpression(ITypeSymbol type, LuaExpressionSyntax expression) {
      var typeExpression = GetTypeName(type.IsNullableType() ? type.NullableElementType() : type);
      var invocation = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Cast, typeExpression, expression);
      if (type.IsNullableType()) {
        invocation.AddArgument(LuaIdentifierNameSyntax.True);
      }
      return invocation;
    }

    private LuaExpressionSyntax GetEnumNoConstantToNumberExpression(LuaExpressionSyntax expression, ITypeSymbol targetType) {
      string methodName = "System.Convert.To" + targetType.Name;
      return new LuaInvocationExpressionSyntax(methodName, expression);
    }

    private LuaExpressionSyntax GetCastToNumberExpression(LuaExpressionSyntax expression, ITypeSymbol targetType, bool isFromFloat) {
      if (expression is LuaParenthesizedExpressionSyntax parenthesizedExpression) {
        expression = parenthesizedExpression.Expression;
      }
      string name = (isFromFloat ? "To" : "to") + (targetType.SpecialType == SpecialType.System_Char ? "UInt16" : targetType.Name);
      var invocation = LuaIdentifierNameSyntax.System.MemberAccess(name).Invocation(expression);
      if (IsCurChecked) {
        invocation.AddArgument(LuaIdentifierNameSyntax.True);
      }
      return invocation;
    }

    public override LuaSyntaxNode VisitCheckedStatement(CheckedStatementSyntax node) {
      bool isChecked = node.Keyword.IsKind(SyntaxKind.CheckedKeyword);
      PushChecked(isChecked);
      var statements = new LuaStatementListSyntax();
      statements.Statements.Add(new LuaShortCommentStatement(" " + node.Keyword.ValueText));
      var block = node.Block.Accept<LuaStatementSyntax>(this);
      statements.Statements.Add(block);
      PopChecked();
      return statements;
    }

    public override LuaSyntaxNode VisitCheckedExpression(CheckedExpressionSyntax node) {
      bool isChecked = node.Keyword.IsKind(SyntaxKind.CheckedKeyword);
      PushChecked(isChecked);
      var expression = node.Expression.Accept(this);
      PopChecked();
      return expression;
    }

    public override LuaSyntaxNode VisitNullableType(NullableTypeSyntax node) {
      var elementType = node.ElementType.AcceptExpression(this);
      return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.NullableType, elementType);
    }
  }
}
