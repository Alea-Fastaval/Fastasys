using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets;

public record SalesOutletMemberDto(int UserId, string Username, string DisplayName, string Role);

public record SalesOutletCandidateDto(int UserId, string Username, string DisplayName);

public record SalesOutletMemberValues([Required] string Role);

public partial class SalesOutletsController
{
    [HttpGet("{id:int}/members")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletMemberDto>>> Members(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true }) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var members = await _db.SalesOutletMembers.AsNoTracking().Where(link => link.OutletId == id)
            .Select(link => new { link.UserId, link.User.Username, link.User.FirstName, link.User.LastName, link.Role })
            .OrderBy(link => link.Username).ToListAsync(ct);
        return Ok(members.Select(link => new SalesOutletMemberDto(link.UserId, link.Username,
            DisplayName(link.Username, link.FirstName, link.LastName), link.Role.ToString())).ToList());
    }

    [HttpGet("{id:int}/member-candidates")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletCandidateDto>>> MemberCandidates(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true }) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var users = await _db.Users.AsNoTracking().Where(user => user.IsActive
                && !_db.SalesOutletMembers.Any(link => link.OutletId == id && link.UserId == user.Id))
            .OrderBy(user => user.Username)
            .Select(user => new { user.Id, user.Username, user.FirstName, user.LastName }).ToListAsync(ct);
        return Ok(users.Select(user => new SalesOutletCandidateDto(user.Id, user.Username,
            DisplayName(user.Username, user.FirstName, user.LastName))).ToList());
    }

    [HttpPut("{id:int}/members/{userId:int}")]
    public async Task<ActionResult<SalesOutletMemberDto>> SetMember(int id, int userId, SalesOutletMemberValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var role = dto.Role switch
        {
            nameof(SalesOutletRole.Viewer) => (SalesOutletRole?)SalesOutletRole.Viewer,
            nameof(SalesOutletRole.Manager) => SalesOutletRole.Manager,
            _ => null,
        };
        if (role is null) return BadRequest(new { code = "invalid_outlet_role" });
        var user = await _db.Users.AsNoTracking().Where(user => user.Id == userId && user.IsActive)
            .Select(user => new { user.Username, user.FirstName, user.LastName }).SingleOrDefaultAsync(ct);
        if (user is null) return NotFound();

        var link = await _db.SalesOutletMembers.SingleOrDefaultAsync(link => link.OutletId == id && link.UserId == userId, ct);
        if (link is null)
        {
            link = new SalesOutletMember { OutletId = id, UserId = userId };
            _db.SalesOutletMembers.Add(link);
        }
        link.Role = role.Value;
        if (!await SaveUnique(ct)) return Conflict(new { code = "outlet_membership_changed" });
        _logger.LogInformation("Sales outlet {OutletId} member {MemberId} role set to {Role} by {UserId}",
            id, userId, role.Value, actor.Id);
        return Ok(new SalesOutletMemberDto(userId, user.Username, DisplayName(user.Username, user.FirstName, user.LastName), dto.Role));
    }

    [HttpDelete("{id:int}/members/{userId:int}")]
    public async Task<IActionResult> RemoveMember(int id, int userId, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var link = await _db.SalesOutletMembers.SingleOrDefaultAsync(link => link.OutletId == id && link.UserId == userId, ct);
        if (link is null) return NoContent();
        _db.SalesOutletMembers.Remove(link);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Sales outlet {OutletId} member {MemberId} removed by {UserId}", id, userId, actor.Id);
        return NoContent();
    }

    private static string DisplayName(string username, string firstName, string lastName) =>
        ($"{firstName} {lastName}".Trim()) is { Length: > 0 } name ? name : username;
}
