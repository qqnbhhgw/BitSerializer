using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using BitSerializer;
using BitSerializer.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Shouldly;

namespace BitSerializer.Generator.Tests;

internal sealed record GeneratorRunOutput(
    ImmutableArray<Diagnostic> GeneratorDiagnostics,
    ImmutableArray<Diagnostic> CompilationDiagnostics,
    IReadOnlyDictionary<string, string> GeneratedSources,
    GeneratorDriverRunResult DriverResult,
    CSharpCompilation OutputCompilation)
{
    public string GetGeneratedSource(string hintNameSubstring)
    {
        var match = GeneratedSources.FirstOrDefault(kv =>
            kv.Key.Contains(hintNameSubstring, StringComparison.Ordinal));
        match.Key.ShouldNotBeNull(
            $"Expected a generated file matching '{hintNameSubstring}'. Available: [{string.Join(", ", GeneratedSources.Keys)}]");
        return match.Value;
    }
}

internal static class GeneratorTestHarness
{
    private static readonly Lazy<ImmutableArray<MetadataReference>> CachedReferences = new(BuildMetadataReferences);

    private static ImmutableArray<MetadataReference> BuildMetadataReferences()
    {
        var refs = new List<MetadataReference>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(path) && seenPaths.Add(path))
                    refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        string bitSerializerPath = typeof(BitSerializeAttribute).Assembly.Location;
        if (!string.IsNullOrEmpty(bitSerializerPath) && seenPaths.Add(bitSerializerPath))
            refs.Add(MetadataReference.CreateFromFile(bitSerializerPath));

        return refs.ToImmutableArray();
    }

    public static CSharpCompilation CreateCompilation(bool includeImplicitUsings, params string[] sources)
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
        var allSources = includeImplicitUsings
            ? new[] { "global using System;" }.Concat(sources).ToArray()
            : sources;
        var trees = allSources.Select((s, i) => CSharpSyntaxTree.ParseText(s, parseOptions, path: $"TestSource{i}.cs")).ToArray();

        return CSharpCompilation.Create(
            assemblyName: "BitSerializerGeneratorTestAssembly",
            syntaxTrees: trees,
            references: CachedReferences.Value,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
    }

    public static CSharpCompilation CreateCompilation(params string[] sources)
        => CreateCompilation(includeImplicitUsings: true, sources);

    public static GeneratorRunOutput Run(bool includeImplicitUsings, params string[] sources)
    {
        var compilation = CreateCompilation(includeImplicitUsings, sources);
        var generator = new BitSerializerGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            parseOptions: (CSharpParseOptions)compilation.SyntaxTrees[0].Options);

        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out var outputCompilation,
            out var generatorDiagnostics);

        var runResult = driver.GetRunResult();
        var generatedSources = runResult.Results
            .SelectMany(r => r.GeneratedSources)
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString(), StringComparer.Ordinal);

        return new GeneratorRunOutput(
            generatorDiagnostics,
            outputCompilation.GetDiagnostics(),
            generatedSources,
            runResult,
            (CSharpCompilation)outputCompilation);
    }

    public static GeneratorRunOutput Run(params string[] sources)
        => Run(includeImplicitUsings: true, sources);

    public static GeneratorRunOutput AssertCompilesCleanly(string source, bool allowWarnings = true, bool includeImplicitUsings = true)
    {
        var result = Run(includeImplicitUsings, source);

        var genErrors = result.GeneratorDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        genErrors.ShouldBeEmpty(
            $"Unexpected generator errors:{Environment.NewLine}{FormatDiagnostics(genErrors)}");

        var compileErrors = result.CompilationDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        compileErrors.ShouldBeEmpty(
            $"Generated code failed to compile:{Environment.NewLine}{FormatDiagnostics(compileErrors)}");

        if (!allowWarnings)
        {
            var genWarnings = result.GeneratorDiagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Warning)
                .ToArray();
            genWarnings.ShouldBeEmpty(
                $"Unexpected generator warnings:{Environment.NewLine}{FormatDiagnostics(genWarnings)}");
        }

        return result;
    }

    public static Diagnostic AssertDiagnostic(
        string source,
        string expectedId,
        DiagnosticSeverity expectedSeverity = DiagnosticSeverity.Error)
    {
        var result = Run(source);
        var match = result.GeneratorDiagnostics.FirstOrDefault(d => d.Id == expectedId);
        match.ShouldNotBeNull(
            $"Expected diagnostic '{expectedId}' ({expectedSeverity}), but got:[{Environment.NewLine}{FormatDiagnostics(result.GeneratorDiagnostics)}{Environment.NewLine}]");
        match.Severity.ShouldBe(expectedSeverity);
        return match;
    }

    private static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics)
        => string.Join(Environment.NewLine, diagnostics.Select(d => $"  {d.Id} ({d.Severity}): {d.GetMessage()}"));
}
