using Fastasys.ApiService.Modules.Outlets;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Outlets.Domain;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fastasys.Modules.Outlets;

internal sealed partial class OutletOperations
{
    public async Task<OutletResult<IReadOnlyList<SalesOutletMemberDto>>> MembersAsync(OutletActor actor, int id, CancellationToken ct)
    {
        if (!actor.IsAdmin) return new(OutletStatus.Forbidden);
        if (!await OutletExists(id, ct)) return new(OutletStatus.NotFound);
        var members = await _db.SalesOutletMembers.AsNoTracking().Where(link => link.OutletId == id)
            .Select(link => new { link.UserId, link.Role }).ToDictionaryAsync(link => link.UserId, ct);
        var identities = await users.ReadAsync(members.Keys.ToArray(), candidates: false, ct);
        return new(OutletStatus.Ok, identities.Select(user => new SalesOutletMemberDto(user.Id, user.Username,
            DisplayName(user.Username, user.FirstName, user.LastName), members[user.Id].Role.ToString())).ToList());
    }

    public async Task<OutletResult<IReadOnlyList<SalesOutletCandidateDto>>> MemberCandidatesAsync(OutletActor actor, int id, CancellationToken ct)
    {
        if (!actor.IsAdmin) return new(OutletStatus.Forbidden);
        if (!await OutletExists(id, ct)) return new(OutletStatus.NotFound);
        var memberIds = await _db.SalesOutletMembers.AsNoTracking().Where(link => link.OutletId == id)
            .Select(link => link.UserId).ToArrayAsync(ct);
        var candidates = await users.ReadAsync(memberIds, candidates: true, ct);
        return new(OutletStatus.Ok, candidates.Select(user => new SalesOutletCandidateDto(user.Id, user.Username,
            DisplayName(user.Username, user.FirstName, user.LastName))).ToList());
    }

    public async Task<OutletResult<SalesOutletMemberDto>> SetMemberAsync(OutletActor actor, int id, int userId, SalesOutletMemberValues dto, CancellationToken ct)
    {
        if (!actor.IsAdmin) return new(OutletStatus.Forbidden);
        if (!await OutletExists(id, ct)) return new(OutletStatus.NotFound);
        var role = dto.Role switch
        {
            nameof(SalesOutletRole.Viewer) => (SalesOutletRole?)SalesOutletRole.Viewer,
            nameof(SalesOutletRole.Manager) => SalesOutletRole.Manager,
            _ => null,
        };
        if (role is null) return new(OutletStatus.Invalid, Code: "invalid_outlet_role");
        var user = (await users.ReadAsync([userId], candidates: false, ct)).SingleOrDefault();
        if (user is not { IsActive: true }) return new(OutletStatus.NotFound);

        var link = await _db.SalesOutletMembers.SingleOrDefaultAsync(link => link.OutletId == id && link.UserId == userId, ct);
        if (link is null)
        {
            link = new SalesOutletMember { OutletId = id, UserId = userId };
            _db.SalesOutletMembers.Add(link);
        }
        link.Role = role.Value;
        if (!await SaveUnique(ct)) return new(OutletStatus.Conflict, Code: "outlet_membership_changed");
        _logger.LogInformation("Sales outlet {OutletId} member {MemberId} role set to {Role} by {UserId}",
            id, userId, role.Value, actor.Id);
        return new(OutletStatus.Ok, new SalesOutletMemberDto(userId, user.Username, DisplayName(user.Username, user.FirstName, user.LastName), dto.Role));
    }

    public async Task<OutletResult<object>> RemoveMemberAsync(OutletActor actor, int id, int userId, CancellationToken ct)
    {
        if (!actor.IsAdmin) return new(OutletStatus.Forbidden);
        if (!await OutletExists(id, ct)) return new(OutletStatus.NotFound);
        var link = await _db.SalesOutletMembers.SingleOrDefaultAsync(link => link.OutletId == id && link.UserId == userId, ct);
        if (link is null) return new(OutletStatus.NoContent);
        _db.SalesOutletMembers.Remove(link);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Sales outlet {OutletId} member {MemberId} removed by {UserId}", id, userId, actor.Id);
        return new(OutletStatus.NoContent);
    }

    private static string DisplayName(string username, string firstName, string lastName) =>
        ($"{firstName} {lastName}".Trim()) is { Length: > 0 } name ? name : username;
}
