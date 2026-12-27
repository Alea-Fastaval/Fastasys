using Fastasys.ApiService.Modules.Activities.Contracts;

namespace Fastasys.ApiService.Modules.Activities.Domain;

public readonly record struct KarmaSignup(int? Priority, RunSeatRole Role, bool IsTimeExclusive);

public readonly record struct KarmaAssignment(KarmaType KarmaType, RunSeatRole Role, bool IsTimeExclusive);

public static class KarmaRules
{
    public const int DefaultSmallKarma = 7;
    public const int DefaultMediumKarma = 0;
    public const int DefaultBigKarma = 10;

    private static readonly int[] FirstPriorityPoints = [-12, -20, -26, -29, -32, -34, -35, -36];

    public static int Calculate(
        IEnumerable<KarmaSignup> signups,
        IEnumerable<KarmaAssignment> assignments,
        int smallKarma = DefaultSmallKarma,
        int mediumKarma = DefaultMediumKarma,
        int bigKarma = DefaultBigKarma
    )
    {
        var signupPoints = signups
            .Where(signup =>
                signup.IsTimeExclusive && (signup.Role == RunSeatRole.GameMaster || signup.Priority.HasValue)
            )
            .GroupBy(signup => signup.Role == RunSeatRole.GameMaster ? 0 : signup.Priority!.Value)
            .Sum(group => CalculateSignupPoints(group.Key, group.Count()));
        var assignmentPoints = assignments
            .Where(assignment => assignment.IsTimeExclusive && assignment.Role != RunSeatRole.GameMaster)
            .GroupBy(assignment => assignment.KarmaType)
            .Sum(group => GetAssignmentPoints(group.Key, smallKarma, mediumKarma, bigKarma) * Math.Min(group.Count(), 10));
        return signupPoints + assignmentPoints;
    }

    private static int CalculateSignupPoints(int priority, int count) =>
        priority switch
        {
            0 => -7,
            // The count-th value (count is 1-based); counts past the end of the table use the last value.
            1 => FirstPriorityPoints[Math.Min(count, FirstPriorityPoints.Length) - 1],
            2 => -Math.Min(count, 3),
            3 => -1,
            _ => 0,
        };

    private static int GetAssignmentPoints(KarmaType type, int smallKarma, int mediumKarma, int bigKarma) =>
        type switch
        {
            KarmaType.Small => smallKarma,
            KarmaType.Medium => mediumKarma,
            KarmaType.Big => bigKarma,
            _ => 0,
        };
}
