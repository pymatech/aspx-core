using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AspxCompat;

internal sealed record ApplicationAssembly(Assembly Assembly, ImmutableArray<byte> Image);

internal sealed record CompiledPage(ParsedPage Markup, Type PageType, Type? MasterType, IReadOnlyDictionary<int, MethodInfo> Expressions);

internal sealed class PageCompiler(AspxCompatibilityOptions options)
{
    private readonly ConcurrentDictionary<string, Lazy<CompiledPage>> cache = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public CompiledPage Get(string path) =>
        cache.GetOrAdd(path, p => new Lazy<CompiledPage>(() => Compile(p))).Value;

    private CompiledPage Compile(string path)
    {
        var parsed = MarkupParser.Parse(MasterPageComposer.Compose(File.ReadAllText(path), path, options), options);
        var codePath = ResolveFile(Path.GetDirectoryName(path)!, parsed.CodeFile);
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var paths = new List<string> { codePath };
        var designerPath = path + ".designer.cs";
        if (File.Exists(designerPath)) paths.Add(designerPath);
        if (parsed.Master is { } master)
        {
            paths.Add(ResolveFile(Path.GetDirectoryName(master.Path)!, master.CodeFile));
            var masterDesigner = master.Path + ".designer.cs";
            if (File.Exists(masterDesigner)) paths.Add(masterDesigner);
        }
        var trees = paths.Distinct(pathComparer)
            .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), path: p))
            .ToList();

        var application = options.Application;
        var references = References(options);
        if (application != null)
            references.Add(MetadataReference.CreateFromImage(application.Image));
        // Every page assembly shares one name so the application assembly can expose its internals.
        var compilation = CSharpCompilation.Create(
            PageAssemblyName, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var expressions = parsed.Expressions;
        var orphan = expressions.FirstOrDefault(e => e.IsMaster && parsed.Master == null);
        if (orphan != null)
            throw new InvalidOperationException($"{orphan.Path}({orphan.Line}): Server expressions in a master page require a code-behind.");

        var generated = new StringBuilder("#nullable disable\n");
        foreach (var ns in new[] { "System", "System.Collections.Generic", "System.Linq", "System.Web", "System.Web.UI", "System.Web.UI.WebControls" }
            .Concat(options.Namespaces).Distinct())
            generated.Append("using ").Append(ns).Append(";\n");
        void GenerateMembers(string className, IEnumerable<(string Id, Type Type)> fields, bool isMaster)
        {
            var symbol = compilation.GetTypeByMetadataName(className);
            var separator = className.LastIndexOf('.');
            var ns = separator < 0 ? null : className[..separator];
            var name = className[(separator + 1)..];
            if (ns != null) generated.Append("namespace ").Append(ns).Append(" {\n");
            generated.Append("public partial class ").Append(name).Append(" {\n");
            foreach (var (id, type) in fields)
                if (symbol?.GetMembers(id).OfType<IFieldSymbol>().Any() != true)
                    generated.Append("protected global::").Append(type.FullName!.Replace('+', '.')).Append(' ').Append(id).Append(";\n");
            foreach (var expression in expressions.Where(e => e.IsMaster == isMaster))
            {
                generated.Append("public object __AspxExpression").Append(expression.Index)
                    .Append("(global::System.Web.UI.Control __container) {\n");
                if (expression.InItemTemplate)
                {
                    generated.Append("var Container = (global::System.Web.UI.WebControls.ListViewDataItem)__container;\n");
                    if (expression.ItemType.Length > 0)
                        generated.Append("var Item = (global::").Append(expression.ItemType).Append(")Container.DataItem;\n");
                }
                generated.Append("return (\n#line ")
                    .Append(expression.Line).Append(" \"").Append(expression.Path).Append("\"\n")
                    .Append(expression.Code).Append("\n#line default\n); }\n");
            }
            generated.Append("}\n");
            if (ns != null) generated.Append("}\n");
        }

        IEnumerable<(string, Type)> Fields(bool isMaster) =>
            parsed.Fields.Where(f => f.IsMaster == isMaster && f.Required).Select(f => (f.Id, f.Type));

        GenerateMembers(parsed.ClassName, Fields(false), isMaster: false);
        if (parsed.Master is { } masterDefinition)
            GenerateMembers(masterDefinition.ClassName, Fields(true), isMaster: true);
        compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(generated.ToString(), path: path + ".generated.cs"));
        using var output = new MemoryStream(Emit(compilation, "Page"));
        var assembly = new PageLoadContext(application?.Assembly).LoadFromStream(output);
        var type = assembly.GetType(parsed.ClassName, throwOnError: true)!;
        if (!typeof(System.Web.UI.Page).IsAssignableFrom(type) || type.IsAbstract)
            throw new InvalidOperationException($"{path}: '{parsed.ClassName}' must be a non-abstract System.Web.UI.Page.");
        Type? masterType = null;
        if (parsed.Master is { } masterInfo)
        {
            masterType = assembly.GetType(masterInfo.ClassName, throwOnError: true)!;
            if (!typeof(System.Web.UI.MasterPage).IsAssignableFrom(masterType) || masterType.IsAbstract)
                throw new InvalidOperationException($"{masterInfo.Path}: '{masterInfo.ClassName}' must be a non-abstract System.Web.UI.MasterPage.");
        }
        var methods = expressions.ToDictionary(e => e.Index,
            e => (e.IsMaster ? masterType! : type).GetMethod("__AspxExpression" + e.Index)!);
        return new CompiledPage(parsed, type, masterType, methods);
    }

    private const string PageAssemblyName = "AspxPages";

    private sealed class PageLoadContext(Assembly? application) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName assemblyName) =>
            application != null && assemblyName.Name == application.GetName().Name ? application : null;
    }

    private static List<MetadataReference> References(AspxCompatibilityOptions options)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("The runtime did not provide platform assembly references."))
            .Split(Path.PathSeparator)
            .Append(typeof(System.Web.UI.Page).Assembly.Location)
            .Concat(options.Controls.Values.Select(t => t.Assembly.Location))
            .Concat(options.References.Select(a => a.Location))
            .Distinct(comparer)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
    }

    private static byte[] Emit(CSharpCompilation compilation, string kind)
    {
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        return result.Success
            ? output.ToArray()
            : throw new InvalidOperationException($"{kind} compilation failed:" + Environment.NewLine +
                string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    }

    /// <summary>Compiles the registered shared sources once so every page sees the same types.</summary>
    internal static ApplicationAssembly CompileApplication(AspxCompatibilityOptions options)
    {
        var trees = options.SourceFiles.Distinct()
            .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), path: p))
            .Append(CSharpSyntaxTree.ParseText(
                $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{PageAssemblyName}\")]"));
        var image = Emit(CSharpCompilation.Create("AspxApplication_" + Guid.NewGuid().ToString("N"), trees, References(options),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)), "Application");
        using var stream = new MemoryStream(image);
        return new ApplicationAssembly(AssemblyLoadContext.Default.LoadFromStream(stream), [.. image]);
    }

    private static string ResolveFile(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (File.Exists(path)) return path;
        var matches = Directory.EnumerateFiles(directory)
            .Where(file => string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new FileNotFoundException("Code-behind file not found.", path),
            _ => throw new InvalidOperationException($"Ambiguous code-behind filename '{fileName}' in '{directory}'.")
        };
    }
}
