using System.Collections.Immutable;
using Fastasys.ApiService.Data;
using Fastasys.ArchitectureAnalyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Fastasys.Tests.Architecture;

public sealed class ModuleDependencyTests
{
    private const string Api = "Fastasys.ApiService.";
    private const string Activities = Api + "Modules.Activities";
    private const string HeroForce = Api + "Modules.HeroForce";

    private const string FixtureTypes = """
        namespace Fastasys.ApiService.Modules.Activities
        {
            public class Seat { }
            public class SeatFactory { public static Seat Create() => new(); }
        }
        namespace Fastasys.ApiService.Modules.HeroForce
        {
            public class Shift { }
            public class ShiftFactory { public static Shift Create() => new(); }
        }
        namespace Fastasys.ApiService.Modules.HeroForce.Contracts
        {
            public class ShiftWindow { }
        }
        """;

    [Theory]
    [InlineData(Activities, "public class Probe { public global::Fastasys.ApiService.Modules.HeroForce.Shift? Value; }", HeroForce + ".Shift")]
    [InlineData(HeroForce, "public class Probe { public global::Fastasys.ApiService.Modules.Activities.Seat? Value; }", Activities + ".Seat")]
    [InlineData(Activities, "public class Probe { public System.Collections.Generic.List<Fastasys.ApiService.Modules.HeroForce.Shift>? Value; }", HeroForce + ".Shift")]
    [InlineData(Activities, "public class Probe { public object Create() { var shift = Fastasys.ApiService.Modules.HeroForce.ShiftFactory.Create(); return shift; } }", HeroForce + ".Shift")]
    [InlineData(Activities, "public class Probe { private class Nested { public Fastasys.ApiService.Modules.HeroForce.Shift? Value; } }", HeroForce + ".Shift")]
    public async Task CompilerFindsForbiddenReferences(string owner, string declaration, string forbiddenTarget)
    {
        var diagnostics = await AnalyzeAsync($"namespace {owner} {{ {declaration} }}");
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == "FSA001" && diagnostic.GetMessage().Contains($"{owner}.Probe -> {forbiddenTarget}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ContractsAndOwnModuleAreAllowed()
    {
        var diagnostics = await AnalyzeAsync($$"""
            namespace {{Activities}}
            {
                public class Probe
                {
                    public Seat? OwnModule;
                    public global::{{HeroForce}}.Contracts.ShiftWindow? Contract;
                }
            }
            """);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task BaselineAllowsOnlyExactPairsAndRejectsStaleExemptions()
    {
        var source = $$"""
            namespace {{Activities}}
            {
                public class Probe { public global::{{HeroForce}}.Shift? Legacy; public global::{{HeroForce}}.ShiftFactory? New; }
            }
            """;
        var existing = $"{Activities}.Probe -> {HeroForce}.Shift";
        var stale = $"{Activities}.Probe -> {HeroForce}.Removed";
        var diagnostics = await AnalyzeAsync(source, existing + "\n" + stale);
        Assert.Collection(diagnostics.OrderBy(diagnostic => diagnostic.Id),
            diagnostic =>
            {
                Assert.Equal("FSA001", diagnostic.Id);
                Assert.Contains($"{Activities}.Probe -> {HeroForce}.ShiftFactory", diagnostic.GetMessage());
            },
            diagnostic =>
            {
                Assert.Equal("FSA002", diagnostic.Id);
                Assert.Contains(stale, diagnostic.GetMessage());
            });
    }

    [Fact]
    public async Task CompilerFindsAliasedTypes()
    {
        var diagnostics = await AnalyzeAsync($$"""
            namespace {{Activities}}
            {
                using OtherShift = global::{{HeroForce}}.Shift;
                public class Probe { public OtherShift? Shift; }
            }
            """);
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == "FSA001" && diagnostic.GetMessage().Contains($"{Activities}.Probe -> {HeroForce}.Shift", StringComparison.Ordinal));
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, string baseline = "")
    {
        // Real semantic compilation, not a string-pair fixture. Reference the real API assembly
        // so the analyzer also checks that the legacy ownership mappings still resolve.
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Append(typeof(FastasysDbContext).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ModuleBoundaryFixture",
            [CSharpSyntaxTree.ParseText(FixtureTypes), CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions(ImmutableArray.Create<AdditionalText>(new BaselineFile(baseline)));
        var diagnostics = await compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new ModuleBoundaryAnalyzer()), options).GetAnalyzerDiagnosticsAsync();
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id is "AD0001" or "FSA003");
        return diagnostics;
    }

    private sealed class BaselineFile(string content) : AdditionalText
    {
        public override string Path => "ModuleDependencyBaseline.txt";

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }
}
