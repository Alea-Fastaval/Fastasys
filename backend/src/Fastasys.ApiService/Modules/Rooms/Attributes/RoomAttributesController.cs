using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Rooms.Attributes;

[ApiController]
[Route("api/room-attributes")]
[AuditChanges]
public class RoomAttributesController(IRoomAttributeOperations attributes) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomAttributeDefinitionDto>>> GetDefinitions(CancellationToken ct) =>
        Ok(await attributes.GetDefinitions(ct));

    [HttpPost]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomAttributeDefinitionDto>> CreateDefinition(SaveRoomAttributeDefinitionDto input, CancellationToken ct) =>
        SaveDefinition(null, input, ct);

    [HttpPut("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomAttributeDefinitionDto>> UpdateDefinition(int id, SaveRoomAttributeDefinitionDto input, CancellationToken ct) =>
        SaveDefinition(id, input, ct);

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> DeleteDefinition(int id, CancellationToken ct)
    {
        var result = await attributes.DeleteDefinition(id, ct);
        return result.Status switch
        {
            RoomOperationStatus.Ok => NoContent(),
            RoomOperationStatus.NotFound => NotFound(),
            _ => Conflict(new { code = result.Error }),
        };
    }

    private async Task<ActionResult<RoomAttributeDefinitionDto>> SaveDefinition(int? id, SaveRoomAttributeDefinitionDto input, CancellationToken ct)
    {
        var result = await attributes.SaveDefinition(id, input, ct);
        return result.Status switch
        {
            RoomOperationStatus.Ok => Ok(result.Value),
            RoomOperationStatus.NotFound => NotFound(),
            RoomOperationStatus.Invalid => BadRequest(new { code = result.Error }),
            _ => Conflict(new { code = result.Error }),
        };
    }
}
