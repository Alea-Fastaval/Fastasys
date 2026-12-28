namespace Fastasys.ApiService.Modules.Tickets.Entitlements;

internal sealed record TicketReplacement(int[] Removed, int[] Added)
{
    internal static TicketReplacement Plan(IEnumerable<int> current, IReadOnlyCollection<int> wanted)
    {
        var had = current.ToHashSet();
        var requested = wanted.ToHashSet();
        return new(had.Except(requested).ToArray(), requested.Except(had).Order().ToArray());
    }
}
