using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Controllers;

// The old kiosk endpoints were global and assumed a demonstration checkout. Retire
// them alongside the UI rather than bypassing outlet membership or recording false sales.
[ApiController]
[Route("api/shop")]
[ApiExplorerSettings(IgnoreApi = true)]
public class ShopController : ControllerBase
{
    [HttpGet("products")]
    [HttpGet("sales")]
    [HttpPost("products")]
    [HttpPost("orders")]
    public IActionResult Retired() => StatusCode(StatusCodes.Status410Gone);
}
