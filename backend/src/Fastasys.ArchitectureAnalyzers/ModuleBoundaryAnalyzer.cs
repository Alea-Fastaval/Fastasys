using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Fastasys.ArchitectureAnalyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleBoundaryAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor CrossModule = new(
        "FSA001", "Module boundary violation", "{0} -> {1}. Use the providing module's Contracts namespace.",
        "Architecture", DiagnosticSeverity.Error, isEnabledByDefault: true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor StaleBaseline = new(
        "FSA002", "Obsolete module dependency exemption", "Remove resolved dependency from ModuleDependencyBaseline.txt: {0}",
        "Architecture", DiagnosticSeverity.Error, isEnabledByDefault: true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor InvalidConfiguration = new(
        "FSA003", "Invalid module boundary configuration", "{0}",
        "Architecture", DiagnosticSeverity.Error, isEnabledByDefault: true, customTags: WellKnownDiagnosticTags.CompilationEnd);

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

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CrossModule, StaleBaseline, InvalidConfiguration);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var files = start.Options.AdditionalFiles
                .Where(file => Path.GetFileName(file.Path) == "ModuleDependencyBaseline.txt").ToArray();
            var text = files.Length == 1 ? files[0].GetText(start.CancellationToken) : null;
            if (text == null)
            {
                start.RegisterCompilationEndAction(end => end.ReportDiagnostic(Diagnostic.Create(
                    InvalidConfiguration, Location.None, "Exactly one readable ModuleDependencyBaseline.txt is required.")));
                return;
            }

            var baseline = new HashSet<string>(text.Lines.Select(line => line.ToString().Trim())
                .Where(line => line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal)), StringComparer.Ordinal);
            var violations = new ConcurrentDictionary<string, (string Origin, string Target, Location Location)>(StringComparer.Ordinal);

            // The real compiler supplies the semantic model, including type inference and aliases.
            // Restrict inspection to owned source types; nested declarations inherit the outer owner.
            start.RegisterSemanticModelAction(model =>
            {
                var root = model.SemanticModel.SyntaxTree.GetRoot(model.CancellationToken);
                foreach (var declaration in root.DescendantNodes().Where(node =>
                    node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
                {
                    if (model.SemanticModel.GetDeclaredSymbol(declaration, model.CancellationToken) is not INamedTypeSymbol origin ||
                        origin.ContainingType != null || Owner(TypeName(origin)) == null)
                        continue;

                    var originName = TypeName(origin);
                    foreach (var node in declaration.DescendantNodes())
                    {
                        model.CancellationToken.ThrowIfCancellationRequested();
                        if (node is ExpressionSyntax expression)
                        {
                            var info = model.SemanticModel.GetTypeInfo(expression, model.CancellationToken);
                            CheckType(info.Type, node.GetLocation());
                            CheckType(info.ConvertedType, node.GetLocation());
                            CheckSymbol(model.SemanticModel.GetSymbolInfo(expression, model.CancellationToken).Symbol, node.GetLocation());
                        }
                        else if (node is AttributeSyntax attribute)
                        {
                            CheckSymbol(model.SemanticModel.GetSymbolInfo(attribute, model.CancellationToken).Symbol, node.GetLocation());
                        }
                    }

                    void CheckSymbol(ISymbol? symbol, Location location)
                    {
                        if (symbol is ITypeSymbol type)
                            CheckType(type, location);
                        else if (symbol != null)
                        {
                            CheckType(symbol.ContainingType, location);
                            if (symbol is IMethodSymbol method)
                                foreach (var argument in method.TypeArguments)
                                    CheckType(argument, location);
                        }
                    }

                    void CheckType(ITypeSymbol? type, Location location)
                    {
                        if (type is IArrayTypeSymbol array)
                        {
                            CheckType(array.ElementType, location);
                            return;
                        }
                        if (type is IPointerTypeSymbol pointer)
                        {
                            CheckType(pointer.PointedAtType, location);
                            return;
                        }
                        if (type is not INamedTypeSymbol named)
                            return;
                        var target = TypeName(named);
                        var from = Owner(originName);
                        var to = Owner(target);
                        if (from != null && to != null && from != to && !InModuleNamespace(target, to, "Contracts."))
                            violations.TryAdd($"{originName} -> {target}", (originName, target, location));

                        foreach (var argument in named.TypeArguments)
                            CheckType(argument, location);
                        if (named.ContainingType != null)
                            CheckType(named.ContainingType, location);
                    }
                }
            });

            start.RegisterCompilationEndAction(end =>
            {
                foreach (var pair in violations.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                    if (!baseline.Contains(pair.Key))
                        end.ReportDiagnostic(Diagnostic.Create(CrossModule, pair.Value.Location, pair.Value.Origin, pair.Value.Target));
                foreach (var pair in baseline.OrderBy(pair => pair, StringComparer.Ordinal))
                    if (!violations.ContainsKey(pair))
                        end.ReportDiagnostic(Diagnostic.Create(StaleBaseline, Location.None, pair));
                foreach (var owner in LegacyOwners.Keys.OrderBy(name => name, StringComparer.Ordinal))
                    if (end.Compilation.GetTypeByMetadataName(owner) == null)
                        end.ReportDiagnostic(Diagnostic.Create(InvalidConfiguration, Location.None, $"Remove or migrate obsolete legacy owner: {owner}"));
            });
        });
    }

    private static string TypeName(INamedTypeSymbol type)
    {
        while (type.ContainingType != null)
            type = type.ContainingType;
        return $"{type.ContainingNamespace.ToDisplayString()}.{type.Name}";
    }

    private static string? Owner(string name)
    {
        if (InModuleNamespace(name, Activities))
            return Activities;
        if (InModuleNamespace(name, HeroForce))
            return HeroForce;
        return LegacyOwners.TryGetValue(name, out var owner) ? owner : null;
    }

    private static bool InModuleNamespace(string name, string owner, string boundary = "") =>
        name.StartsWith($"{Api}Modules.{owner}.{boundary}", StringComparison.Ordinal);
}
