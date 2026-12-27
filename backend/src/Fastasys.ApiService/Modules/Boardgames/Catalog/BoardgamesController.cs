using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Boardgames;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "BoardgameView")]
public partial class BoardgamesController(FastasysDbContext db, IParticipantEligibility participants) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? search)
    {
        var query = db.Boardgames.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(b =>
                b.Title.Contains(search) || b.Author.Contains(search) || b.Barcode.Contains(search)
            );
        }
        var games = await query.ToListAsync();
        return Ok(games);
    }
}
