using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using Fastasys.ApiService.Data;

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
    public void ActivitiesAndHeroForceDoNotAddDependenciesOnEachOthersInternals()
    {
        var architecture = new ArchLoader().LoadAssemblies(typeof(FastasysDbContext).Assembly).Build();
        var types = architecture.Types.Select(type => TopLevelName(type.FullName)).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(LegacyOwners.Keys.Except(types, StringComparer.Ordinal));

        var violations = GetViolations(
            architecture.Types.SelectMany(type =>
                type.Dependencies.SelectMany(dependency =>
                    Targets(dependency.Target, dependency.TargetGenericArguments)
                        .Select(target => (type.FullName, target.FullName)))));

        using var stream = typeof(ModuleDependencyTests).Assembly
            .GetManifestResourceStream("Fastasys.ModuleDependencyBaseline.txt")
            ?? throw new InvalidOperationException("The module dependency baseline is missing.");
        using var reader = new StreamReader(stream);
        var baseline = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var added = violations.Except(baseline, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var resolved = baseline.Except(violations, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        Assert.True(added.Length == 0 && resolved.Length == 0,
            "Do not add dependencies on another module's internals. Use its Contracts namespace. " +
            "Remove resolved pairs from Architecture/ModuleDependencyBaseline.txt." + Environment.NewLine +
            "New violations:" + Environment.NewLine + string.Join(Environment.NewLine, added) + Environment.NewLine +
            "Resolved violations:" + Environment.NewLine + string.Join(Environment.NewLine, resolved));
    }

    [Theory]
    [InlineData(Api + "Modules.Activities.PlaceSeat", Api + "Modules.HeroForce.AssignShift", true)]
    [InlineData(Api + "Modules.HeroForce.AssignShift", Api + "Modules.Activities.PlaceSeat", true)]
    [InlineData(Api + "Modules.Activities.PlaceSeat", Api + "Modules.HeroForce.Contracts.ShiftWindow", false)]
    [InlineData(Api + "Modules.Activities.PlaceSeat", Api + "Modules.Activities.Rules", false)]
    [InlineData(Api + "Controllers.RunsController+<Create>d__0", Api + "Data.Entities.HeroForceShift", true)]
    [InlineData(Api + "Controllers.HeroCoordinationController", Api + "Controllers.ParticipantSpots", true)]
    [InlineData(Api + "Controllers.RoomUsageController", Api + "Data.Entities.HeroForceShift", false)]
    public void IdentifiesThePilotBoundary(string origin, string target, bool expectedViolation)
    {
        Assert.Equal(expectedViolation, GetViolations([(origin, target)]).Count > 0);
    }

    private static IEnumerable<IType> Targets(IType type, IEnumerable<GenericArgument> arguments) =>
        arguments.SelectMany(argument => Targets(argument.Type, argument.GenericArguments)).Prepend(type);

    private static HashSet<string> GetViolations(IEnumerable<(string Origin, string Target)> dependencies)
    {
        var violations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (originType, targetType) in dependencies)
        {
            var origin = TopLevelName(originType);
            var target = TopLevelName(targetType);
            var from = Owner(origin);
            var to = Owner(target);
            if (from != null && to != null && from != to && !InModuleNamespace(target, to, "Contracts."))
                violations.Add($"{origin} -> {target}");
        }

        return violations;
    }

    private static string? Owner(string name)
    {
        if (InModuleNamespace(name, Activities))
            return Activities;
        if (InModuleNamespace(name, HeroForce))
            return HeroForce;
        return LegacyOwners.GetValueOrDefault(name);
    }

    private static bool InModuleNamespace(string name, string owner, string boundary = "") =>
        name.StartsWith($"{Api}Modules.{owner}.{boundary}", StringComparison.Ordinal);

    // Cecil represents nested/generated async state-machine types with '/'; normalize
    // to the source type so async recompilation does not churn the migration baseline.
    private static string TopLevelName(string type) => type.Split('/', '+')[0];
}
