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
using System.Globalization;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.Contracts;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

using CSharpLua.LuaAst;
using System.Text.RegularExpressions;

namespace CSharpLua {
  internal sealed class PartialTypeDeclaration : IComparable<PartialTypeDeclaration> {
    public INamedTypeSymbol Symbol;
    public TypeDeclarationSyntax Node;
    public LuaTypeDeclarationSyntax TypeDeclaration;
    public LuaCompilationUnitSyntax CompilationUnit;

    public int CompareTo(PartialTypeDeclaration other) {
      string filePath = CompilationUnit.FilePath;
      string otherFilePath = other.CompilationUnit.FilePath;

      int c = string.Compare(filePath, otherFilePath, StringComparison.InvariantCulture);
      if (c != 0) {
        return c;
      }

      c = other.Node.Members.Count.CompareTo(Node.Members.Count);
      if (c != 0) {
        return c;
      }

      // Two parts of the same size in one file stand in the order they are written, not the order the threads added them.
      return Node.SpanStart.CompareTo(other.Node.SpanStart);
    }
  }

  public sealed class LuaSyntaxGenerator {
    public sealed class SettingInfo {
      public bool HasSemicolon { get; set; }
      private int indent_;
      public string IndentString { get; private set; }
      public bool IsClassic { get; set; }
      public bool IsExportMetadata { get; set; }
      [Obsolete]
      public string BaseFolder {
        get => BaseFolders.SingleOrDefault() ?? string.Empty;
        set { BaseFolders.Clear(); AddBaseFolder(value, false); } }
      internal HashSet<string> BaseFolders { get; private set; }
      public bool IsExportAttributesAll { get; private set; }
      public bool IsExportEnumAll { get; private set; }
      public bool IsModule { get; set; }
      public HashSet<string> ExportAttributes { get; private set; }
      public HashSet<string> ExportEnums { get; private set; }
      public HashSet<string> LuaModuleLibs;
      public bool IsInlineSimpleProperty { get; set; }
      public bool IsPreventDebugObject { get; set; }
      public bool IsCommentsDisabled { get; set; }
      public bool IsNotConstantForEnum { get; set; }
      public bool IsNoConcurrent { get; set; }
      // For the tests: the order, as indexes of the syntax trees, in which the trees are transformed one after the other
      // (the result is still in the order of the trees). Left null, the trees are transformed as IsNoConcurrent says.
      internal IReadOnlyList<int> TransformOrder { get; set; }

      public SettingInfo() {
        Indent = 2;
        BaseFolders = new HashSet<string>();
      }

      public string[] Attributes {
        set {
          if (value != null) {
            if (value.Length == 0) {
              IsExportAttributesAll = true;
            } else {
              ExportAttributes = new HashSet<string>(value);
            }
          }
        }
      }

      public string[] Enums {
        set {
          if (value != null) {
            if (value.Length == 0) {
              IsExportEnumAll = true;
            } else {
              ExportEnums = new HashSet<string>(value);
            }
          }
        }
      }
      
      public int Indent {
        get {
          return indent_;
        }
        set {
          if (indent_ != value) {
            indent_ = value;
            IndentString = value > 0 ? new string(' ', indent_) : string.Empty;
          }
        }
      }

      public void AddBaseFolder(string path, bool overwriteSubFolders) {
        var remove = new List<string>();
        path = new FileInfo(path).FullName.TrimEnd(Path.DirectorySeparatorChar);
        static bool ConflictsWith(string folder, string other) {
          return folder == other || folder.StartsWith(other + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
        foreach (var other in BaseFolders) {
          if (ConflictsWith(path, other)) {
            if (overwriteSubFolders) {
              return;
            } else {
              throw new Exception($"Could not add folder \"{path}\", because it is the same as, or a subdirectory of, an already added folder.");
            }
          }
          if (ConflictsWith(other, path)) {
            if (overwriteSubFolders) {
              remove.Add(other);
            } else { 
              throw new Exception($"Could not add folder \"{path}\", because one of its subdirectories has already been added.");
            }
          }
        }
        foreach (var other in remove) {
          BaseFolders.Remove(other);
        }
        BaseFolders.Add(path);
      }

      public string GetBaseFolder(ref string path) {
        if (BaseFolders.Count == 0) {
          return null;
        }
        path = new FileInfo(path).FullName;
        foreach (var baseFolder in BaseFolders) {
          if (path.StartsWith(baseFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) {
            return baseFolder;
          }
        }
        throw new DirectoryNotFoundException($"Could not find base folder for path: \"{path}\".");
      }
    }

    public const string kManifestFuncName = "InitCSharp";

    private const string kLuaSuffix = ".lua";
    private static readonly Encoding Encoding = new UTF8Encoding(false);

    private readonly CSharpCompilation compilation_;
    public XmlMetaProvider XmlMetaProvider { get; }
    public CSharpCommandLineArguments CommandLineArguments { get; }
    public SettingInfo Setting { get; set; }
    private bool IsConcurrent => !Setting.IsNoConcurrent;
    // First come, but with IsNotConstantForEnum off it is read only after every file is transformed (CheckExportEnums, GetExportTypes), as a union, so the order of the files cannot change it.
    private readonly ConcurrentHashSet<string> exportEnums_ = new();
    private readonly ConcurrentHashSet<ITypeSymbol> ignoreExportTypes_ = new(SymbolEqualityComparer.Default);
    // A private member is reached from another file only through a partial type, whose parts are transformed one after the other in the order of their file paths (CheckPartialTypes), so the order of the files cannot change it.
    private readonly ConcurrentHashSet<ISymbol> forcePublicSymbols_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentList<LuaEnumDeclarationSyntax> enumDeclarations_ = new();
    private readonly ConcurrentDictionary<INamedTypeSymbol, ConcurrentList<PartialTypeDeclaration>> partialTypes_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<INamedTypeSymbol, HashSet<ISymbol>> writtenMembers_ = new(SymbolEqualityComparer.Default);
    private readonly ImmutableList<string> fileBanner_;
    private readonly ImmutableHashSet<string> monoBehaviourSpecialMethodNames_;
    // The attributes of each file, which are written in the order of the files, not of the threads that read them.
    private readonly ConcurrentDictionary<int, List<LuaExpressionSyntax>> assemblyAttributes_ = new();
    private readonly Dictionary<SyntaxTree, int> treeIndexes_ = new();
    private readonly ConcurrentDictionary<INamedTypeSymbol, ConcurrentHashSet<INamedTypeSymbol>> genericImportDepends_ = new(SymbolEqualityComparer.Default);
    private IMethodSymbol mainEntryPoint_;
    public INamedTypeSymbol SystemExceptionTypeSymbol { get; }
    private readonly INamedTypeSymbol monoBehaviourTypeSymbol_;

    static LuaSyntaxGenerator() {
      Contract.ContractFailed += (_, e) => {
        e.SetHandled();
        throw new ApplicationException(e.Message, e.OriginalException);
      };
    }

    private CSharpCompilationOptions WithOptions(CSharpCompilationOptions compilationOptions) {
      return compilationOptions
        .WithConcurrentBuild(IsConcurrent)
        .WithOutputKind(OutputKind.DynamicallyLinkedLibrary)
        .WithMetadataImportOptions(MetadataImportOptions.All);
    }

    private static SyntaxTree ParseText((string Text, string Path) code, CSharpParseOptions parseOptions) {
      return CSharpSyntaxTree.ParseText(code.Text, parseOptions, code.Path);
    }

    private static Task<SyntaxTree> BuildSyntaxTreeAsync((string Text, string Path) code, CSharpParseOptions parseOptions) {
      return Task.Factory.StartNew(_ => ParseText(code, parseOptions), null);
    }

    private IEnumerable<SyntaxTree> BuildSyntaxTrees(IEnumerable<(string Text, string Path)> codes, CSharpParseOptions parseOptions) {
      if (IsConcurrent) {
        var tasks = codes.Select(i => BuildSyntaxTreeAsync(i, parseOptions));
        return Task.WhenAll(tasks).Result;
      }

      return codes.Select(i => ParseText(i, parseOptions));
    }

    private (CSharpCompilation, CSharpCommandLineArguments) BuildCompilation(IEnumerable<(string Text, string Path)> codes, IEnumerable<Stream> libs, IEnumerable<string> cscArguments) {
      var commandLineArguments = CSharpCommandLineParser.Default.Parse((cscArguments ?? Array.Empty<string>()).Concat(new[] { "-define:__CSharpLua__" }), null, null);
      var parseOptions = commandLineArguments.ParseOptions.WithLanguageVersion(LanguageVersion.Preview).WithDocumentationMode(DocumentationMode.Parse);
      var syntaxTrees = BuildSyntaxTrees(codes, parseOptions);
      var references = libs.Select(LoadLib).ToList();
      var compilation = CSharpCompilation.Create("_", syntaxTrees, references, WithOptions(commandLineArguments.CompilationOptions));
      using (MemoryStream ms = new MemoryStream()) {
        EmitResult result = compilation.Emit(ms);
        if (!result.Success) {
          throw new CompilationErrorException(result);
        }
      }
      return (compilation, commandLineArguments);
    }

    private static PortableExecutableReference LoadLib(Stream stream) {
      DocumentationProvider documentation = null;
      string filePath = null;
      if (stream is FileStream f) {
        filePath = f.Name;
        string xmlDocCommentFilePath = filePath.TrimEnd("dll") + "xml";
        if (File.Exists(xmlDocCommentFilePath)) {
          documentation = new XmlDocumentationProvider(xmlDocCommentFilePath);
        }
      }
      return MetadataReference.CreateFromStream(stream, default, documentation, filePath);
    }

    private static IEnumerable<Stream> ToFileStreams(IEnumerable<string> paths) {
      return paths.Select(i => new FileStream(i, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
    }

    public LuaSyntaxGenerator(IEnumerable<(string Text, string Path)> codes, IEnumerable<string> libs, IEnumerable<string> cscArguments, IEnumerable<string> metas, SettingInfo setting, IEnumerable<string> fileBannerLines = null)
      : this(codes, ToFileStreams(libs), cscArguments, ToFileStreams(metas), setting, fileBannerLines) {
    }

    public LuaSyntaxGenerator(IEnumerable<(string Text, string Path)> codes, IEnumerable<Stream> libs, IEnumerable<string> cscArguments, IEnumerable<Stream> metas, SettingInfo setting, IEnumerable<string> fileBannerLines = null) {
      Setting = setting;
      (compilation_, CommandLineArguments) = BuildCompilation(codes, libs, cscArguments);
      foreach (var tree in compilation_.SyntaxTrees) {
        treeIndexes_.Add(tree, treeIndexes_.Count);
      }
      XmlMetaProvider = new XmlMetaProvider(this, metas);
      if (Setting.ExportEnums != null) {
        exportEnums_.UnionWith(Setting.ExportEnums);
      }
      if (fileBannerLines != null) {
        fileBanner_ = fileBannerLines.ToImmutableList();
      }
      SystemExceptionTypeSymbol = compilation_.GetTypeByMetadataName("System.Exception");
      if (compilation_.ReferencedAssemblyNames.Any(i => i.Name.Contains("UnityEngine"))) {
        monoBehaviourTypeSymbol_ = compilation_.GetTypeByMetadataName("UnityEngine.MonoBehaviour");
        if (monoBehaviourTypeSymbol_ != null) {
          monoBehaviourSpecialMethodNames_ = new[] { "Awake", "Start", "Update", "FixedUpdate", "LateUpdate" }.ToImmutableHashSet();
        }
      }
      DoPretreatment();
      DecideNamesInOrder();
    }

    private LuaCompilationUnitSyntax CreateCompilationUnit(SyntaxTree syntaxTree, bool isSingleFile) {
      var semanticModel = GetSemanticModel(syntaxTree);
      var compilationUnitSyntax = (CompilationUnitSyntax)syntaxTree.GetRoot();
      var transform = new LuaSyntaxNodeTransform(this, semanticModel);
      return transform.VisitCompilationUnit(compilationUnitSyntax, isSingleFile);
    }

    private Task<LuaCompilationUnitSyntax> CreateCompilationUnitAsync(SyntaxTree syntaxTree, bool isSingleFile) {
      return Task.Factory.StartNew(o => CreateCompilationUnit(syntaxTree, isSingleFile), null);
    }

    private IEnumerable<LuaCompilationUnitSyntax> Create(bool isSingleFile = false) {
      List<LuaCompilationUnitSyntax> luaCompilationUnits;
      if (Setting.TransformOrder != null) {
        var trees = compilation_.SyntaxTrees.ToList();
        var units = new LuaCompilationUnitSyntax[trees.Count];
        foreach (int index in Setting.TransformOrder) {
          units[index] = CreateCompilationUnit(trees[index], isSingleFile);
        }
        luaCompilationUnits = units.ToList();
      } else if (IsConcurrent) {
        try {
          var tasks = compilation_.SyntaxTrees.Select(i => CreateCompilationUnitAsync(i, isSingleFile));
          luaCompilationUnits = Task.WhenAll(tasks).Result.ToList();
        } catch (AggregateException e) {
          if (e.InnerExceptions.Count > 0) {
            throw e.InnerExceptions.First();
          }

          throw;
        }
      } else {
        luaCompilationUnits = compilation_.SyntaxTrees.Select(i => CreateCompilationUnit(i, isSingleFile)).ToList();
      }

      CheckPartialTypes();
      CheckExportEnums();
      CheckRefactorNames();
      return luaCompilationUnits.Where(i => !i.IsEmpty);
    }

    private void Write(LuaCompilationUnitSyntax luaCompilationUnit, TextWriter writer) {
      LuaRenderer renderer = new LuaRenderer(this, writer);
      luaCompilationUnit.Render(renderer);
    }

    private void Write(LuaCompilationUnitSyntax luaCompilationUnit, string outFile) {
      using var writer = new StreamWriter(outFile, false, Encoding);
      Write(luaCompilationUnit, writer);
    }

    public void Generate(string outFolder) {
      List<string> modules = new List<string>();
      HashSet<string> uniqueModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var luaCompilationUnit in Create()) {
        string outFile = GetOutFileAbsolutePath(luaCompilationUnit.FilePath, outFolder, out string module);
        string originalModule = module;
        string outFileExtension = Path.GetExtension(outFile);
        string outFileBase = outFile.Substring(0, outFile.Length - outFileExtension.Length);        
        int suffix = 1;
        while (true) {
          if (uniqueModules.Add(module)) {
            break;
          }

          suffix++;
          module = originalModule + "_" + suffix;
          outFile = outFileBase + "_" + suffix + outFileExtension;
        }
        Write(luaCompilationUnit, outFile);
        modules.Add(module);
      }
      ExportManifestFile(modules, outFolder);
    }

    public void GenerateSingleFile(Stream target, IEnumerable<string> luaSystemLibs, bool manifestAsFunction = true) {
      using var streamWriter = new StreamWriter(target, Encoding, 1024, true);
      GenerateSingleFile(streamWriter, luaSystemLibs, manifestAsFunction);
    }

    public void GenerateSingleFile(string outFile, string outFolder, IEnumerable<string> luaSystemLibs, bool manifestAsFunction = true) {
      outFile = GetOutFileRelativePath(outFile, outFolder, out _);
      using var streamWriter = new StreamWriter(outFile, false, Encoding);
      GenerateSingleFile(streamWriter, luaSystemLibs, manifestAsFunction);
    }

    private void GenerateSingleFile(StreamWriter streamWriter, IEnumerable<string> luaSystemLibs, bool manifestAsFunction) {
      if (!Setting.IsCommentsDisabled) {
        WriteFileBanner(streamWriter);
      }
      streamWriter.WriteLine("CSharpLuaSingleFile = true");
      bool isFirst = true;
      foreach (var luaSystemLib in luaSystemLibs) {
        WriteLuaSystemLib(luaSystemLib, streamWriter, isFirst);
        isFirst = false;
      }
      streamWriter.WriteLine();
      if (!Setting.IsCommentsDisabled) {
        streamWriter.WriteLine(LuaSyntaxNode.Tokens.ShortComment + LuaCompilationUnitSyntax.GeneratedMarkString);
      }
      var compilationUnits = Create(true).OrderBy(i => Path.GetFileName(i.FilePath), StringComparer.InvariantCulture);
      foreach (var luaCompilationUnit in compilationUnits) {
        WriteCompilationUnit(luaCompilationUnit, streamWriter);
      }
      if (mainEntryPoint_ is null) {
        throw new CompilationErrorException("Program has no main entry point.");
      }
      WriteSingleFileManifest(streamWriter, manifestAsFunction);
    }

    private void WriteFileBanner(TextWriter writer) {
      if (fileBanner_ != null && fileBanner_.Count > 0) {
        foreach (var line in fileBanner_) {
          writer.WriteLine($"{LuaSyntaxNode.Tokens.ShortComment} {line}");
        }
        writer.WriteLine();
      }
    }

    private void WriteLuaSystemLib(string filePath, TextWriter writer, bool isFirst) {
      writer.WriteLine();
      if (!Setting.IsCommentsDisabled) {
        writer.WriteLine($"-- CoreSystemLib: {GetSystemLibName(filePath)}");
      }
      writer.WriteLine(LuaSyntaxNode.Keyword.Do);
      string code = File.ReadAllText(filePath);
      if (!isFirst) {
        RemoveLicenseComments(ref code);
      }
      writer.WriteLine(code);
      writer.WriteLine(LuaSyntaxNode.Keyword.End);
    }

    private static string GetSystemLibName(string path) {
      const string kBegin = "CoreSystem";
      int index = path.LastIndexOf(kBegin, StringComparison.InvariantCulture);
      return path[(index + kBegin.Length + 1)..];
    }

    private static void RemoveLicenseComments(ref string code) {
      const string kBegin = "--[[";
      const string kEnd = "--]]";
      int i = code.IndexOf(kBegin, StringComparison.InvariantCulture);
      if (i != -1) {
        bool isSpace = code.Take(i).All(char.IsWhiteSpace);
        if (isSpace) {
          int j = code.IndexOf(kEnd, i + kBegin.Length, StringComparison.InvariantCulture);
          Contract.Assert(j != -1);
          code = code[(j + kEnd.Length)..].Trim();
        }
      }
    }

    private void WriteCompilationUnit(LuaCompilationUnitSyntax luaCompilationUnit, TextWriter writer) {
      writer.WriteLine(LuaSyntaxNode.Keyword.Do);
      Write(luaCompilationUnit, writer);
      writer.WriteLine();
      writer.WriteLine(LuaSyntaxNode.Keyword.End);
    }

    private void WriteSingleFileManifest(TextWriter writer, bool manifestAsFunction) {
      var types = GetExportTypes();
      if (types.Count > 0) {
        LuaTableExpression typeTable = new LuaTableExpression();
        typeTable.Add("types", new LuaTableExpression(types.Select(i => new LuaStringLiteralExpressionSyntax(GetTypeShortName(i)))));
        var manifestStatements = new List<LuaStatementSyntax>();
        manifestStatements.Add(LuaIdentifierNameSyntax.SystemInit.Invocation(typeTable));
        if (mainEntryPoint_ != null) {
          manifestStatements.Add(LuaBlankLinesStatement.One);
          var methodName = mainEntryPoint_.Name;
          var methodTypeName = GetTypeName(mainEntryPoint_.ContainingType);
          var entryPointInvocation = new LuaInvocationExpressionSyntax(methodTypeName.MemberAccess(methodName));
          manifestStatements.Add(entryPointInvocation);
        }
        LuaCompilationUnitSyntax luaCompilationUnit = new LuaCompilationUnitSyntax(hasGeneratedMark: false);
        if (manifestAsFunction) {
          var functionExpression = new LuaFunctionExpressionSyntax();
          var initCSharpFunctionDeclarationStatement = new LuaLocalVariablesSyntax() { Initializer = new LuaEqualsValueClauseListSyntax(functionExpression.ArrayOf()) };
          initCSharpFunctionDeclarationStatement.Variables.Add(new LuaSymbolNameSyntax(new LuaIdentifierLiteralExpressionSyntax(kManifestFuncName)));
          functionExpression.AddStatements(manifestStatements);
          luaCompilationUnit.AddStatement(new LuaLocalDeclarationStatementSyntax(initCSharpFunctionDeclarationStatement));
        } else {
          foreach (var statement in manifestStatements) {
            luaCompilationUnit.AddStatement(statement);
          }
        }

        Write(luaCompilationUnit, writer);
        writer.WriteLine();
      }
    }

    public string GenerateSingle() {
      foreach (var luaCompilationUnit in Create()) {
        StringBuilder sb = new StringBuilder();
        using (var writer = new StringWriter(sb)) {
          Write(luaCompilationUnit, writer);
        }
        return sb.ToString();
      }
      throw new InvalidProgramException();
    }

    internal string RemoveBaseFolder(string path) {
      var baseFolder = Setting.GetBaseFolder(ref path);
      if (!string.IsNullOrEmpty(baseFolder)) {
        return path.Remove(0, baseFolder.Length).TrimStart(Path.DirectorySeparatorChar, '/');
      }
      return Path.GetFileName(path);
    }

    private string GetOutFileAbsolutePath(string inFilePath, string output, out string module) {
      return GetOutFileRelativePath(RemoveBaseFolder(inFilePath), output, out module);
    }

    private static string GetOutFileRelativePath(string path, string output, out string module) {
      string extend = Path.GetExtension(path);
      path = path.Remove(path.Length - extend.Length, extend.Length);
      path = path.Replace('.', '_');
      string outPath = Path.Combine(output, path + kLuaSuffix);
      string dir = Path.GetDirectoryName(outPath);
      if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) {
        Directory.CreateDirectory(dir);
      }
      module = path.Replace(Path.DirectorySeparatorChar, '.');
      return outPath;
    }

    internal bool IsCheckedOverflow {
      get {
        return compilation_.Options.CheckOverflow;
      }
    }

    internal bool IsEnumExport(string enumTypeSymbol) {
      return Setting.IsExportEnumAll || exportEnums_.Contains(enumTypeSymbol);
    }

    internal void AddExportEnum(ITypeSymbol enumType) {
      Contract.Assert(enumType.TypeKind == TypeKind.Enum);
      if (IsFromCode(enumType)) {
        exportEnums_.Add(enumType.ToString());
      }
    }

    internal bool IsConstantEnum(ITypeSymbol enumType) { 
      if (enumType.TypeKind == TypeKind.Enum) {
        bool isNot = Setting.IsNotConstantForEnum && IsTypeEnableExport(enumType);
        return !isNot;
      }
      return false;
    }

    internal void AddEnumDeclaration(INamedTypeSymbol type, LuaEnumDeclarationSyntax enumDeclaration) {
      if (type.IsProtobufNetDeclaration()) {
        AddExportEnum(type);      // protobuf-net enum is always export
      }
      enumDeclarations_.Add(enumDeclaration);
    }

    internal void AddIgnoreExportType(INamedTypeSymbol type) {
      ignoreExportTypes_.Add(type);
    }

    internal void AddForcePublicSymbol(ISymbol symbol) {
      forcePublicSymbols_.Add(symbol.OriginalDefinition);
    }

    internal bool IsForcePublicSymbol(ISymbol symbol) {
      return forcePublicSymbols_.Contains(symbol.OriginalDefinition);
    }

    /// <summary>
    /// Whether the code of the member's own type, its parts and the types nested in it, assigns the member, passes it as a ref
    /// or an out argument, or takes a ref to it. Only that code can write a private member, or a readonly field or a get-only
    /// property after the type's constructors have run.
    /// </summary>
    internal bool IsWrittenInDeclaringType(ISymbol member) {
      var written = writtenMembers_.GetOrAdd(member.ContainingType, type => {
        var result = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var reference in type.DeclaringSyntaxReferences) {
          var root = reference.GetSyntax();
          var semanticModel = GetSemanticModel(root.SyntaxTree);
          void AddNamesOf(SyntaxNode target) {
            foreach (var name in target.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()) {
              if (semanticModel.GetSymbolInfo(name).Symbol is { } symbol) {
                result.Add(symbol.OriginalDefinition);
              }
            }
          }
          foreach (var node in root.DescendantNodes()) {
            switch (node) {
              case AssignmentExpressionSyntax assignment:
                AddNamesOf(assignment.Left);
                break;
              case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                AddNamesOf(argument.Expression);
                break;
              case RefExpressionSyntax refExpression:
                AddNamesOf(refExpression.Expression);
                break;
            }
          }
        }
        return result;
      });
      return written.Contains(member.OriginalDefinition);
    }

    // An instance string with a text as its initial value was put on the class table, as a number or a boolean is, where a
    // nil set on the object reads through to it: tampered = null left tampered == null false. The text is kept there only
    // when nothing can set the member to null: it is static, or it is private, a readonly field or a get-only property, and
    // the code of its type never writes it again. Any other is given its text in the constructor, on each object.
    internal bool IsTextKeptOnClassTable(ISymbol member, ITypeSymbol type, bool isStatic) {
      if (isStatic || type.SpecialType != SpecialType.System_String) {
        return true;
      }

      bool onlyItsTypeWrites = member switch {
        IFieldSymbol field => field.IsReadOnly || field.DeclaredAccessibility == Accessibility.Private,
        IPropertySymbol property => property.SetMethod == null || property.DeclaredAccessibility == Accessibility.Private,
        _ => false,
      };
      return onlyItsTypeWrites && !IsWrittenInDeclaringType(member);
    }

    internal bool IsPrivate(ISymbol symbol) {
      return symbol.IsPrivate() && !IsForcePublicSymbol(symbol);
    }

    private static readonly HashSet<string> ignoreSystemAttributes_ = new() {
      "System.AttributeUsageAttribute",
      "System.ComponentModel.BrowsableAttribute",
      "System.Diagnostics.ConditionalAttribute",
      "System.Runtime.Serialization.CollectionDataContractAttribute"
    };

    internal bool IsExportAttribute(INamedTypeSymbol symbol) {
      string name = symbol.ToString();
      bool isExport = false;
      if (Setting.IsExportAttributesAll) {
        isExport = true;
      } else if (Setting.ExportAttributes != null && Setting.ExportAttributes.Contains(name)) {
        isExport = true;
      }
      if (isExport) {
        if (ignoreSystemAttributes_.Contains(name)) {
          isExport = false;
        }
      } else if (symbol.IsAssemblyAttribute()) {
        isExport = true;
      }
      return isExport;
    }

    internal bool IsFromLuaModule(ISymbol symbol) {
      return IsFromCode(symbol) || IsFromModuleOnly(symbol);
    }

    private bool IsFromModuleOnly(ISymbol symbol) {
      var luaModuleLibs = Setting.LuaModuleLibs;
      return luaModuleLibs != null && luaModuleLibs.Contains(symbol.ContainingAssembly.Name);
    }

    internal bool IsConditionalAttributeIgnore(ISymbol symbol) {
      foreach (var attribute in symbol.GetAttributes()) {
        var attributeSymbol = attribute.AttributeClass;
        if (attributeSymbol.IsConditionalAttribute()) {
          string conditionString = (string)attribute.ConstructorArguments.First().Value;
          return !CommandLineArguments.ParseOptions.PreprocessorSymbolNames.Contains(conditionString);
        }
      }
      return false;
    }

    private void CheckExportEnums() {
      foreach (var enumDeclaration in enumDeclarations_) {
        if (IsEnumExport(enumDeclaration.FullName)) {
          enumDeclaration.IsExport = true;
          enumDeclaration.CompilationUnit.AddTypeDeclarationCount();
        }
      }
    }

    internal void AddPartialTypeDeclaration(INamedTypeSymbol typeSymbol, TypeDeclarationSyntax node, LuaTypeDeclarationSyntax luaNode, LuaCompilationUnitSyntax compilationUnit) {
      var list = partialTypes_.GetOrAdd(typeSymbol, _ => new ConcurrentList<PartialTypeDeclaration>());
      list.Add(new PartialTypeDeclaration {
        Symbol = typeSymbol,
        Node = node,
        TypeDeclaration = luaNode,
        CompilationUnit = compilationUnit,
      });
    }

    private void CheckPartialTypes() {
      while (partialTypes_.Count > 0) {
        var types = partialTypes_.OrderBy(i => i.Key.ToDisplayString(), StringComparer.Ordinal).Select(i => i.Value).ToArray();
        partialTypes_.Clear();
        foreach (var typeDeclarations in types) {
          var sortedTypeDeclarations = typeDeclarations.OrderBy(x => x).ToList();
          var major = sortedTypeDeclarations[0];
          var transform = new LuaSyntaxNodeTransform(this, null);
          transform.AcceptPartialType(major, sortedTypeDeclarations);
        }
      }
    }

    private CollectionResizeAnalysis resizeAnalysis_;
    private readonly object resizeAnalysisLock_ = new();

    // What the body of a for loop bounded by a collection's Count may do to the collection's size.
    internal CollectionResizeAnalysis ResizeAnalysis {
      get {
        lock (resizeAnalysisLock_) {
          return resizeAnalysis_ ??= new CollectionResizeAnalysis(this);
        }
      }
    }

    private StructMutationAnalysis structMutation_;
    private readonly object structMutationLock_ = new();

    // Which structs of the code are changed in place, so that a copy that C# makes and Lua does not is made.
    internal StructMutationAnalysis StructMutation {
      get {
        lock (structMutationLock_) {
          return structMutation_ ??= new StructMutationAnalysis(this);
        }
      }
    }

    internal IEnumerable<SyntaxTree> GetSyntaxTrees() => compilation_.SyntaxTrees;

    // Every type the code declares, nested ones too.
    internal IEnumerable<INamedTypeSymbol> GetSourceTypes() {
      var result = new List<INamedTypeSymbol>();
      void Visit(INamespaceOrTypeSymbol symbol) {
        foreach (var member in symbol.GetMembers()) {
          switch (member) {
            case INamespaceSymbol @namespace:
              Visit(@namespace);
              break;
            case INamedTypeSymbol type:
              if (!type.DeclaringSyntaxReferences.IsEmpty) {
                result.Add(type);
              }
              Visit(type);
              break;
          }
        }
      }
      Visit(compilation_.Assembly.GlobalNamespace);
      return result;
    }

    internal SemanticModel GetSemanticModel(SyntaxTree syntaxTree) {
      return compilation_.GetSemanticModel(syntaxTree);
    }

    internal bool IsBaseType(BaseTypeSyntax type) {
      var syntaxTree = type.SyntaxTree;
      SemanticModel semanticModel = GetSemanticModel(syntaxTree);
      var symbol = semanticModel.GetTypeInfo(type.Type).Type;
      Contract.Assert(symbol != null);
      return symbol.TypeKind != TypeKind.Interface;
    }

    private bool IsTypeEnableExport(ITypeSymbol type) {
      bool isExport = true;
      if (type.TypeKind == TypeKind.Enum) {
        isExport = IsEnumExport(type.ToString());
      }
      if (ignoreExportTypes_.Contains(type)) {
        isExport = false;
      }
      return isExport;
    }

    private void AddSuperTypeTo(HashSet<INamedTypeSymbol> parentTypes, INamedTypeSymbol rootType, INamedTypeSymbol superType) {
      if (superType.IsGenericType) {
        if (IsFromCode(superType.OriginalDefinition)) {
          parentTypes.Add(superType.OriginalDefinition);
        }
        foreach (var typeArgument in superType.TypeArguments) {
          if (typeArgument.Kind != SymbolKind.TypeParameter) {
            if (IsFromCode(typeArgument.OriginalDefinition) && !typeArgument.OriginalDefinition.Is(rootType)) {
              AddSuperTypeTo(parentTypes, rootType, (INamedTypeSymbol)typeArgument);
            }
          }
        }
      } else if (IsFromCode(superType)) {
        parentTypes.Add(superType);
      }
    }

    private List<INamedTypeSymbol> GetExportTypes() {
      List<INamedTypeSymbol> allTypes = new List<INamedTypeSymbol>();
      if (types_.Count > 0) {
        types_.Sort((x, y) => string.Compare(x.ToString(), y.ToString(), StringComparison.Ordinal));
        // Two generic types that name each other with their type parameters (Ping<T> calls Pong<T>, which calls Ping<T>)
        // depend on each other by their imports, which then have no order: they are ordered by the rest alone. A generic
        // type sets its imports only once it is kept (__imports__, Core.lua), after the types are defined.
        var typesList = GetDependOrder(true) ?? GetDependOrder(false);
        if (typesList == null) {
          throw new BugErrorException($"check depend failed, {string.Join(',', types_)}");
        }
        typesList.Reverse();
        var types = typesList.SelectMany(i => i)
          .Distinct(SymbolEqualityComparer.Default)
          .OfType<INamedTypeSymbol>()
          .Where(IsTypeEnableExport);
        allTypes.AddRange(types);
      }
      return allTypes;
    }

    // Whether a base or an interface of container is nested within it, as type or inside type (Door : Door.IOpen, Door : Door.Mid.IOpen).
    private static bool IsNestedSuperOf(INamedTypeSymbol container, INamedTypeSymbol type) {
      foreach (var super in container.Interfaces.Prepend(container.BaseType)) {
        for (var i = super?.OriginalDefinition; i != null; i = i.ContainingType) {
          if (i.EQ(type.OriginalDefinition)) {
            return true;
          }
        }
      }
      return false;
    }

    // The types, then the types they depend on, then theirs, and so on; null when the depends go round without end.
    private List<List<INamedTypeSymbol>> GetDependOrder(bool isImportDepend) {
      const int kMaxLoopCount = 10000;
      List<List<INamedTypeSymbol>> typesList = new List<List<INamedTypeSymbol>> { types_ };
      int count = 0;
      while (true) {
        HashSet<INamedTypeSymbol> parentTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var lastTypes = typesList.Last();
        foreach (var type in lastTypes) {
          // A type that is a base or an interface of the type it is declared in (Door : Door.IOpen) comes before it, which the
          // containing type would turn round: the containing type then takes over the table that holds the nested one.
          if (type.ContainingType != null && !IsNestedSuperOf(type.ContainingType, type)) {
            AddSuperTypeTo(parentTypes, type, type.ContainingType);
          }

          if (type.BaseType != null) {
            AddSuperTypeTo(parentTypes, type, type.BaseType);
          }

          foreach (var interfaceType in type.Interfaces) {
            AddSuperTypeTo(parentTypes, type, interfaceType);
          }

          if (isImportDepend) {
            AddGenericImportDependTo(parentTypes, type);
          }
        }

        if (parentTypes.Count == 0) {
          return typesList;
        }

        if (count >= kMaxLoopCount) {
          return null;
        }

        typesList.Add(parentTypes.ToList());
        ++count;
      }
    }

    public void SetMainEntryPoint(IMethodSymbol symbol, SyntaxNode node) {
      if (mainEntryPoint_ != null) {
        throw new CompilationErrorException(node, "has more than one entry point");
      }
      mainEntryPoint_ = symbol;
    }

    internal void WithAssemblyAttributes(SyntaxTree syntaxTree, List<LuaExpressionSyntax> attributes) {
      if (attributes.Count > 0) {
        assemblyAttributes_.AddOrUpdate(treeIndexes_[syntaxTree], _ => new List<LuaExpressionSyntax>(attributes), (_, list) => { list.AddRange(attributes); return list; });
      }
    }

    private List<LuaExpressionSyntax> GetAssemblyAttributes() {
      return assemblyAttributes_.OrderBy(i => i.Key).SelectMany(i => i.Value).ToList();
    }

    private void ExportManifestFile(List<string> moduleFiles, string outFolder) {
      if (moduleFiles.Count > 0) {
        moduleFiles.Sort(StringComparer.InvariantCulture);
        var types = GetExportTypes();
        if (types.Count > 0) {
          var t = new LuaTableExpression();
          t.Add("path", "path");
          t.Add("files", new LuaTableExpression(moduleFiles.Select(i => new LuaStringLiteralExpressionSyntax(i))));
          t.Add("types", new LuaTableExpression(types.Select(i => new LuaStringLiteralExpressionSyntax(GetTypeShortName(i)))));
          FillManifestInitConf(t);
          var functionExpression = new LuaFunctionExpressionSyntax();
          functionExpression.AddParameter("path");
          functionExpression.AddStatement(new LuaReturnStatementSyntax(LuaIdentifierNameSyntax.SystemInit.Invocation(t)));
          var luaCompilationUnit = new LuaCompilationUnitSyntax();
          luaCompilationUnit.AddStatement(new LuaReturnStatementSyntax(functionExpression));
          string outFile = Path.Combine(outFolder, "manifest.lua");
          Write(luaCompilationUnit, outFile);
        }
      }
    }

    private void FillManifestInitConf(LuaTableExpression t) {
      if (mainEntryPoint_ != null) {
        LuaIdentifierNameSyntax name = mainEntryPoint_.Name;
        var typeName = GetTypeName(mainEntryPoint_.ContainingType);
        var identifier = new LuaSymbolNameSyntax(typeName.MemberAccess(name));
        t.Add(name, new LuaStringLiteralExpressionSyntax(identifier));
      }

      LuaTableExpression assemblyTable = new LuaTableExpression();
      string moduleName = compilation_.Options.ModuleName;
      if (!string.IsNullOrEmpty(moduleName)) {
        assemblyTable.Add("name", new LuaStringLiteralExpressionSyntax(moduleName.TrimEnd(".dll")));
      }

      bool hasNormalAttribute = false;
      var assemblyAttributes = GetAssemblyAttributes();
      if (assemblyAttributes.Count > 0) {
        const string kAssemblyFields = "System.Reflection.Assembly";
        foreach (var attribute in assemblyAttributes) {
          var invocation = (LuaInvocationExpressionSyntax)attribute;
          if (invocation.Expression is LuaIdentifierNameSyntax identifierName) {
            string type = identifierName.ValueText;
            if (type.StartsWith(kAssemblyFields, StringComparison.Ordinal)) {
              int index = kAssemblyFields.Length;
              int count = type.Length - index - "Attribute".Length;
              string field = type.Substring(index, count);
              assemblyTable.Add(field,
                invocation.ArgumentList.Arguments.Count == 1
                  ? invocation.ArgumentList.Arguments[0]
                  : new LuaTableExpression(invocation.ArgumentList.Arguments) {IsSingleLine = true});
              continue;
            }
          }
          assemblyTable.Add(invocation);
          hasNormalAttribute = true;
        }
      }

      if (assemblyTable.Items.Count > 0) {
        const string kAssembly = "assembly";
        if (!hasNormalAttribute) {
          t.Add(kAssembly, assemblyTable);
        } else {
          var function = new LuaFunctionExpressionSyntax();
          function.AddParameter(LuaIdentifierNameSyntax.Global);
          function.AddStatement(new LuaReturnStatementSyntax(assemblyTable));
          t.Add(kAssembly, function);
        }
      }
    }

    private void AddGenericImportDependTo(HashSet<INamedTypeSymbol> parentTypes, INamedTypeSymbol type) {
      var set = genericImportDepends_.GetOrDefault(type);
      if (set != null) {
        // The set has no order of its own (it is in the order of the hash codes of the symbols).
        parentTypes.UnionWith(set.OrderBy(i => i.ToDisplayString(), StringComparer.Ordinal));
      }
    }

    internal bool AddGenericImportDepend(INamedTypeSymbol definition, INamedTypeSymbol type) {
      if (type != null && IsFromCode(type) && !definition.IsContainsType(type) && !type.IsDependExists(definition)) {
        var set = genericImportDepends_.GetOrAdd(definition, _ => new ConcurrentHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default));
        return set.Add(type);
      }
      return false;
    }

    // Whether definition's types are defined after type (see AddGenericImportDepend).
    internal bool IsGenericImportDependExists(INamedTypeSymbol definition, INamedTypeSymbol type) {
      return type != null && genericImportDepends_.GetOrDefault(definition)?.Contains(type) == true;
    }


    #region     // member name refactor

    private readonly List<INamedTypeSymbol> types_ = new();
    private readonly Dictionary<INamedTypeSymbol, HashSet<INamedTypeSymbol>> extends_ = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, HashSet<INamedTypeSymbol>> implicitExtends_ = new(SymbolEqualityComparer.Default);

    private readonly ConcurrentDictionary<ISymbol, LuaSymbolNameSyntax> memberNames_ = new(SymbolEqualityComparer.Default);
    // The names a type's members and static local functions have taken, or are refused (the lock is typeUsedNames_'s own).
    private readonly Dictionary<INamedTypeSymbol, HashSet<string>> typeUsedNames_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentHashSet<ISymbol> refactorNames_ = new(SymbolEqualityComparer.Default);
    // The symbols whose own group of same-named members has been looked at (GetAllTypeSameName), and the symbols GetMemberName
    // has been through: a member another's group put in memberNames_ has still to have its own group looked at.
    private readonly ConcurrentHashSet<ISymbol> sameNameGroupsChecked_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentHashSet<ISymbol> memberNamesChecked_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, string> staticLocalFunctionNames_ = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol, string> memberIllegalNames_ = new(SymbolEqualityComparer.Default);

    internal bool IsNeedRefactorName(ISymbol symbol) => refactorNames_.Contains(symbol);
    private bool IsImplicitExtend(INamedTypeSymbol super, INamedTypeSymbol children) => implicitExtends_.GetOrDefault(super)?.Contains(children) ?? false;

    internal void AddTypeSymbol(INamedTypeSymbol typeSymbol) {
      types_.Add(typeSymbol);
      CheckExtends(typeSymbol);
    }

    private void CheckExtends(INamedTypeSymbol typeSymbol) {
      if (typeSymbol.SpecialType != SpecialType.System_Object) {
        if (typeSymbol.BaseType != null) {
          var super = typeSymbol.BaseType;
          TryAddExtend(super, typeSymbol);
        }
      }

      foreach (INamedTypeSymbol super in typeSymbol.AllInterfaces) {
        TryAddExtend(super, typeSymbol);
      }
    }

    private void TryAddExtend(INamedTypeSymbol super, INamedTypeSymbol children, bool isImplicit = false) {
      if (IsFromCode(super)) {
        if (super.IsGenericType) {
          super = super.OriginalDefinition;
        }
        extends_.TryAdd(super, children);
        if (isImplicit) {
          implicitExtends_.TryAdd(super, children);
        }
      }
    }

    private HashSet<INamedTypeSymbol> GetExtendChildren(INamedTypeSymbol typeSymbol) {
      if (typeSymbol.IsGenericType) {
        typeSymbol = typeSymbol.OriginalDefinition;
      }
      return extends_.GetOrDefault(typeSymbol);
    }

    internal LuaIdentifierNameSyntax GetMemberName(ISymbol symbol) {
      Utility.CheckOriginalDefinition(ref symbol);
      if (memberNames_.TryGetValue(symbol, out var name) && memberNamesChecked_.Contains(symbol)) {
        return name;
      }

      lock (memberNames_) {
        if (!memberNames_.TryGetValue(symbol, out name)) {
          var identifierName = InternalGetMemberName(symbol);
          CheckMemberBadName(identifierName.ValueText, symbol);
          name = new LuaSymbolNameSyntax(identifierName);
          memberNames_[symbol] = name;
        } else if (TryGetSameNameRoot(symbol, out var root)) {
          // Another member's group named it. Its own group, which may count it as it counts others, is looked at as well, so
          // that the members that are renamed are the same whichever member is asked first.
          GetAllTypeSameName(root);
        }
        memberNamesChecked_.Add(symbol);
      }
      return name;
    }

    // Whether a member is numbered with the others of its name in its own and its base classes (GetAllTypeSameName), and the
    // member that sets the name if it overrides.
    private bool TryGetSameNameRoot(ISymbol symbol, out ISymbol root) {
      root = symbol;
      if (symbol.Kind == SymbolKind.Method) {
        if (XmlMetaProvider.GetMethodMapName((IMethodSymbol)symbol) != null) {
          return false;
        }
      } else if (symbol.Kind == SymbolKind.Property) {
        if (XmlMetaProvider.GetPropertyMapName((IPropertySymbol)symbol) != null) {
          return false;
        }
      }

      if (!IsFromLuaModule(symbol)) {
        return false;
      }

      if (symbol.IsStatic && symbol.ContainingType.IsStatic) {
        return false;
      }

      while (root.IsOverride) {
        root = root.OverriddenSymbol();
      }
      return true;
    }

    private void CheckMemberBadName(string originalString, ISymbol symbol) {
      if (IsFromCode(symbol)) {
        bool isCheckNeedReserved = false;
        bool isCheckIllegalIdentifier = true;
        switch (symbol.Kind) {
          case SymbolKind.Field:
          case SymbolKind.Method:
            isCheckNeedReserved = true;
            break;

          case SymbolKind.Property:
            var propertySymbol = (IPropertySymbol)symbol;
            if (propertySymbol.IsIndexer) {
              isCheckIllegalIdentifier = false;
            } else {
              isCheckNeedReserved = true;
            }
            break;

          case SymbolKind.Event:
            if (IsEventField((IEventSymbol)symbol)) {
              isCheckNeedReserved = true;
            }
            break;
        }

        if (isCheckNeedReserved) {
          if (LuaSyntaxNode.IsMethodReservedWord(originalString)) {
            refactorNames_.Add(symbol);
            isCheckIllegalIdentifier = false;
          }
        }

        if (isCheckIllegalIdentifier) {
          if (Utility.IsIdentifierIllegal(ref originalString)) {
            refactorNames_.Add(symbol);
            memberIllegalNames_.Add(symbol, originalString);
          }
        }
      }
    }

    private LuaIdentifierNameSyntax InternalGetMemberName(ISymbol symbol) {
      if (symbol.Kind == SymbolKind.Method) {
        string name = XmlMetaProvider.GetMethodMapName((IMethodSymbol)symbol);
        if (name != null) {
          return name;
        }
      } else if (symbol.Kind == SymbolKind.Property) {
        string name = XmlMetaProvider.GetPropertyMapName((IPropertySymbol)symbol);
        if (name != null) {
          return name;
        }
      }

      if (!IsFromLuaModule(symbol)) {
        return GetSymbolBaseName(symbol);
      }

      if (symbol.IsStatic) {
        if (symbol.ContainingType.IsStatic) {
          return GetStaticClassMemberName(symbol);
        }
      }

      while (symbol.IsOverride) {
        var overriddenSymbol = symbol.OverriddenSymbol();
        symbol = overriddenSymbol;
      }

      return GetAllTypeSameName(symbol);
    }

    private static bool IsSameNameSymbol(ISymbol member, ISymbol symbol) {
      if (member.EQ(symbol)) {
        return true;
      }

      if (symbol.Kind == SymbolKind.Method) {
        var methodSymbol = (IMethodSymbol)symbol;
        if (methodSymbol.PartialDefinitionPart != null && methodSymbol.PartialDefinitionPart.EQ(member)) {
          return true;
        }
      }

      return false;
    }

    private LuaIdentifierNameSyntax GetAllTypeSameName(ISymbol symbol) {
      sameNameGroupsChecked_.Add(symbol);
      List<ISymbol> sameNameMembers = GetSameNameMembers(symbol);
      LuaIdentifierNameSyntax symbolExpression = null;
      int index = 0;
      foreach (ISymbol member in sameNameMembers) {
        if (IsSameNameSymbol(member, symbol)) {
          symbolExpression = GetSymbolBaseName(symbol);
        } else {
          if (!memberNames_.ContainsKey(member)) {
            LuaIdentifierNameSyntax identifierName = GetSymbolBaseName(member);
            memberNames_.TryAdd(member, new LuaSymbolNameSyntax(identifierName));
          }
        }
        if (index > 0) {
          ISymbol refactorSymbol = member;
          Utility.CheckOriginalDefinition(ref refactorSymbol);
          refactorNames_.Add(refactorSymbol);
        }
        ++index;
      }
      if (symbolExpression == null) {
        throw new InvalidOperationException();
      }
      return symbolExpression;
    }

    // Written once per symbol, whichever file asks first (a property's inner field is read in a part of a partial class
    // before it is declared in another).
    internal LuaIdentifierNameSyntax AddInnerName(ISymbol symbol) {
      return propertyOrEventInnerFieldNames_.GetOrAdd(symbol, s => new LuaSymbolNameSyntax(GetSymbolBaseName(s)));
    }

    internal LuaIdentifierNameSyntax GetInnerName(ISymbol symbol) {
      return AddInnerName(symbol);
    }

    private string GetSymbolBaseName(ISymbol symbol) {
      switch (symbol.Kind) {
        case SymbolKind.Method: {
          IMethodSymbol method = (IMethodSymbol)symbol;
          string name = XmlMetaProvider.GetMethodMapName(method);
          if (name != null) {
            return name;
          }
          var implementation = method.ExplicitInterfaceImplementations.FirstOrDefault();
          if (implementation != null) {
            return implementation.Name;
          }
          break;
        }
        case SymbolKind.Property: {
          IPropertySymbol property = (IPropertySymbol)symbol;
          if (property.IsIndexer) {
            return string.Empty;
          }

          var implementation = property.ExplicitInterfaceImplementations.FirstOrDefault();
          if (implementation != null) {
            return implementation.Name;
          }
          break;
        }
        case SymbolKind.Event: {
          IEventSymbol eventSymbol = (IEventSymbol)symbol;
          var implementation = eventSymbol.ExplicitInterfaceImplementations.FirstOrDefault();
          if (implementation != null) {
            return implementation.Name;
          }
          break;
        }
      }
      return symbol.Name;
    }

    private LuaIdentifierNameSyntax GetStaticClassMemberName(ISymbol symbol) {
      var sameNameMembers = GetStaticClassSameNameMembers(symbol);
      LuaIdentifierNameSyntax symbolExpression = null;

      int index = 0;
      foreach (ISymbol member in sameNameMembers) {
        LuaIdentifierNameSyntax identifierName = GetMethodNameFromIndex(symbol, index);
        if (member.EQ(symbol)) {
          symbolExpression = identifierName;
        } else {
          if (!memberNames_.ContainsKey(member)) {
            memberNames_.TryAdd(member, new LuaSymbolNameSyntax(identifierName));
          }
        }
        ++index;
      }

      if (symbolExpression == null) {
        throw new InvalidOperationException();
      }
      return symbolExpression;
    }

    private LuaIdentifierNameSyntax GetMethodNameFromIndex(ISymbol symbol, int index) {
      Contract.Assert(index != -1);
      if (index == 0) {
        return symbol.Name;
      }

      while (true) {
        string newName = symbol.Name + index;
        if (IsCurTypeNameEnable(symbol.ContainingType, newName)) {
          TryAddNewUsedName(symbol.ContainingType, newName);
          return newName;
        }
        ++index;
      }
    }

    private bool TryAddNewUsedName(INamedTypeSymbol type, string newName) {
      lock (typeUsedNames_) {
        return typeUsedNames_.TryAdd(type, newName);
      }
    }

    internal string GetUniqueNameInType(INamedTypeSymbol type, string name, Func<string, bool> checker) {
      int index = 0;
      while (true) {
        string newName = index != 0 ? name + index : name;
        if (IsCurTypeNameEnable(type, newName) && checker(newName)) {
          TryAddNewUsedName(type, name);
          // The number it took is a name taken too (a function named Local1 is not given Local1 again).
          if (index != 0) {
            TryAddNewUsedName(type, newName);
          }
          return newName;
        }
        ++index;
      }
    }

    // The name a static local function is written with, which DecideNamesInOrder has settled, or null.
    internal string GetStaticLocalFunctionName(ISymbol symbol) {
      return staticLocalFunctionNames_.GetOrDefault(symbol.OriginalDefinition);
    }

    private List<ISymbol> GetStaticClassSameNameMembers(ISymbol symbol) {
      List<ISymbol> members = new List<ISymbol>();
      var names = GetSymbolNames(symbol);
      AddSimilarNameMembers(symbol.ContainingType, names, members);
      return members;
    }

    private List<ISymbol> GetSameNameMembers(ISymbol symbol) {
      List<ISymbol> members = new List<ISymbol>();
      var names = GetSymbolNames(symbol);
      var rootType = symbol.ContainingType;
      var curTypeSymbol = rootType;
      while (true) {
        AddSimilarNameMembers(curTypeSymbol, names, members, !rootType.EQ(curTypeSymbol));
        var baseTypeSymbol = curTypeSymbol.BaseType;
        if (baseTypeSymbol != null) {
          curTypeSymbol = baseTypeSymbol;
        } else {
          break;
        }
      }
      members.Sort(MemberSymbolComparison);
      return members;
    }

    // The members of a type that are not overrides, in the order GetMembers gives them, and the indexes of those that have each
    // name (GetSymbolNames). A member numbered with the others of its name in its own and its base classes looks at the members
    // of each class in the chain, which scanned all of them, and named all of them, once for each such member.
    private sealed class MembersByName {
      public readonly ISymbol[] Members;
      public readonly Dictionary<string, List<int>> Indexes = new(StringComparer.Ordinal);

      public MembersByName(LuaSyntaxGenerator generator, INamedTypeSymbol type) {
        var members = new List<ISymbol>();
        foreach (var member in type.GetMembers()) {
          if (member.IsOverride) {
            continue;
          }

          int index = members.Count;
          members.Add(member);
          foreach (var name in generator.GetSymbolNames(member)) {
            if (!Indexes.TryGetValue(name, out var list)) {
              Indexes.Add(name, list = new List<int>());
            }

            if (list.Count == 0 || list[list.Count - 1] != index) {
              list.Add(index);
            }
          }
        }

        Members = members.ToArray();
      }
    }

    private readonly ConcurrentDictionary<INamedTypeSymbol, MembersByName> membersByName_ = new(SymbolEqualityComparer.Default);

    private void AddSimilarNameMembers(INamedTypeSymbol typeSymbol, List<string> names, List<ISymbol> outList, bool isWithoutPrivate = false) {
      var byName = membersByName_.GetOrAdd(typeSymbol, type => new MembersByName(this, type));
      List<int> found;
      if (names.Count == 1) {
        if (!byName.Indexes.TryGetValue(names[0], out found)) {
          return;
        }
      } else {
        var set = new SortedSet<int>();
        foreach (var name in names) {
          if (byName.Indexes.TryGetValue(name, out var list)) {
            set.UnionWith(list);
          }
        }

        found = set.ToList();
      }

      foreach (int index in found) {
        var member = byName.Members[index];
        // A base class's private method is called as a local, but its private field, field-like property or event is kept
        // in the object's table, as the class's own members are, so it takes the name as well.
        if (!isWithoutPrivate || !member.IsPrivate() || IsInstanceFieldLike(member)) {
          outList.Add(member);
        }
      }
    }

    private bool IsInstanceFieldLike(ISymbol symbol) {
      return !symbol.IsStatic && (symbol.Kind == SymbolKind.Field || IsPropertyFieldOrEventField(symbol));
    }

    private List<string> GetSymbolNames(ISymbol symbol) {
      List<string> names = new List<string>();
      switch (symbol.Kind) {
        case SymbolKind.Property:{
          var propertySymbol = (IPropertySymbol)symbol;
          if (IsPropertyField(propertySymbol) && !IsPropertyTemplate(propertySymbol)) {
            names.Add(symbol.Name);
          } else {
            string baseName = GetSymbolBaseName(symbol);
            if (propertySymbol.IsReadOnly) {
              names.Add(LuaSyntaxNode.Tokens.Get + baseName);
            } else if (propertySymbol.IsWriteOnly) {
              names.Add(LuaSyntaxNode.Tokens.Set + baseName);
            } else {
              names.Add(LuaSyntaxNode.Tokens.Get + baseName);
              names.Add(LuaSyntaxNode.Tokens.Set + baseName);
            }
          }

          break;
        }
        case SymbolKind.Event:{
          var eventSymbol = (IEventSymbol)symbol;
          if (IsEventField(eventSymbol)) {
            names.Add(symbol.Name);
          } else {
            string baseName = GetSymbolBaseName(symbol);
            names.Add(LuaSyntaxNode.Tokens.Add + baseName);
            names.Add(LuaSyntaxNode.Tokens.Remove + baseName);
          }

          break;
        }
        default:
          names.Add(GetSymbolBaseName(symbol));
          break;
      }
      return names;
    }

    private bool MemberSymbolBoolComparison(ISymbol a, ISymbol b, Func<ISymbol, bool> boolFunc, out int v) {
      bool boolOfA = boolFunc(a);
      bool boolOfB = boolFunc(b);

      if (boolOfA) {
        if (boolOfB) {
          v = MemberSymbolCommonComparison(a, b);
        } else {
          v = -1;
        }
        return true;
      }

      if (b.IsAbstract) {
        v = 1;
        return true;
      }

      v = 0;
      return false;
    }

    private static bool IsImplicitRecordEquals(ISymbol symbol) {
      return symbol is IMethodSymbol { IsImplicitlyDeclared: true, Name: "Equals" } && symbol.ContainingType.IsRecord;
    }

    private int MemberSymbolComparison(ISymbol a, ISymbol b) {
      if (a.EQ(b)) {
        return 0;
      }

      bool isFromCodeOfA = IsFromLuaModule(a.ContainingType);
      bool isFromCodeOfB = IsFromLuaModule(b.ContainingType);

      if (!isFromCodeOfA) {
        if (!isFromCodeOfB) {
          return 0;
        }

        return -1;
      }

      if (!isFromCodeOfB) {
        return 1;
      }

      // A record's own Equals is the core's (System.RecordType), under the plain name: any other Equals of the record
      // (IEquatable<int>) is numbered after it.
      bool isRecordEqualsOfA = IsImplicitRecordEquals(a);
      if (isRecordEqualsOfA != IsImplicitRecordEquals(b)) {
        return isRecordEqualsOfA ? -1 : 1;
      }

      int countOfA = AllInterfaceImplementationsCount(a);
      int countOfB = AllInterfaceImplementationsCount(b);
      if (countOfA > 0 || countOfB > 0) {
        if (countOfA != countOfB) {
          return countOfA > countOfB ? -1 : 1;
        }

        if (countOfA == 1) {
          var implementationOfA = a.InterfaceImplementations().First();
          var implementationOfB = b.InterfaceImplementations().First();
          if (implementationOfA.EQ(implementationOfB)) {
            throw new CompilationErrorException($"{a} is conflict with {b}");
          }

          if (MemberSymbolBoolComparison(implementationOfA, implementationOfB, i => !i.IsExplicitInterfaceImplementation(), out int result)) {
            return result;
          }
        }

        return MemberSymbolCommonComparison(a, b);
      }

      if (MemberSymbolBoolComparison(a, b, i => i.IsAbstract, out var v)) {
        return v;
      }
      if (MemberSymbolBoolComparison(a, b, i => i.IsVirtual, out v)) {
        return v;
      }
      if (MemberSymbolBoolComparison(a, b, i => i.IsOverride, out v)) {
        return v;
      }

      return MemberSymbolCommonComparison(a, b);
    }

    private int MemberSymbolCommonComparison(ISymbol a, ISymbol b) {
      if (a.ContainingType.EQ(b.ContainingType)) {
        var type = a.ContainingType;
        var names = GetSymbolNames(a);
        List<ISymbol> members = new List<ISymbol>();
        AddSimilarNameMembers(type, names, members);
        int indexOfA = members.IndexOf(a);
        Contract.Assert(indexOfA != -1);
        int indexOfB = members.IndexOf(b);
        if (indexOfB == -1) {
          var m = a.ContainingType.GetMembers();
          indexOfA = m.IndexOf(a);
          indexOfB = m.IndexOf(b);
        }
        Contract.Assert(indexOfA != indexOfB);
        return indexOfA.CompareTo(indexOfB);
      }

      bool isSubclassOf = a.ContainingType.IsSubclassOf(b.ContainingType);
      return isSubclassOf ? 1 : -1;
    }

    private void CheckRefactorNames() {
      HashSet<ISymbol> alreadyRefactorSymbols = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
      foreach (ISymbol symbol in GetRefactorNamesInOrder()) {
        if (symbol.ContainingType.TypeKind == TypeKind.Interface) {
          RefactorInterfaceSymbol(symbol, alreadyRefactorSymbols);
        } else {
          bool hasImplementation = false;
          foreach (ISymbol implementation in AllInterfaceImplementations(symbol)) {
            hasImplementation = RefactorInterfaceSymbol(implementation, alreadyRefactorSymbols);
          }

          if (!hasImplementation) {
            RefactorCurTypeSymbol(symbol, alreadyRefactorSymbols);
          }
        }
      }

      CheckRefactorInnerNames();
    }

    // The symbols are added to refactorNames_ in the order the files are transformed, which with concurrent transforms is the
    // order the threads happen to reach them, and each takes the first number that is free (getDefault1, getDefault2...), so
    // the numbers followed that order. They are numbered in an order of their own instead: the base class's first, then the
    // order of the declarations (the files as they were given, then the position in the file), then by name.
    private List<ISymbol> GetRefactorNamesInOrder() => InDeclarationOrder(refactorNames_);

    private List<ISymbol> InDeclarationOrder(IEnumerable<ISymbol> symbols) {
      int Depth(ISymbol symbol) {
        int depth = 0;
        for (var type = symbol.ContainingType?.BaseType; type != null; type = type.BaseType) {
          ++depth;
        }
        return depth;
      }

      (int Tree, int Position) Position(ISymbol symbol) {
        var reference = symbol.DeclaringSyntaxReferences.FirstOrDefault();
        if (reference != null && treeIndexes_.TryGetValue(reference.SyntaxTree, out int tree)) {
          return (tree, reference.Span.Start);
        }
        return (int.MaxValue, 0);
      }

      return symbols
        .Select(symbol => (symbol, depth: Depth(symbol), position: Position(symbol), name: symbol.ToDisplayString()))
        .OrderBy(i => i.depth)
        .ThenBy(i => i.position.Tree)
        .ThenBy(i => i.position.Position)
        .ThenBy(i => i.name, StringComparer.Ordinal)
        .Select(i => i.symbol)
        .ToList();
    }

    private void RefactorCurTypeSymbol(ISymbol symbol, HashSet<ISymbol> alreadyRefactorSymbols) {
      INamedTypeSymbol typeSymbol = symbol.ContainingType;
      var children = GetExtendChildren(typeSymbol);
      string newName = GetRefactorName(typeSymbol, children, symbol);
      RefactorName(symbol, newName, alreadyRefactorSymbols);
    }

    private bool RefactorInterfaceSymbol(ISymbol symbol, HashSet<ISymbol> alreadyRefactorSymbols) {
      if (IsFromCode(symbol)) {
        INamedTypeSymbol typeSymbol = symbol.ContainingType;
        Contract.Assert(typeSymbol.TypeKind == TypeKind.Interface);
        var children = GetExtendChildren(typeSymbol);
        string newName = GetRefactorName(null, children, symbol);
        if (children != null) {
          foreach (INamedTypeSymbol child in children) {
            if (child.TypeKind != TypeKind.Interface) {
              ISymbol implementationSymbol;
              if (!IsImplicitExtend(typeSymbol, child)) {
                implementationSymbol = child.FindImplementationForInterfaceMember(symbol);
                //Contract.Assert(implementationSymbol != null);
              } else {
                implementationSymbol = FindImplicitImplementationForInterfaceMember(child, symbol);
              }
              if (implementationSymbol != null) {
                RefactorName(implementationSymbol, newName, alreadyRefactorSymbols);
              }
            }
          }
        }
        if (memberNames_.ContainsKey(symbol)) {
          RefactorName(symbol, newName, alreadyRefactorSymbols);
        }
        return true;
      }
      return false;
    }

    private void RefactorName(ISymbol symbol, string newName, HashSet<ISymbol> alreadyRefactorSymbols) {
      if (!alreadyRefactorSymbols.Contains(symbol)) {
        if (symbol.IsOverridable()) {
          RefactorChildrenOverridden(symbol, symbol.ContainingType, newName, alreadyRefactorSymbols);
        }
        UpdateName(symbol, newName, alreadyRefactorSymbols);
      }
    }

    private void RefactorChildrenOverridden(ISymbol originalSymbol, INamedTypeSymbol curType, string newName, HashSet<ISymbol> alreadyRefactorSymbols) {
      var children = GetExtendChildren(curType);
      if (children != null) {
        foreach (INamedTypeSymbol child in children) {
          var curSymbol = child.GetMembers(originalSymbol.Name).FirstOrDefault(i => i.IsOverridden(originalSymbol));
          if (curSymbol != null) {
            UpdateName(curSymbol, newName, alreadyRefactorSymbols);
          }
          RefactorChildrenOverridden(originalSymbol, child, newName, alreadyRefactorSymbols);
        }
      }
    }

    private void UpdateName(ISymbol symbol, string newName, HashSet<ISymbol> alreadyRefactorSymbols) {
      var memberName = memberNames_.GetOrDefault(symbol);
      if (memberName == null) {
        var s = symbol;
        Utility.CheckOriginalDefinition(ref s);
        memberName = memberNames_.GetOrDefault(s);
      }
      if (memberName != null) {
        memberName.Update(newName);
        GetRefactorCheckName(symbol, newName, out string checkName1, out string checkName2);
        TryAddNewUsedName(symbol.ContainingType, checkName1);
        if (checkName2 != null) {
          TryAddNewUsedName(symbol.ContainingType, checkName2);
        }
        alreadyRefactorSymbols.Add(symbol);
      }
    }

    private void GetRefactorCheckName(ISymbol symbol, string newName, out string checkName1, out string checkName2) {
      checkName1 = newName;
      checkName2 = null;
      switch (symbol.Kind) {
        case SymbolKind.Property: {
          var property = (IPropertySymbol)symbol;
          bool isField = IsPropertyField(property);
          if (!isField) {
            checkName1 = LuaSyntaxNode.Tokens.Get + newName;
            checkName2 = LuaSyntaxNode.Tokens.Set + newName;
          }

          break;
        }
        case SymbolKind.Event: {
          var eventSymbol = (IEventSymbol)symbol;
          bool isField = IsEventField(eventSymbol);
          if (!isField) {
            checkName1 = LuaSyntaxNode.Tokens.Add + newName;
            checkName2 = LuaSyntaxNode.Tokens.Remove + newName;
          }

          break;
        }
      }
    }

    private string GetRefactorName(INamedTypeSymbol typeSymbol, ICollection<INamedTypeSymbol> children, ISymbol symbol) {
      bool isPrivate = symbol.IsPrivate();
      int index = 0;
      string originalName = memberIllegalNames_.GetOrDefault(symbol);
      if (originalName == null) {
        originalName = GetSymbolBaseName(symbol);
        index = 1;
      }

      while (true) {
        string newName = index != 0 ? originalName + index : originalName;
        GetRefactorCheckName(symbol, newName, out string checkName1, out string checkName2);

        bool isEnable = true;
        if (typeSymbol != null) {
          isEnable = IsNewNameEnable(typeSymbol, checkName1, checkName2, isPrivate);
        } else {
          if (!isPrivate && children != null) {
            isEnable = children.All(i => IsNewNameEnable(i, checkName1, checkName2, false));
          }
        }
        if (isEnable) {
          return newName;
        }
        ++index;
      }
    }

    private bool IsTypeNameUsed(INamedTypeSymbol typeSymbol, string newName) {
      lock (typeUsedNames_) {
        return typeUsedNames_.Contains(typeSymbol, newName);
      }
    }

    private bool IsNewNameEnable(INamedTypeSymbol typeSymbol, string checkName1, string checkName2, bool isPrivate) {
      bool isEnable = IsNewNameEnable(typeSymbol, checkName1, isPrivate);
      if (isEnable) {
        if (checkName2 != null) {
          isEnable = IsNewNameEnable(typeSymbol, checkName2, isPrivate);
        }
      }
      return isEnable;
    }

    private bool IsNewNameEnable(INamedTypeSymbol typeSymbol, string newName, bool isPrivate) {
      bool isEnable = IsNameEnableOfCurAndChildren(typeSymbol, newName, isPrivate);
      if (isEnable) {
        if (!isPrivate) {
          var p = typeSymbol.BaseType;
          while (p != null) {
            if (!IsCurTypeNameEnable(p, newName)) {
              return false;
            }
            p = p.BaseType;
          }
        }
        return true;
      }
      return false;
    }

    private bool IsCurTypeNameEnable(INamedTypeSymbol typeSymbol, string newName) {
      return !IsTypeNameUsed(typeSymbol, newName) && typeSymbol.GetMembers(newName).IsEmpty;
    }

    private bool IsNameEnableOfCurAndChildren(INamedTypeSymbol typeSymbol, string newName, bool isPrivate) {
      if (!IsCurTypeNameEnable(typeSymbol, newName)) {
        return false;
      }

      if (!isPrivate) {
        return IsInnerNameEnableOfChildren(typeSymbol, newName, false);
      }

      return true;
    }

    private void CheckRefactorInnerNames() {
      foreach (var symbol in InDeclarationOrder(propertyOrEventInnerFieldNames_.Keys)) {
        var value = propertyOrEventInnerFieldNames_[symbol];
        string newName = GetInnerGetRefactorName(symbol);
        value.Update(newName);
        TryAddNewUsedName(symbol.ContainingType, newName);
      }
    }

    private string GetInnerGetRefactorName(ISymbol symbol) {
      bool isPrivate = symbol.IsPrivate();
      string originalName = GetSymbolBaseName(symbol);

      int index = 0;
      while (true) {
        string newName = index == 0 ? originalName : originalName + index;
        bool isEnable = IsInnerNameEnable(symbol.ContainingType, newName, isPrivate);
        if (isEnable) {
          return newName;
        }
        ++index;
      }
    }

    private bool IsInnerNameEnable(INamedTypeSymbol typeSymbol, string newName, bool isPrivate) {
      bool isEnable = IsInnerNameEnableOfChildren(typeSymbol, newName, isPrivate);
      if (isEnable) {
        if (!isPrivate) {
          var p = typeSymbol.BaseType;
          while (p != null) {
            if (!IsCurTypeNameEnable(p, newName)) {
              return false;
            }
            p = p.BaseType;
          }
        }
        return true;
      }
      return false;
    }

    private bool IsInnerNameEnableOfChildren(INamedTypeSymbol typeSymbol, string newName, bool isPrivate) {
      var children = GetExtendChildren(typeSymbol);
      if (children != null) {
        foreach (INamedTypeSymbol child in children) {
          if (!IsNameEnableOfCurAndChildren(child, newName, isPrivate)) {
            return false;
          }
        }
      }
      return true;
    }

    public bool IsMonoBehaviourSpecialMethod(IMethodSymbol symbol) {
      if (monoBehaviourSpecialMethodNames_ != null && symbol.ContainingType.Is(monoBehaviourTypeSymbol_)) {
        return monoBehaviourSpecialMethodNames_.Contains(symbol.Name) || symbol.Name.StartsWith("On", StringComparison.Ordinal);
      }
      return false;
    }

    #endregion
    private readonly Dictionary<ISymbol, HashSet<ISymbol>> implicitInterfaceImplementations_ = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, Dictionary<ISymbol, ISymbol>> implicitInterfaceTypes_ = new(SymbolEqualityComparer.Default);
    private readonly HashSet<INamedTypeSymbol> typesOfExtendSelf_ = new(SymbolEqualityComparer.Default);

    private readonly ConcurrentDictionary<IPropertySymbol, bool> isPropertyTemplates_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IPropertySymbol, bool> isFieldProperties_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IEventSymbol, bool> isFieldEvents_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, bool> isMoreThanLocalVariables_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<INamedTypeSymbol, HashSet<ISymbol>> isMoreThanUpValueStaticFields_ = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, LuaSymbolNameSyntax> propertyOrEventInnerFieldNames_ = new(SymbolEqualityComparer.Default);
    // Read only for a property, right after the visit of its name that inlines it wherever it is read, so the order of the files cannot change what is written.
    private readonly ConcurrentHashSet<ISymbol> inlineSymbols_ = new(SymbolEqualityComparer.Default);

    private sealed class PretreatmentChecker : CSharpSyntaxWalker {
      private readonly LuaSyntaxGenerator generator_;
      private readonly HashSet<INamedTypeSymbol> classTypes_ = new(SymbolEqualityComparer.Default);

      public PretreatmentChecker(LuaSyntaxGenerator generator) {
        generator_ = generator;
        foreach (SyntaxTree syntaxTree in generator.compilation_.SyntaxTrees) {
          Visit(syntaxTree.GetRoot());
        }
        Check();
      }

      private INamedTypeSymbol GetDeclaredSymbol(BaseTypeDeclarationSyntax node) {
        var semanticModel = generator_.compilation_.GetSemanticModel(node.SyntaxTree);
        return semanticModel.GetDeclaredSymbol(node);
      }

      private void VisitBaseTypeDeclaration(BaseTypeDeclarationSyntax node, SyntaxList<MemberDeclarationSyntax> members) {
        var typeSymbol = GetDeclaredSymbol(node);
        classTypes_.Add(typeSymbol);

        var types = members.OfType<BaseTypeDeclarationSyntax>();
        foreach (var type in types) {
          type.Accept(this);
        }
      }

      public override void VisitClassDeclaration(ClassDeclarationSyntax node) {
        VisitBaseTypeDeclaration(node, node.Members);
      }

      public override void VisitStructDeclaration(StructDeclarationSyntax node) {
        VisitBaseTypeDeclaration(node, node.Members);
      }

      public override void VisitInterfaceDeclaration(InterfaceDeclarationSyntax node) {
        var typeSymbol = GetDeclaredSymbol(node);
        classTypes_.Add(typeSymbol);
      }

      public override void VisitEnumDeclaration(EnumDeclarationSyntax node) {
        var typeSymbol = GetDeclaredSymbol(node);
        classTypes_.Add(typeSymbol);
      }

      // A record's nested types are the program's types too, as a class's are.
      public override void VisitRecordDeclaration(RecordDeclarationSyntax node) {
        VisitBaseTypeDeclaration(node, node.Members);
      }

      private void Check() {
        foreach (var type in classTypes_) {
          generator_.AddTypeSymbol(type);
          CheckImplicitInterfaceImplementation(type);
          CheckTypeName(type);
        }
        CheckNamespace();
      }

      private void CheckImplicitInterfaceImplementation(INamedTypeSymbol type) {
        if (type.TypeKind == TypeKind.Class && !type.IsStatic) {
          foreach (var baseInterface in type.AllInterfaces) {
            foreach (var interfaceMember in baseInterface.GetMembers().Where(i => !i.IsStatic)) {
              var implementationMember = type.FindImplementationForInterfaceMember(interfaceMember);
              if (implementationMember == null) {
                continue;
              }
              
              if (implementationMember.Kind == SymbolKind.Method) {
                var methodSymbol = (IMethodSymbol)implementationMember;
                if (methodSymbol.MethodKind != MethodKind.Ordinary) {
                  continue;
                }
              }

              var implementationType = implementationMember.ContainingType;
              if (!implementationType.EQ(type)) {
                if (!implementationType.AllInterfaces.Contains(baseInterface)) {
                  generator_.AddImplicitInterfaceImplementation(implementationMember, interfaceMember);
                  generator_.TryAddExtend(baseInterface, implementationType, true);
                }
              }
            }
          }

          if (IsExtendSelf(type)) {
            generator_.typesOfExtendSelf_.Add(type);
          }
        }
      }

      private static bool IsExtendSelf(INamedTypeSymbol typeSymbol) {
        if (typeSymbol.BaseType != null) {
          if (Utility.IsExtendSelf(typeSymbol, typeSymbol.BaseType)) {
            return true;
          }
        }

        foreach (var baseType in typeSymbol.Interfaces) {
          if (Utility.IsExtendSelf(typeSymbol, baseType)) {
            return true;
          }
        }

        return false;
      }

      private void CheckTypeName(INamedTypeSymbol type) {
        string name = type.Name;
        if (type.TypeParameters.IsEmpty) {
          // A nested type is kept in its outer type's table, where one named like a key of the core (__index, class,
          // __name__) took the key's place.
          if (LuaSyntaxNode.IsReservedWord(name) || (type.ContainingType != null && LuaSyntaxNode.IsMethodReservedWord(name))) {
            RefactorTypeName(type, name, 1);
            return;
          }
        } else {
          string newName = name + '_' + type.TypeParameters.Length;
          if (CheckTypeNameExists(classTypes_, type, newName)) {
            RefactorTypeName(type, name, 3);
            return;
          }
        }

        if (Utility.IsIdentifierIllegal(ref name)) {
          RefactorTypeName(type, name, 0);
        }
      }

      private void RefactorTypeName(INamedTypeSymbol type, string name, int index) {
        string newName = GetTypeOrNamespaceNewName(classTypes_, type, name, index);
        generator_.typeRefactorNames_.Add(type, newName);
      }

      private static string GetTypeOrNamespaceNewName(IEnumerable<ISymbol> allSymbols, ISymbol symbol, string name, int index = 0) {
        while (true) {
          string newName = Utility.GetNewIdentifierName(name, index);
          if (!CheckTypeNameExists(allSymbols, symbol, newName)) {
            return newName;
          }
        }
      }

      private static bool CheckTypeNameExists(IEnumerable<ISymbol> all, ISymbol type, string newName) {
        return all.Where(i => i.ContainingNamespace.EQ(type.ContainingNamespace)).Any(i => i.Name == newName);
      }

      private void CheckNamespace() {
        var all = classTypes_.SelectMany(i => i.ContainingNamespace.GetAllNamespaces())
          .Distinct(SymbolEqualityComparer.Default)
          .OfType<INamespaceSymbol>().ToArray();
        foreach (var symbol in all) {
          string name = symbol.Name;
          if (LuaSyntaxNode.IsReservedWord(name)) {
            RefactorNamespaceName(all, symbol, symbol.Name, 1);
          } else {
            if (Utility.IsIdentifierIllegal(ref name)) {
              RefactorNamespaceName(all, symbol, name, 0);
            }
          }
        }
      }

      private void RefactorNamespaceName(INamespaceSymbol[] all, INamespaceSymbol symbol, string name, int index) {
        string newName = GetTypeOrNamespaceNewName(all, symbol, name, index);
        generator_.namespaceRefactorNames_.Add(symbol, newName);
      }
    }

    private void DoPretreatment() {
      _ = new PretreatmentChecker(this);
    }

    // The names that are given to what is asked for first (a member's name among those it is numbered with, the names of the
    // members of a static class, a static local function's) are decided here, before the files are transformed, and in the order
    // of the declarations: a type's members as they are written, the static local functions in each of them as they are written.
    // Left to the transforms they went to the file that was read first, which with concurrent transforms is the one a thread
    // reached first. Whatever fails here is left for the transform to meet.
    private void DecideNamesInOrder() {
      foreach (var tree in compilation_.SyntaxTrees) {
        DecideNamesInOrder(GetSemanticModel(tree), tree.GetRoot());
      }
    }

    private void DecideNamesInOrder(SemanticModel semanticModel, SyntaxNode node) {
      foreach (var member in node.ChildNodes()) {
        switch (member) {
          case BaseNamespaceDeclarationSyntax or CompilationUnitSyntax:
            DecideNamesInOrder(semanticModel, member);
            break;
          case TypeDeclarationSyntax type:
            DecideNamesOfType(semanticModel, type);
            break;
        }
      }
    }

    private void DecideNamesOfType(SemanticModel semanticModel, TypeDeclarationSyntax type) {
      foreach (var member in type.Members) {
        if (member is TypeDeclarationSyntax nested) {
          DecideNamesOfType(semanticModel, nested);
          continue;
        }

        foreach (var symbol in GetNamedSymbols(semanticModel, member)) {
          TryDecideName(() => GetMemberName(symbol));
        }

        foreach (var localFunction in member.DescendantNodes().OfType<LocalFunctionStatementSyntax>()) {
          if (localFunction.Modifiers.IsStatic()) {
            TryDecideName(() => DecideStaticLocalFunctionName(semanticModel, localFunction));
          }
        }
      }

      // A record's positional parameters are its properties.
      if (type is RecordDeclarationSyntax { ParameterList: not null } && semanticModel.GetDeclaredSymbol(type) is INamedTypeSymbol typeSymbol) {
        foreach (var property in typeSymbol.GetMembers().OfType<IPropertySymbol>().Where(i => i.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is ParameterSyntax))) {
          TryDecideName(() => GetMemberName(property));
        }
      }
    }

    private static void TryDecideName(Action action) {
      try {
        action();
      } catch (Exception) {
        // The transform asks again and meets it as it always did.
      }
    }

    // What the transform asks the name of when it reaches the declaration (not a constant, which is read as its value).
    private static IEnumerable<ISymbol> GetNamedSymbols(SemanticModel semanticModel, MemberDeclarationSyntax member) {
      switch (member) {
        case MethodDeclarationSyntax or PropertyDeclarationSyntax or IndexerDeclarationSyntax or EventDeclarationSyntax: {
          var symbol = semanticModel.GetDeclaredSymbol(member);
          if (symbol != null) {
            yield return symbol;
          }
          break;
        }
        case BaseFieldDeclarationSyntax field when !field.Modifiers.Any(i => i.IsKind(SyntaxKind.ConstKeyword)): {
          foreach (var variable in field.Declaration.Variables) {
            var symbol = semanticModel.GetDeclaredSymbol(variable);
            if (symbol != null) {
              yield return symbol;
            }
          }
          break;
        }
      }
    }

    private void DecideStaticLocalFunctionName(SemanticModel semanticModel, LocalFunctionStatementSyntax localFunction) {
      if (semanticModel.GetDeclaredSymbol(localFunction) is not IMethodSymbol symbol || !LuaSyntaxNodeTransform.IsStaticLocalMethodEnableAddToType(symbol)) {
        return;
      }

      string name = symbol.Name;
      Utility.IsIdentifierIllegal(ref name);
      name = GetUniqueNameInType(symbol.ContainingType, name, newName => {
        if (LuaSyntaxNode.IsMethodReservedWord(newName)) {
          return false;
        }
        var body = LuaSyntaxNodeTransform.FindParentMethodBody(localFunction);
        Contract.Assert(body != null);
        return !LuaSyntaxNodeTransform.IsLocalVarExists(newName, body);
      });
      staticLocalFunctionNames_[symbol.OriginalDefinition] = name;
    }

    private void AddImplicitInterfaceImplementation(ISymbol implementationMember, ISymbol interfaceMember) {
      bool success = implicitInterfaceImplementations_.TryAdd(implementationMember, interfaceMember);
      if (success) {
        var containingType = implementationMember.ContainingType;
        var map = implicitInterfaceTypes_.GetOrDefault(containingType);
        if (map == null) {
          map = new Dictionary<ISymbol, ISymbol>(SymbolEqualityComparer.Default);
          implicitInterfaceTypes_.Add(containingType, map);
        }
        map.Add(interfaceMember, implementationMember);
      }
    }

    private ISymbol FindImplicitImplementationForInterfaceMember(INamedTypeSymbol typeSymbol, ISymbol interfaceMember) {
      var map = implicitInterfaceTypes_.GetOrDefault(typeSymbol);
      return map?.GetOrDefault(interfaceMember);
    }

    private bool IsImplicitInterfaceImplementation(ISymbol symbol) {
      return implicitInterfaceImplementations_.ContainsKey(symbol);
    }

    private static bool IsModuleAutoField(ISymbol symbol) {
      var method = symbol.Kind == SymbolKind.Property ? ((IPropertySymbol)symbol).GetMethod : ((IEventSymbol)symbol).AddMethod;
      return method != null && method.GetAttributes().HasCompilerGeneratedAttribute();
    }

    private bool IsPropertyFieldInternal(IPropertySymbol symbol) {
      if (symbol.IsOverridable() || symbol.IsInterfaceImplementation()) {
        return false;
      }

      if (IsFromModuleOnly(symbol)) {
        return IsModuleAutoField(symbol);
      }

      if (IsFromAssembly(symbol)) {
        return false;
      }

      return IsAutoProperty(symbol);
    }

    internal bool IsPropertyTemplate(IPropertySymbol symbol) {
      return isPropertyTemplates_.GetOrAdd(symbol, symbol => {
        var node = symbol.GetDeclaringSyntaxNode();
        if (node == null) {
          return false;
        } else {
          return HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Get)
            || HasCSharpLuaAttribute(symbol.GetDeclaringSyntaxNode(), LuaDocumentStatement.AttributeFlags.Set);
        }
      });
    }

    internal bool IsPropertyField(IPropertySymbol symbol) {
      return isFieldProperties_.GetOrAdd(symbol, symbol => {
        bool? isMateField = XmlMetaProvider.IsPropertyField(symbol);
        return isMateField ?? (!IsImplicitInterfaceImplementation(symbol) && IsPropertyFieldInternal(symbol));
      });
    }

    private bool IsEventFieldInternal(IEventSymbol symbol) {
      if (symbol.IsOverridable() || symbol.IsInterfaceImplementation()) {
        return false;
      }

      if (IsFromModuleOnly(symbol)) {
        return IsModuleAutoField(symbol);
      }

      if (IsFromAssembly(symbol)) {
        return false;
      }

      var node = symbol.GetDeclaringSyntaxNode();
      if (node != null) {
        return node.IsKind(SyntaxKind.VariableDeclarator);
      }

      return false;
    }

    internal bool IsEventField(IEventSymbol symbol) {
      return isFieldEvents_.GetOrAdd(symbol, symbol =>
        !IsImplicitInterfaceImplementation(symbol) && IsEventFieldInternal(symbol));
    }

    internal bool IsPropertyFieldOrEventField(ISymbol symbol) {
      return symbol switch {
        IPropertySymbol propertySymbol => IsPropertyField(propertySymbol),
        IEventSymbol eventSymbol => IsEventField(eventSymbol),
        _ => false
      };
    }

    public bool IsMoreThanLocalVariables(ISymbol symbol) {
      // A call of a generic method names a constructed method (Own<T>() in a generic caller), which is not found among its
      // type's members, which hold the method as it is declared: it read as the first one of its class, a local, while its
      // definition past the limit was written on the class's table.
      symbol = symbol.OriginalDefinition;
      Contract.Assert(IsFromCode(symbol));
      return isMoreThanLocalVariables_.GetOrAdd(symbol, symbol => {
        const int kMaxLocalVariablesCount = LuaSyntaxNode.kLocalVariablesMaxCount - 5;
        var methods = symbol.ContainingType.GetMembers().Where(i => {
          switch (i.Kind) {
            case SymbolKind.Method: {
              var method = (IMethodSymbol)i;
              switch (method.MethodKind) {
                case MethodKind.Constructor: {
                  return false;
                }
                case MethodKind.PropertyGet:
                case MethodKind.PropertySet: {
                  if (IsPropertyField((IPropertySymbol)method.AssociatedSymbol)) {
                    return false;
                  }
                  break;
                }
                case MethodKind.EventAdd:
                case MethodKind.EventRaise:
                case MethodKind.EventRemove: {
                  if (IsEventField((IEventSymbol)method.AssociatedSymbol)) {
                    return false;
                  }
                  break;
                }
              }

              return true;
            }
            case SymbolKind.Field: {
              var field = (IFieldSymbol)i;
              if (field.IsStringConstNotInline()) {
                return true;
              }
              if (field.IsStatic && field.IsPrivate()) {
                return true;
              }
              break;
            }
          }
          return false;
        }).ToList();

        int index = 0;
        switch (symbol.Kind) {
          case SymbolKind.Field:
          case SymbolKind.Method: {
            index = methods.FindIndex(i => i.EQ(symbol));
            break;
          }
          case SymbolKind.Property:
          case SymbolKind.Event: {
            index = methods.FindIndex(i => i.Kind == SymbolKind.Method && symbol.EQ(((IMethodSymbol)i).AssociatedSymbol)) + 1;
            break;
          }
        }

        bool isMoreThanLocalVariables = index + symbol.ContainingType.Constructors.Length > kMaxLocalVariablesCount;
        return isMoreThanLocalVariables;
      });
    }

    internal bool IsMoreThanUpValueStaticCtorField(ISymbol symbol) {
      if (IsStaticCtorField(symbol)) {
        var definitionType = symbol.ContainingType.OriginalDefinition;
        var set = isMoreThanUpValueStaticFields_.GetOrAdd(definitionType, definitionType => {
          var methodSymbol = (IMethodSymbol)definitionType.GetMembers().First(
            i => i.Kind == SymbolKind.Method 
            && ((IMethodSymbol)i).MethodKind == MethodKind.StaticConstructor);
          int maxCount = GetMethodMaxUpValueCount(methodSymbol);
          var others = definitionType.GetMembers().Where(IsStaticCtorField).Skip(maxCount);
          return new HashSet<ISymbol>(others, SymbolEqualityComparer.Default);
        });
        return set.Contains(symbol.OriginalDefinition);
      }
      return false;
    }

    private bool IsStaticCtorField(ISymbol symbol) {
      if (Setting.IsClassic && symbol.IsStatic && symbol.Kind == SymbolKind.Field) {
        var field = (IFieldSymbol)symbol;
        if (!field.IsConst && !field.Type.IsImmutable() && (field.IsReadOnly || IsPrivate(symbol))) {
          var variableDeclarator = (VariableDeclaratorSyntax)field.GetDeclaringSyntaxNode();
          if (variableDeclarator?.Initializer?.Value.IsNull() == false) {
            return true;
          }
        }
      }
      return false;
    }

    private int GetStaticCtorFieldNeedUpValueCount(IMethodSymbol methodSymbol) {
      Contract.Assert(methodSymbol.MethodKind == MethodKind.StaticConstructor);
      int initializerCount = 0;
      HashSet<ISymbol> types = new(SymbolEqualityComparer.Default);
      var fields = methodSymbol.ContainingType.GetMembers().Where(IsStaticCtorField);
      foreach (IFieldSymbol field in fields) {
        ++initializerCount;
        var node = (VariableDeclaratorSyntax)field.GetDeclaringSyntaxNode();
        var valueExpression = node.Initializer.Value;
        if (valueExpression.IsKind(SyntaxKind.ArrayCreationExpression) || valueExpression.IsKind(SyntaxKind.ObjectCreationExpression)) {
          types.Add(field.Type);
        } else {
          SemanticModel semanticModel = GetSemanticModel(valueExpression.SyntaxTree);
          if (semanticModel.IsUserConversion(valueExpression, out var symbol)) {
            types.Add(symbol);
          }
        }
      }
      return initializerCount + types.Count;
    }

    internal int GetMethodMaxUpValueCount(IMethodSymbol methodSymbol) {
      int count = LuaSyntaxNode.kUpvaluesMaxCount - 2;
      if (methodSymbol?.MethodKind == MethodKind.StaticConstructor) {
        count -= GetStaticCtorFieldNeedUpValueCount(methodSymbol);
      }
      return count;
    }

    internal void AddInlineSymbol(IMethodSymbol symbol) {
      inlineSymbols_.Add(
        symbol.MethodKind == MethodKind.PropertyGet
          ? symbol.AssociatedSymbol
          : symbol);
    }

    internal bool IsInlineSymbol(ISymbol symbol) {
      return inlineSymbols_.Contains(symbol);
    }

    private IEnumerable<ISymbol> AllInterfaceImplementations(ISymbol symbol) {
      var interfaceImplementations = symbol.InterfaceImplementations();
      var implicitImplementations = implicitInterfaceImplementations_.GetOrDefault(symbol);
      if (implicitImplementations != null) {
        interfaceImplementations = interfaceImplementations.Concat(implicitImplementations);
      }
      return interfaceImplementations;
    }

    private int AllInterfaceImplementationsCount(ISymbol symbol) {
      int count = 0;
      var implicitImplementations = implicitInterfaceImplementations_.GetOrDefault(symbol);
      if (implicitImplementations != null) {
        count = implicitImplementations.Count;
      }
      count += symbol.InterfaceImplementations().Count();
      return count;
    }

    internal bool HasStaticCtor(INamedTypeSymbol typeSymbol) {
      return typesOfExtendSelf_.Contains(typeSymbol) || IsExplicitStaticCtorExists(typeSymbol);
    }

    internal bool IsExtendExists(INamedTypeSymbol typeSymbol) {
      var set = GetExtendChildren(typeSymbol);
      return set?.Count > 0;
    }

    internal bool IsSealed(INamedTypeSymbol typeSymbol) {
      return typeSymbol.IsSealed || (!Setting.IsModule && !IsExtendExists(typeSymbol));
    }

    internal bool IsReadOnlyStruct(ITypeSymbol symbol) {
      if (symbol.IsValueType && symbol.TypeKind != TypeKind.TypeParameter) {
        return symbol.IsReadOnly || XmlMetaProvider.IsTypeReadOnly((INamedTypeSymbol)symbol);
      }
      return false;
    }

    internal bool IsExplicitStaticCtorExists(INamedTypeSymbol typeSymbol) {
      var constructor = typeSymbol.StaticConstructors.SingleOrDefault();
      if (constructor != null) {
        if (!constructor.IsImplicitlyDeclared) {
          return true;
        }

        if (IsInitFieldExists(typeSymbol, true)) {
          return true;
        }
      }

      return false;
    }

    internal bool IsBaseExplicitCtorExists(INamedTypeSymbol baseType) {
      while (baseType != null && !baseType.IsSystemObjectOrValueType()) {
        var constructor = baseType.InstanceConstructors.FirstOrDefault();
        if (constructor != null) {
          if (!constructor.IsImplicitlyDeclared) {
            return true;
          }

          if (IsInitFieldExists(baseType, false)) {
            return true;
          }
        }

        baseType = baseType.BaseType;
      }
      return false;
    }

    private bool IsInitFieldExists<T>(IEnumerable<T> fieldSymbols, Func<T, ITypeSymbol> fieldTypeFunc, Func<SyntaxNode, ExpressionSyntax> fieldValueFunc) where T : ISymbol {
      foreach (var field in fieldSymbols) {
        var fieldType = fieldTypeFunc(field);
        if (fieldType.IsCustomValueType() && !fieldType.IsNullableType()) {
          return true;
        }

        var node = field.GetDeclaringSyntaxNode();
        if (node != null) {
          var valueExpression = fieldValueFunc(node);
          if (valueExpression != null) {
            var valueKind = valueExpression.Kind();
            if (valueKind != SyntaxKind.NullLiteralExpression) {
              bool isImmutable = fieldType.IsImmutable() && valueKind.IsLiteralExpression() && IsTextKeptOnClassTable(field, fieldType, field.IsStatic);
              if (!isImmutable) {
                return true;
              }
            }
          }
        }
      }

      return false;
    }

    private bool IsInitFieldExists(INamedTypeSymbol symbol, bool isStatic) {
      var members = symbol.GetMembers().Where(i => i.IsStatic == isStatic).ToArray();
      var fields = members.OfType<IFieldSymbol>();
      if (IsInitFieldExists(fields, i => i.Type, node => ((VariableDeclaratorSyntax)node).Initializer?.Value)) {
        return true;
      }

      var properties = members.OfType<IPropertySymbol>();
      if (IsInitFieldExists(properties, i => i.Type, node => (node as PropertyDeclarationSyntax)?.Initializer?.Value)) {
        return true;
      }

      return false;
    }

    #region type and namespace refactor

    private readonly Dictionary<INamespaceSymbol, string> namespaceRefactorNames_ = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, string> typeRefactorNames_ = new(SymbolEqualityComparer.Default);

    private string GetTypeRefactorName(INamedTypeSymbol symbol) {
      return typeRefactorNames_.GetOrDefault(symbol);
    }

    internal LuaIdentifierNameSyntax GetTypeDeclarationName(INamedTypeSymbol typeSymbol) {
      string name = GetTypeRefactorName(typeSymbol);
      if (name == null) {
        name = typeSymbol.Name;
        int typeParametersCount = typeSymbol.TypeParameters.Length;
        if (typeParametersCount > 0) {
          name += "_" + typeParametersCount;
        }
      }
      return name;
    }

    internal LuaExpressionSyntax GetTypeName(ISymbol symbol, LuaSyntaxNodeTransform transform = null) {
      switch (symbol.Kind) {
        case SymbolKind.TypeParameter: {
          return symbol.Name;
        }
        case SymbolKind.ArrayType: {
          var arrayType = (IArrayTypeSymbol)symbol;
          transform?.AddGenericTypeCounter();
          var elementType = GetTypeName(arrayType.ElementType, transform);
          transform?.SubGenericTypeCounter();
          var invocation = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Array, elementType);
          if (arrayType.Rank > 1) {
            invocation.AddArgument(arrayType.Rank.ToString(CultureInfo.InvariantCulture));
          }
          LuaExpressionSyntax luaExpression = invocation;
          transform?.ImportGenericTypeName(ref luaExpression, arrayType);
          return luaExpression;
        }
        case SymbolKind.PointerType: {
          var pointType = (IPointerTypeSymbol)symbol;
          var elementTypeExpression = GetTypeName(pointType.PointedAtType, transform);
          LuaExpressionSyntax luaExpression = new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Array, elementTypeExpression);
          transform?.ImportGenericTypeName(ref luaExpression, pointType);
          return luaExpression;
        }
        case SymbolKind.DynamicType: {
          return LuaIdentifierNameSyntax.Object;
        }
      }

      var namedTypeSymbol = (INamedTypeSymbol)symbol;
      if (IsConstantEnum(namedTypeSymbol)) {
        return GetTypeName(namedTypeSymbol.EnumUnderlyingType, transform);
      }

      if (namedTypeSymbol.IsDelegateType()) {
        if (transform?.IsMetadataTypeName == true) {
          var delegateMethod = namedTypeSymbol.DelegateInvokeMethod;
          Contract.Assert(delegateMethod != null);
          if (!delegateMethod.Parameters.IsEmpty || !delegateMethod.ReturnsVoid) {
            var arguments = delegateMethod.Parameters.Select(i => GetTypeName(i.Type, transform)).ToList();
            var argument = delegateMethod.ReturnsVoid ? LuaIdentifierNameSyntax.SystemVoid : GetTypeName(delegateMethod.ReturnType, transform);
            arguments.Add(argument);
            return new LuaInvocationExpressionSyntax(LuaIdentifierNameSyntax.Delegate, arguments); ;
          }
        }
        return LuaIdentifierNameSyntax.Delegate;
      }

      if (namedTypeSymbol.IsAnonymousType) {
        return LuaIdentifierNameSyntax.AnonymousType;
      }
      
      if (namedTypeSymbol.IsSystemTuple()) {
        return LuaIdentifierNameSyntax.Tuple;
      }

      if (transform?.IsNoneGenericTypeCounter == true) {
        var curTypeDeclaration = transform.CurTypeDeclaration;
        if (curTypeDeclaration != null && curTypeDeclaration.CheckTypeName(namedTypeSymbol, out var classIdentifier)) {
          return classIdentifier;
        }
      }

      var typeName = GetTypeShortName(namedTypeSymbol, transform);
      var typeArguments = GetTypeArguments(namedTypeSymbol, transform);
      if (typeArguments.Count == 0) {
        return typeName;
      }

      {
        if (XmlMetaProvider.IsTypeIgnoreGeneric(namedTypeSymbol)) {
          string name = typeName.ValueText;
          int genericTokenPos = name.LastIndexOf('_');
          if (genericTokenPos != -1) {
            return name[..genericTokenPos];
          }
          return typeName;
        }

        var invocationExpression = new LuaInvocationExpressionSyntax(typeName);
        invocationExpression.AddArguments(typeArguments);
        LuaExpressionSyntax luaExpression = invocationExpression;
        transform?.ImportGenericTypeName(ref luaExpression, namedTypeSymbol);
        return luaExpression;
      }
    }

    private List<LuaExpressionSyntax> GetTypeArguments(INamedTypeSymbol typeSymbol, LuaSyntaxNodeTransform transform) {
      List<LuaExpressionSyntax> typeArguments = new List<LuaExpressionSyntax>();
      FillExternalTypeArgument(typeArguments, typeSymbol, transform);
      FillTypeArguments(typeArguments, typeSymbol, transform);
      return typeArguments;
    }

    private void FillExternalTypeArgument(List<LuaExpressionSyntax> typeArguments, INamedTypeSymbol typeSymbol, LuaSyntaxNodeTransform transform) {
      var externalType = typeSymbol.ContainingType;
      if (externalType != null) {
        FillExternalTypeArgument(typeArguments, externalType, transform);
        FillTypeArguments(typeArguments, externalType, transform);
      }
    }

    private void FillTypeArguments(List<LuaExpressionSyntax> typeArguments, INamedTypeSymbol typeSymbol, LuaSyntaxNodeTransform transform) {
      if (typeSymbol.TypeArguments.Length > 0) {
        transform?.AddGenericTypeCounter();
        foreach (var typeArgument in typeSymbol.TypeArguments) {
          if (typeArgument.Kind == SymbolKind.ErrorType) {
            break;
          }
          var typeArgumentExpression = GetTypeName(typeArgument, transform);
          typeArguments.Add(typeArgumentExpression);
        }
        transform?.SubGenericTypeCounter();
      }
    }

    private string GetNamespaceNames(IEnumerable<INamespaceSymbol> symbols) {
      var names = symbols.Select(i => namespaceRefactorNames_.GetOrDefault(i, i.Name));
      return string.Join(".", names);
    }

    private string GetNamespaceMapName(INamespaceSymbol symbol, string original) {
      if (IsFromCode(symbol)) {
        return GetNamespaceNames(symbol.GetAllNamespaces());
      }

      return XmlMetaProvider.GetNamespaceMapName(symbol, original);
    }

    internal string GetNamespaceDefineName(INamespaceSymbol symbol, BaseNamespaceDeclarationSyntax node) {
      string original = node.Name.ToString();
      if (original == symbol.Name) {
        return namespaceRefactorNames_.GetOrDefault(symbol, original);
      }

      var namespaces = new List<INamespaceSymbol> { symbol };
      do {
        symbol = symbol.ContainingNamespace;
        namespaces.Add(symbol);
        IEnumerable<INamespaceSymbol> symbols = namespaces;
        symbols = symbols.Reverse();
        string symbolsName = string.Join(".", symbols.Select(i => i.Name));
        if (symbolsName == original) {
          return GetNamespaceNames(symbols);
        }
      } while (!symbol.IsGlobalNamespace);
      throw new InvalidOperationException();
    }

    internal LuaIdentifierNameSyntax GetTypeShortName(ISymbol symbol, LuaSyntaxNodeTransform transform = null) {
      var typeSymbol = (INamedTypeSymbol)symbol.OriginalDefinition;
      string name = typeSymbol.GetTypeShortName(GetNamespaceMapName, GetTypeRefactorName, transform);
      string newName = XmlMetaProvider.GetTypeMapName(typeSymbol, name);
      if (newName != null) {
        name = newName;
      }
      if (transform != null) {
        if (transform.IsNoImportTypeName) {
          if (!name.StartsWith(LuaIdentifierNameSyntax.System.ValueText, StringComparison.Ordinal) && !name.StartsWith(LuaIdentifierNameSyntax.Class.ValueText, StringComparison.Ordinal)) {
            name = LuaIdentifierNameSyntax.Global.ValueText + '.' + name;
          }
        } else {
          var newImportName = transform.ImportTypeName(name, (INamedTypeSymbol)symbol);
          if (newImportName != null) {
            return newImportName;
          }
        }
      }
      return name;
    }

    #endregion


    #region HasCSharpLuaAttribute 

    private readonly ConcurrentDictionary<SyntaxNode, string> syntaxNodeDocumentTrivia_ = new ();

    public bool HasMetadataAttribute(ISymbol symbol) {
      var node = symbol.GetDeclaringSyntaxNode();
      if (node != null) {
        return HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Metadata);
      }
      return false;
    }

    public bool HasParamsAttribute(ISymbol symbol) {
      var node = symbol.GetDeclaringSyntaxNode();
      if (node != null) {
        return HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Params);
      }
      return false;
    }

    public bool HasCSharpLuaAttribute(SyntaxNode node, LuaDocumentStatement.AttributeFlags attribute) {
      return HasCSharpLuaAttribute(node, attribute, out _);
    }

    private string GetSyntaxNodeDocumentTriviaStr(SyntaxNode node) {
      return syntaxNodeDocumentTrivia_.GetOrAdd(node, node => {
        var documentTrivia = node.GetLeadingTrivia().FirstOrDefault(i => i.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        return documentTrivia != default ? documentTrivia.ToString() : null;
      });
    }

    public bool HasCSharpLuaAttribute(SyntaxNode node, LuaDocumentStatement.AttributeFlags attribute, out string text) {
      text = null;
      string document = GetSyntaxNodeDocumentTriviaStr(node);
      if (document != null && document.Contains(LuaDocumentStatement.ToString(attribute))) {
        text = document;
        return true;
      }
      return false;
    }

    public string GetCodeTemplateFromAttribute(ISymbol symbol) {
      var node = symbol.GetDeclaringSyntaxNode();
      if (node != null) {
        if (symbol.Kind == SymbolKind.Field) {
          node = node.Parent.Parent;
        }
        if (HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Template, out string text)) {
          return GetCodeTemplateFromAttributeText(text, codeTemplateAttributeRegex_);
        }
      } else if (symbol.Kind == SymbolKind.Field) {
        Contract.Assert(IsFromAssembly(symbol));
        return XmlMetaProvider.GetFieldMetadata(symbol.GetDocumentationCommentId());
      } else {
        string xml = symbol.GetDocumentationCommentXml();
        if (xml != null) {
          return GetCodeTemplateFromAttributeText(xml, codeTemplateAttributeRegex_);
        }
      }
      return null;
    }

    public (string get, string set) GetPropertyTemplateFromAttribute(ISymbol symbol) {
      var node = symbol.GetDeclaringSyntaxNode();
      string get = null;
      string set = null;
      if (node != null) {
        if (symbol.Kind == SymbolKind.Field) {
          node = node.Parent.Parent;
        }
        if (HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Get, out string getText)) {
          get = GetCodeTemplateFromAttributeText(getText, codeGetAttributeRegex_);
        }
        if (HasCSharpLuaAttribute(node, LuaDocumentStatement.AttributeFlags.Set, out string setText)) {
          set = GetCodeTemplateFromAttributeText(setText, codeSetAttributeRegex_);
        }
      }
      return (get, set);
    }

    private static readonly Regex codeTemplateAttributeRegex_ = new(@"@CSharpLua.Template\s*=\s*(.+)\s*", RegexOptions.Compiled);
    private static readonly Regex codeGetAttributeRegex_ = new(@"@CSharpLua.Get\s*=\s*(.+)\s*", RegexOptions.Compiled);
    private static readonly Regex codeSetAttributeRegex_ = new(@"@CSharpLua.Set\s*=\s*(.+)\s*", RegexOptions.Compiled);

    internal static string TryGetCodeTemplateFromAttributeText(string document) {
      return document is null ? null : GetCodeTemplateFromAttributeText(document, codeTemplateAttributeRegex_);
    }

    private static string GetCodeTemplateFromAttributeText(string document, Regex regex) {
      var matches = regex.Matches(document);
      if (matches.Count > 0) {
        string text = matches[0].Groups[1].Value;
        return text.Trim().Trim('"');
      }
      return null;
    }

    public bool IsFromCode(ISymbol symbol) {
      var syntaxReferences = symbol.DeclaringSyntaxReferences;
      if (syntaxReferences.IsEmpty) {
        return false;
      }
      return !HasCSharpLuaAttribute(syntaxReferences.First().GetSyntax(), LuaDocumentStatement.AttributeFlags.Ignore);
    }

    public bool IsFromAssembly(ISymbol symbol) {
      return !IsFromCode(symbol);
    }

    public bool IsAbsoluteFromCode(ITypeSymbol symbol) {
      // A class marked Ignore is written by someone else, which may define it only once the script has loaded (a map's
      // build does, in System.init), so a generic type over it is made after the types are defined, as one over a class of
      // the code is.
      if (IsFromCode(symbol) || !symbol.DeclaringSyntaxReferences.IsEmpty) {
        return true;
      }

      switch (symbol.Kind) {
        case SymbolKind.ArrayType: {
          var arrayType = (IArrayTypeSymbol)symbol;
          if (IsAbsoluteFromCode(arrayType.ElementType)) {
            return true;
          }
          break;
        }
        case SymbolKind.NamedType: {
          var nameTypeSymbol = (INamedTypeSymbol)symbol;
          foreach (var typeArgument in nameTypeSymbol.TypeArguments) {
            if (IsAbsoluteFromCode(typeArgument)) {
              return true;
            }
          }
          break;
        }
      }

      return false;
    }

    public bool IsAutoProperty(IPropertySymbol symbol) {
      var node = symbol.GetDeclaringSyntaxNode();
      if (node != null) {
        switch (node.Kind()) {
          case SyntaxKind.PropertyDeclaration: {
              var property = (PropertyDeclarationSyntax)node;
              bool hasGet = false;
              bool hasSet = false;
              if (property.AccessorList != null) {
                foreach (var accessor in property.AccessorList.Accessors) {
                  if (accessor.Body != null || accessor.ExpressionBody != null) {
                    if (accessor.IsKind(SyntaxKind.GetAccessorDeclaration)) {
                      Contract.Assert(!hasGet);
                      hasGet = true;
                    } else {
                      Contract.Assert(!hasSet);
                      hasSet = true;
                    }
                  }
                }
              } else {
                Contract.Assert(!hasGet);
                hasGet = true;
              }
              bool isField = !hasGet && !hasSet;
              if (isField) {
                if (HasCSharpLuaAttribute(property, LuaDocumentStatement.AttributeFlags.NoField)) {
                  isField = false;
                }
              }
              return isField;
            }
          case SyntaxKind.IndexerDeclaration: {
              return false;
            }
          case SyntaxKind.AnonymousObjectMemberDeclarator: {
              return true;
            }
          case SyntaxKind.Parameter: {
              return true;
            }
          default: {
              throw new InvalidOperationException();
            }
        }
      }
      return false;
    }

    #endregion
  }
}
