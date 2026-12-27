namespace Fastasys.ApiService.Modules.OrganizerAreas.Domain;

internal static class ReportingHierarchy
{
    public static bool WouldCycle(int id, int supervisor, IReadOnlyDictionary<int, int?> links)
    {
        int? next = supervisor;
        var visited = new HashSet<int>();
        while (next is { } current)
        {
            if (current == id || !visited.Add(current)) return true;
            next = links.GetValueOrDefault(current);
        }
        return false;
    }
}
