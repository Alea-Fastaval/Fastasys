using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

// A page in the editor's page list; Infosys's page buttons show the slugs
public record SignupFormPageSummaryDto(string Key, int Order, SignupTexts? Slug, SignupTexts? Title, int Revision);

// A page or config module as stored, in Infosys's JSON shape
public record SignupFormPageDto(string Key, int Revision, JsonElement Definition);

public record SignupConfigModuleDto(string Key, int Revision, JsonElement Definition);

public record UpdateSignupFormPageDto
{
    // The revision the change was made from; a page someone else has saved since is refused with 409
    public required int Revision { get; init; }

    public required JsonElement Definition { get; init; }
}

public record UpdateSignupConfigValueDto
{
    // The keys down to the value; a list entry by its index ("0", "1" …)
    public required IReadOnlyList<string> Path { get; init; }

    public required JsonElement Value { get; init; }
}

/// <summary>
/// Infosys's "Tilpas sider" and "Indstillinger" (menu Tilmelding, SignupAdminController): the signup form's pages and
/// config modules. Infosys changed one text at a time in the JSON files; here the editor saves a whole page, checked by
/// SignupFormRules, and refuses it if someone else saved the page in the meantime. Config values are still changed one
/// at a time, as in Infosys.
/// </summary>
[ApiController]
[Route("api/management/signup-form")]
[Authorize(Policy = "SignupManagement")]
public class SignupFormController(InfosysDbContext db, ILogger<SignupFormController> logger) : ControllerBase
{
    // Two editors changing config values at the same moment: the later one is applied again to the saved module
    private const int ConfigSaveAttempts = 3;

    [HttpGet("pages")]
    public async Task<ActionResult<IReadOnlyList<SignupFormPageSummaryDto>>> GetPages(CancellationToken ct)
    {
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);
        return Ok(
            pages
                .Select(page => (page, definition: SignupFormJson.ParsePage(page.Definition)))
                .OrderBy(entry => entry.definition.Order)
                .ThenBy(entry => entry.page.Key, StringComparer.Ordinal)
                .Select(entry => new SignupFormPageSummaryDto(
                    entry.page.Key,
                    entry.definition.Order,
                    entry.definition.Slug,
                    entry.definition.Title,
                    entry.page.Revision
                ))
                .ToList()
        );
    }

    [HttpGet("pages/{key}")]
    public async Task<ActionResult<SignupFormPageDto>> GetPage(string key, CancellationToken ct)
    {
        var page = await db.SignupFormPages.AsNoTracking().SingleOrDefaultAsync(page => page.Key == key, ct);
        return page == null ? NotFound() : Ok(ToDto(page));
    }

    [HttpPut("pages/{key}")]
    public async Task<ActionResult<SignupFormPageDto>> UpdatePage(
        string key,
        UpdateSignupFormPageDto values,
        CancellationToken ct
    )
    {
        var page = await db.SignupFormPages.SingleOrDefaultAsync(page => page.Key == key, ct);
        if (page == null)
        {
            return NotFound();
        }

        if (page.Revision != values.Revision)
        {
            return PageConflict();
        }

        SignupPageDefinition definition;
        try
        {
            definition = values.Definition.ValueKind == JsonValueKind.Object
                ? values.Definition.Deserialize<SignupPageDefinition>(SignupFormJson.Storage)!
                : throw new JsonException("A page must be a JSON object");
        }
        catch (JsonException exception)
        {
            return BadRequest(new { message = $"The page could not be read: {exception.Message}" });
        }

        var (isValid, error) = SignupFormRules.ValidatePage(definition);
        if (!isValid)
        {
            return BadRequest(new { message = error });
        }

        page.Definition = SignupFormJson.Serialize(definition);
        page.Revision++;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PageConflict();
        }

        logger.LogInformation(
            "Signup page {PageKey} updated to revision {Revision} by user {UserId}",
            key,
            page.Revision,
            CurrentUserId()
        );
        return Ok(ToDto(page));
    }

    // The modules by key, as Infosys's "Vælg modul" lists them
    [HttpGet("config")]
    public async Task<ActionResult<IReadOnlyList<SignupConfigModuleDto>>> GetConfig(CancellationToken ct)
    {
        var modules = await db.SignupConfigModules.AsNoTracking().ToListAsync(ct);
        return Ok(modules.OrderBy(module => module.Key, StringComparer.Ordinal).Select(ToDto).ToList());
    }

    [HttpGet("config/{key}")]
    public async Task<ActionResult<SignupConfigModuleDto>> GetConfigModule(string key, CancellationToken ct)
    {
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(module => module.Key == key, ct);
        return module == null ? NotFound() : Ok(ToDto(module));
    }

    // Infosys's editConfig: one value, found by its keys, gets a new value; keys can't be added or removed
    [HttpPut("config/{key}/value")]
    public async Task<ActionResult<SignupConfigModuleDto>> UpdateConfigValue(
        string key,
        UpdateSignupConfigValueDto values,
        CancellationToken ct
    )
    {
        for (var attempt = 1; ; attempt++)
        {
            var module = await db.SignupConfigModules.SingleOrDefaultAsync(module => module.Key == key, ct);
            if (module == null)
            {
                return NotFound();
            }

            var config = SignupFormJson.ParseConfig(module.Definition);
            var (isValid, error) = SetConfigValue(config, values.Path, values.Value);
            if (!isValid)
            {
                return BadRequest(new { message = error });
            }

            module.Definition = SignupFormJson.Serialize(config);
            module.Revision++;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < ConfigSaveAttempts)
            {
                db.ChangeTracker.Clear();
                continue;
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict(new { message = "The settings were changed by someone else at the same time; try again" });
            }

            logger.LogInformation(
                "Signup config {ConfigKey} updated to revision {Revision} by user {UserId}",
                key,
                module.Revision,
                CurrentUserId()
            );
            return Ok(ToDto(module));
        }
    }

    // Finds the value at path and replaces it with one of the same kind
    public static (bool IsValid, string Error) SetConfigValue(
        JsonObject config,
        IReadOnlyList<string> path,
        JsonElement value
    )
    {
        if (path.Count == 0)
        {
            return (false, "The path is empty");
        }

        JsonNode parent = config;
        for (var i = 0; ; i++)
        {
            var segment = path[i];
            JsonNode? current;
            if (parent is JsonObject parentObject)
            {
                if (!parentObject.TryGetPropertyValue(segment, out current))
                {
                    return (false, $"No setting with the path {string.Join("::", path)}");
                }
            }
            else if (parent is JsonArray parentArray
                && int.TryParse(segment, out var index)
                && index >= 0
                && index < parentArray.Count
                && index.ToString() == segment)
            {
                current = parentArray[index];
            }
            else
            {
                return (false, $"No setting with the path {string.Join("::", path)}");
            }

            if (i < path.Count - 1)
            {
                if (current is not (JsonObject or JsonArray))
                {
                    return (false, $"No setting with the path {string.Join("::", path)}");
                }

                parent = current;
                continue;
            }

            var (isValid, error) = SignupFormRules.ValidateConfigValue(current, value);
            if (!isValid)
            {
                return (false, error);
            }

            var replacement = JsonNode.Parse(value.GetRawText());
            if (parent is JsonObject target)
            {
                target[segment] = replacement;
            }
            else
            {
                ((JsonArray)parent)[int.Parse(segment)] = replacement;
            }

            return (true, string.Empty);
        }
    }

    private ConflictObjectResult PageConflict() =>
        Conflict(new { message = "The page was changed by someone else; reload it and make the change again" });

    private static SignupFormPageDto ToDto(SignupFormPage page) =>
        new(page.Key, page.Revision, JsonSerializer.Deserialize<JsonElement>(page.Definition));

    private static SignupConfigModuleDto ToDto(SignupConfigModule module) =>
        new(module.Key, module.Revision, JsonSerializer.Deserialize<JsonElement>(module.Definition));

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
