using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;

namespace Fastasys.Tests.Architecture;

public sealed class ModuleDependencyTests
{
    private const string Api = "Fastasys.ApiService.";
    private const string Activities = "Activities";
    private const string HeroForce = "HeroForce";

    // Current feature code predates module namespaces. List its known owners without moving
    // production types. New feature-owned code belongs under Modules.<Owner>; do not extend
    // this list as a substitute for putting new code in its owning module.
    private static readonly Dictionary<string, string> LegacyOwners = new(StringComparer.Ordinal)
    {
        [Api + "Controllers.ActivitiesController"] = Activities,
        [Api + "Controllers.ActivityArtworkController"] = Activities,
        [Api + "Controllers.ActivityArtworkRead"] = Activities,
        [Api + "Controllers.ActivitySettingsController"] = Activities,
        [Api + "Controllers.ActivitySignupsController"] = Activities,
        [Api + "Controllers.ParticipantSeatChoiceDto"] = Activities,
        [Api + "Controllers.ParticipantSeatsController"] = Activities,
        [Api + "Controllers.ParticipantSpot"] = Activities,
        [Api + "Controllers.ParticipantSpots"] = Activities,
        [Api + "Controllers.PublicActivityArtworkController"] = Activities,
        [Api + "Controllers.RunsController"] = Activities,
        [Api + "Data.Entities.Activity"] = Activities,
        [Api + "Data.Entities.ActivityArtwork"] = Activities,
        [Api + "Data.Entities.ActivitySettings"] = Activities,
        [Api + "Data.Entities.Run"] = Activities,
        [Api + "Data.Entities.RunSeat"] = Activities,
        [Api + "Data.Entities.RunSeatRole"] = Activities,
        [Api + "Data.Entities.Schedule"] = Activities,
        [Api + "Data.Entities.ScheduleBlock"] = Activities,
        [Api + "Data.Entities.ScheduleSignup"] = Activities,
        [Api + "Security.TeamPlacementAccess"] = Activities,
        [Api + "Services.KarmaRules"] = Activities,
        [Api + "Services.KarmaService"] = Activities,
        [Api + "Services.RunRules"] = Activities,
        [Api + "Services.ScheduleTiming"] = Activities,
        [Api + "Services.ScheduleWriteLock"] = Activities,
        [Api + "Controllers.HeroCoordinationController"] = HeroForce,
        [Api + "Controllers.HeroForceController"] = HeroForce,
        [Api + "Controllers.ParticipantHeroAvailabilityController"] = HeroForce,
        [Api + "Data.Entities.HeroForceCategory"] = HeroForce,
        [Api + "Data.Entities.HeroForceShift"] = HeroForce,
        [Api + "Data.Entities.HeroForceShiftParticipant"] = HeroForce,
        [Api + "Data.Entities.HeroPeriod"] = HeroForce,
        [Api + "Data.Entities.HeroTaskCategory"] = HeroForce,
        [Api + "Data.Entities.ParticipantHeroAvailability"] = HeroForce,
        [Api + "Services.HeroAvailabilityRules"] = HeroForce,
    };

    [Fact]
    public async Task ModuleBoundariesDoNotRegress()
    {
        // Load the actual project and its compiler configuration, not a reconstruction of its source.
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Fastasys.slnx")))
            root = root.Parent;
        Assert.NotNull(root);

        // The normal restore/build already reports NuGet diagnostics. Do not replay cached
        // asset log messages as workspace failures during this separate semantic check.
        using var workspace = MSBuildWorkspace.Create(new Dictionary<string, string>
        {
            ["EmitAssetsLogMessages"] = "false",
        });
        var project = await workspace.OpenProjectAsync(Path.Combine(root.FullName,
            "backend", "src", "Fastasys.ApiService", "Fastasys.ApiService.csproj"),
            cancellationToken: TestContext.Current.CancellationToken);
        var compilation = await project.GetCompilationAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(compilation);
        Assert.DoesNotContain(workspace.Diagnostics, diagnostic => diagnostic.Kind == WorkspaceDiagnosticKind.Failure);
        Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(LegacyOwners.Keys, name => compilation.GetTypeByMetadataName(name) == null);

        using var stream = typeof(ModuleDependencyTests).Assembly
            .GetManifestResourceStream("Fastasys.ModuleDependencyBaseline.txt")
            ?? throw new InvalidOperationException("The module dependency baseline is missing.");
        using var reader = new StreamReader(stream);
        var baseline = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith('#')).ToHashSet(StringComparer.Ordinal);

        var violations = GetViolations(compilation, TestContext.Current.CancellationToken);
        var added = violations.Except(baseline, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var resolved = baseline.Except(violations, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(added.Length == 0 && resolved.Length == 0,
            "Respect module ownership, contract and domain boundaries. " +
            "Remove resolved pairs from Architecture/ModuleDependencyBaseline.txt." + Environment.NewLine +
            "New violations:" + Environment.NewLine + string.Join(Environment.NewLine, added) + Environment.NewLine +
            "Resolved violations:" + Environment.NewLine + string.Join(Environment.NewLine, resolved));
    }

    [Theory]
    [InlineData(Activities, HeroForce, "public global::Fastasys.ApiService.Modules.HeroForce.Other? Value;", true)]
    [InlineData(HeroForce, Activities, "public global::Fastasys.ApiService.Modules.Activities.Other? Value;", true)]
    [InlineData(Activities, HeroForce, "public System.Collections.Generic.List<global::Fastasys.ApiService.Modules.HeroForce.Other>? Values;", true)]
    [InlineData(Activities, HeroForce, "public object Get() { var value = global::Fastasys.ApiService.Modules.HeroForce.Factory.Create(); return value; }", true)]
    [InlineData(Activities, HeroForce, "public global::Fastasys.ApiService.Modules.HeroForce.Contracts.PublicContract? Value;", false)]
    [InlineData(Activities, Activities, "public Other? Value;", false)]
    [InlineData("FutureFeature", Activities, "public global::Fastasys.ApiService.Modules.Activities.Other? Value;", true)]
    [InlineData(Activities, "FutureFeature", "public global::Fastasys.ApiService.Modules.FutureFeature.Other? Value;", true)]
    [InlineData("FutureFeature", Activities, "public global::Fastasys.ApiService.Modules.Activities.Contracts.PublicContract? Value;", false)]
    public void IdentifiesRealSemanticDependencies(string owner, string target, string member, bool forbidden)
    {
        var source = $$"""
            namespace {{Api}}Modules.{{target}}
            {
                public class Other { }
                public class Factory { public static Other Create() => new(); }
            }
            namespace {{Api}}Modules.{{target}}.Contracts { public class PublicContract { } }
            namespace {{Api}}Modules.{{owner}} { public class Probe { {{member}} } }
            """;
        var compilation = CSharpCompilation.Create("BoundaryFixture",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.Equal(forbidden, GetViolations(compilation, TestContext.Current.CancellationToken).Contains(
            $"{Api}Modules.{owner}.Probe -> {Api}Modules.{target}.Other"));
    }

    [Theory]
    [InlineData("Contracts", "global::Fastasys.ApiService.Modules.Activities.InternalModel", true)]
    [InlineData("Contracts", "global::Microsoft.EntityFrameworkCore.Context", true)]
    [InlineData("Domain", "global::Microsoft.EntityFrameworkCore.Context", true)]
    [InlineData("Domain", "global::Fastasys.ApiService.Modules.Activities.Infrastructure.Storage", true)]
    [InlineData("Domain", "string", false)]
    public void ContractsAndDomainKeepTheirDependenciesInward(string layer, string dependency, bool forbidden)
    {
        var source = $$"""
            namespace Microsoft.EntityFrameworkCore { public class Context { } }
            namespace {{Api}}Modules.Activities { public class InternalModel { } }
            namespace {{Api}}Modules.Activities.Infrastructure { public class Storage { } }
            namespace {{Api}}Modules.Activities.{{layer}} { public class Probe { public {{dependency}}? Value; } }
            """;
        var compilation = CSharpCompilation.Create("BoundaryFixture",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal(forbidden, GetViolations(compilation, TestContext.Current.CancellationToken).Count != 0);
    }

    [Fact]
    public void ContractReferencesMustNotCreateModuleCycles()
    {
        const string source = """
            namespace Fastasys.ApiService.Modules.Activities.Contracts { public class ActivityFact { } }
            namespace Fastasys.ApiService.Modules.HeroForce.Contracts { public class ShiftFact { } }
            namespace Fastasys.ApiService.Modules.Activities
            {
                public class ReadShift { public HeroForce.Contracts.ShiftFact? Value; }
            }
            namespace Fastasys.ApiService.Modules.HeroForce
            {
                public class ReadActivity { public Activities.Contracts.ActivityFact? Value; }
            }
            """;
        var compilation = CSharpCompilation.Create("BoundaryFixture",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Contains("Module dependency cycle: Activities -> HeroForce", GetViolations(compilation, TestContext.Current.CancellationToken));
    }

    private static HashSet<string> GetViolations(Compilation compilation, CancellationToken cancellationToken)
    {
        var violations = new HashSet<string>(StringComparer.Ordinal);
        var moduleEdges = new HashSet<(string From, string To)>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot(cancellationToken).DescendantNodes().Where(node =>
                node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
            {
                if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol origin ||
                    origin.ContainingType != null || Owner(TypeName(origin)) is not { } from)
                    continue;

                var originName = TypeName(origin);
                foreach (var expression in declaration.DescendantNodes().OfType<ExpressionSyntax>())
                {
                    var type = model.GetTypeInfo(expression, cancellationToken);
                    CheckType(type.Type);
                    CheckType(type.ConvertedType);
                    var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
                    CheckType(symbol as ITypeSymbol ?? symbol?.ContainingType);
                    if (symbol is IMethodSymbol method)
                        foreach (var argument in method.TypeArguments)
                            CheckType(argument);
                }

                foreach (var attribute in declaration.DescendantNodes().OfType<AttributeSyntax>())
                    CheckType(model.GetSymbolInfo(attribute, cancellationToken).Symbol?.ContainingType);

                void CheckType(ITypeSymbol? type)
                {
                    if (type is IArrayTypeSymbol array)
                        CheckType(array.ElementType);
                    else if (type is IPointerTypeSymbol pointer)
                        CheckType(pointer.PointedAtType);
                    else if (type is INamedTypeSymbol named)
                    {
                        var target = TypeName(named);
                        var fromContract = InModuleNamespace(originName, from, "Contracts.");
                        var fromDomain = InModuleNamespace(originName, from, "Domain.");
                        var toOwner = Owner(target);
                        var toContract = toOwner is not null && InModuleNamespace(target, toOwner, "Contracts.");
                        if (toOwner is not null && from != toOwner)
                            moduleEdges.Add((from, toOwner));

                        if ((toOwner is not null && from != toOwner && !toContract) ||
                            (fromContract && toOwner is not null && !toContract) ||
                            ((fromContract || fromDomain) && IsInfrastructure(target, from)))
                            violations.Add($"{originName} -> {target}");

                        foreach (var argument in named.TypeArguments)
                            CheckType(argument);
                        if (named.ContainingType != null)
                            CheckType(named.ContainingType);
                    }
                }
            }
        }
        foreach (var (from, to) in moduleEdges)
        {
            if (CanReach(to, from, new HashSet<string>(StringComparer.Ordinal)))
                violations.Add($"Module dependency cycle: {from} -> {to}");
        }
        return violations;

        bool CanReach(string current, string goal, HashSet<string> visited) =>
            current == goal ||
            (visited.Add(current) && moduleEdges.Any(edge => edge.From == current && CanReach(edge.To, goal, visited)));
    }

    private static string TypeName(INamedTypeSymbol type)
    {
        while (type.ContainingType != null)
            type = type.ContainingType;
        return $"{type.ContainingNamespace.ToDisplayString()}.{type.Name}";
    }

    private static string? Owner(string name)
    {
        const string prefix = Api + "Modules.";
        if (!name.StartsWith(prefix, StringComparison.Ordinal))
            return LegacyOwners.GetValueOrDefault(name);

        var separator = name.IndexOf('.', prefix.Length);
        return separator > prefix.Length ? name[prefix.Length..separator] : null;
    }

    private static bool IsInfrastructure(string name, string owner) =>
        name.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal) ||
        name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) ||
        name.StartsWith("Npgsql.", StringComparison.Ordinal) ||
        name.StartsWith("System.Net.Http.", StringComparison.Ordinal) ||
        name.StartsWith(Api + "Data.", StringComparison.Ordinal) ||
        name.StartsWith(Api + "Controllers.", StringComparison.Ordinal) ||
        name.StartsWith(Api + "Services.", StringComparison.Ordinal) ||
        InModuleNamespace(name, owner, "Infrastructure.") ||
        InModuleNamespace(name, owner, "Persistence.");

    private static bool InModuleNamespace(string name, string owner, string boundary = "") =>
        name.StartsWith($"{Api}Modules.{owner}.{boundary}", StringComparison.Ordinal);
}
