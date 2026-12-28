using Fastasys.ApiService.Modules.HeroForce.Shifts;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

[ApiController]
[Route("api/hero-force/coordination/requests")]
[Authorize(Policy = "HeroForceManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HeroStaffingRequestsController(IHeroStaffingOperations staffing, IOrganizerAreaFacts areas) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(StaffingRequestInput input, CancellationToken ct) =>
        Map(await staffing.Create(input, areas.IsActiveAsync, ct));

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, StaffingRequestInput input, CancellationToken ct) =>
        Map(await staffing.Update(id, input, areas.IsActiveAsync, ct));

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromQuery] int revision, CancellationToken ct) =>
        Map(await staffing.Delete(id, revision, ct));

    [HttpPost("{id:int}/shifts")]
    public async Task<IActionResult> Plan(int id, PlanStaffingRequest input, CancellationToken ct) =>
        Map(await staffing.Plan(id, input, ct));

    private IActionResult Map(HeroShiftWriteResult result) => result.Status switch
    {
        HeroShiftWriteStatus.Saved => NoContent(),
        HeroShiftWriteStatus.NotFound => NotFound(),
        HeroShiftWriteStatus.Conflict => Conflict(new { code = result.Error }),
        _ => result.Error is null ? BadRequest() : BadRequest(new { code = result.Error }),
    };
}
