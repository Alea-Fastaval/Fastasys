using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Outlets;

public partial class SalesOutletsController
{
    [HttpGet("{id:int}/members")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletMemberDto>>> Members(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.MembersAsync(actor, id, ct));
    }

    [HttpGet("{id:int}/member-candidates")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletCandidateDto>>> MemberCandidates(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.MemberCandidatesAsync(actor, id, ct));
    }

    [HttpPut("{id:int}/members/{userId:int}")]
    public async Task<ActionResult<SalesOutletMemberDto>> SetMember(int id, int userId, SalesOutletMemberValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.SetMemberAsync(actor, id, userId, dto, ct));
    }

    [HttpDelete("{id:int}/members/{userId:int}")]
    public async Task<IActionResult> RemoveMember(int id, int userId, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.RemoveMemberAsync(actor, id, userId, ct));
    }
}
