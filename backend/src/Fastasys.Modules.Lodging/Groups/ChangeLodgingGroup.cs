using Fastasys.Modules.Lodging.Persistence;
using Fastasys.Persistence;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Domain;
using Fastasys.ApiService.Modules.Lodging.Planning;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Lodging.Groups;

public interface ChangeLodgingGroup
{
    Task<LodgingWriteResult> LinkAsync(int[]? participantIds, bool allowMerge, CancellationToken ct);
    Task<LodgingWriteResult> UnlinkAsync(int participantId, CancellationToken ct);
}

internal sealed class ChangeLodgingGroupOperations(IRoomLodgingWriteScope writeScope, LodgingContextScope contexts, ILodgingPlanningFacts queries) : ChangeLodgingGroup
{
    public async Task<LodgingWriteResult> LinkAsync(int[]? participantIds, bool allowMerge, CancellationToken ct)
    {
        var ids = participantIds?.Distinct().ToArray() ?? [];
        if (ids.Length is < 2 or > 1000)
            return new(LodgingWriteStatus.Invalid, Code: "invalid_group");
        await using var transaction = await writeScope.BeginAsync(ct);
        await using var db = await contexts.EnlistAsync(transaction, ct);
        var calendar = await queries.CalendarAsync(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return new(LodgingWriteStatus.Conflict, Code: "lodging_dates_not_configured");
        var snapshot = await queries.SnapshotAsync(calendar, ct);
        var people = snapshot.Participants.Where(person => !person.IsAnnulled && person.RequestedNights.Length > 0)
            .ToDictionary(person => person.Id);
        if (ids.Any(id => !people.ContainsKey(id)))
            return new(LodgingWriteStatus.Invalid, Code: "invalid_group_member");

        var linkedGroupIds = ids.Select(id => people[id].GroupId).OfType<int>().Distinct().Order().ToArray();
        if (linkedGroupIds.Length > 1 && !allowMerge)
            return new(LodgingWriteStatus.Conflict, Code: "group_merge_confirmation_required");
        var start = nights[0];
        var existingMembers = await db.LodgingGroupMembers.Where(member => member.EditionStart == start
            && linkedGroupIds.Contains(member.GroupId)).ToDictionaryAsync(member => member.ParticipantId, ct);
        var target = linkedGroupIds.Length > 0
            ? await db.LodgingGroups.FindAsync([linkedGroupIds[0]], ct)
            : null;

        if (target is null)
        {
            target = new LodgingGroup { EditionStart = start };
            db.LodgingGroups.Add(target);
        }

        foreach (var member in existingMembers.Values)
            member.Group = target;
        foreach (var id in ids.Where(id => !existingMembers.ContainsKey(id)))
            db.LodgingGroupMembers.Add(new LodgingGroupMember { ParticipantId = id, EditionStart = start, Group = target });

        await db.SaveChangesAsync(ct);
        if (linkedGroupIds.Length > 1)
        {
            var redundant = linkedGroupIds[1..];
            db.LodgingGroups.RemoveRange(await db.LodgingGroups.Where(group => redundant.Contains(group.Id)).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }
        var result = await queries.SnapshotAsync(calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return new(LodgingWriteStatus.Saved, Snapshot: result);
    }

    public async Task<LodgingWriteResult> UnlinkAsync(int participantId, CancellationToken ct)
    {
        await using var transaction = await writeScope.BeginAsync(ct);
        await using var db = await contexts.EnlistAsync(transaction, ct);
        var calendar = await queries.CalendarAsync(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return new(LodgingWriteStatus.Conflict, Code: "lodging_dates_not_configured");
        var start = nights[0];
        var member = await db.LodgingGroupMembers.SingleOrDefaultAsync(
            entry => entry.EditionStart == start && entry.ParticipantId == participantId, ct);
        if (member is not null)
        {
            var members = await db.LodgingGroupMembers.Where(entry => entry.GroupId == member.GroupId).ToArrayAsync(ct);
            if (members.Length <= 2)
            {
                db.LodgingGroupMembers.RemoveRange(members);
                var group = await db.LodgingGroups.FindAsync([member.GroupId], ct);
                if (group is not null)
                    db.LodgingGroups.Remove(group);
            }
            else
                db.LodgingGroupMembers.Remove(member);
            await db.SaveChangesAsync(ct);
        }
        var result = await queries.SnapshotAsync(calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return new(LodgingWriteStatus.Saved, Snapshot: result);
    }

}
