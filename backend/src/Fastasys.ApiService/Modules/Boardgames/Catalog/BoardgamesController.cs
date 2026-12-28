using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Boardgames.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Boardgames;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "BoardgameView")]
public partial class BoardgamesController(IBoardgames games, IParticipantEligibility participants) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? search, CancellationToken ct = default) =>
        Ok(await games.CatalogAsync(search, ct));
}
