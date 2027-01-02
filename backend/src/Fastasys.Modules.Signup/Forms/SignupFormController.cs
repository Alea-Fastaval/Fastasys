using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fastasys.Modules.Signup;
using Microsoft.Extensions.Logging;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.Forms;

// A page in the editor's page list; the previous system's page buttons show the slugs
public record SignupFormPageSummaryDto(string Key, int Order, SignupTexts? Slug, SignupTexts? Title, int Revision, IReadOnlyList<string>? Modules = null);

// A page or config module as stored, in the previous system's JSON shape
public record SignupFormPageDto(string Key, int Revision, JsonElement Definition);

public record SignupPreviewPageDto(string Key, JsonObject Data);

public record CreateSignupFormPageDto(string? Key, SignupTexts? Slug, SignupTexts? Title);

public record SignupFormPageVersionDto(string Key, int Revision);

public record UpdateSignupFormPageOrderDto(IReadOnlyList<SignupFormPageVersionDto>? Pages);

public record SignupConfigModuleDto(string Key, int Revision, JsonElement Definition);

public record RepairSignupFormDto(bool Confirmed);

public record SignupFormRepairResultDto(int PagesRepaired, int ConfigModulesAdded);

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
/// The previous system's "Tilpas sider" and "Indstillinger" (menu Tilmelding, SignupAdminController): the signup form's pages and
/// config modules. The previous system changed one text at a time in the JSON files; here the editor saves a whole page, checked by
/// SignupFormRules, and refuses it if someone else saved the page in the meantime. Config values are still changed one
/// at a time, as in the previous system.
/// </summary>
[ApiController]
[Route("api/management/signup-form")]
[Authorize(Policy = "SignupManagement")]
public class SignupFormController(SignupFormData db, ILogger<SignupFormController> logger, IJuniorSignupSettingsGuard? juniorGroups = null) : ControllerBase
{
    // Two editors changing config values at the same moment: the later one is applied again to the saved module
    private const int ConfigSaveAttempts = 3;

    [HttpGet("pages")]
    public async Task<ActionResult<IReadOnlyList<SignupFormPageSummaryDto>>> GetPages(CancellationToken ct)
    {
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);
        return Ok(Summarize(pages));
    }

    // Staff sees the saved form, even when the public page list is filtered by the
    // opening dates. This endpoint accepts no participant input and never writes.
    [HttpGet("preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<IReadOnlyList<SignupPreviewPageDto>>> GetPreview(CancellationToken ct)
    {
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);
        return Ok(
            pages
                .Select(page => (
                    Page: new SignupPreviewPageDto(
                        page.Key,
                        SignupPublicContent.PageForSignup(page.Key, page.Definition, mainConfig: null, isLate: false)
                    ),
                    Order: SignupFormJson.ParsePage(page.Definition).Order
                ))
                .OrderBy(item => item.Order)
                .ThenBy(item => item.Page.Key, StringComparer.Ordinal)
                .Select(item => item.Page)
                .ToList()
        );
    }

    [HttpPost("repair")]
    public async Task<ActionResult<SignupFormRepairResultDto>> Repair(RepairSignupFormDto request, CancellationToken ct)
    {
        if (!request.Confirmed)
            return BadRequest(new { message = "Confirm that you have reviewed the default signup configuration before adding missing definitions." });

        await using var lease = juniorGroups is null ? null : await juniorGroups.AcquireWriteLeaseAsync(ct);
        if (juniorGroups is not null && await juniorGroups.HasDaySensitiveSchedulesAsync(ct)
            && !await db.SignupConfigModules.AnyAsync(module => module.Key == SignupPublicContent.ActivitiesConfigKey, ct))
            return Conflict(new { code = "junior_group_day_settings_in_use", message = "Restore the stored activity day cutoff before repairing the form" });
        try
        {
            var (pagesRepaired, configModulesAdded) = await SignupFormSeed.RepairMissingCoreAsync(db, ct);
            logger.LogInformation("Signup form repaired by user {UserId}: {Pages} pages, {Modules} configuration modules added or repaired.",
                CurrentUserId(), pagesRepaired, configModulesAdded);
            return Ok(new SignupFormRepairResultDto(pagesRepaired, configModulesAdded));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpPost("pages")]
    public async Task<ActionResult<SignupFormPageDto>> CreatePage(CreateSignupFormPageDto values, CancellationToken ct)
    {
        if (values.Key is not { Length: > 0 and <= SignupFormPage.MaxKeyLength } key ||
            !Regex.IsMatch(key, @"\A[a-z][a-z0-9-]*\z"))
        {
            return BadRequest(new { message = "Use a lowercase key starting with a letter, with up to 32 letters, digits or hyphens" });
        }
        if (!HasBothLanguages(values.Slug) || !HasBothLanguages(values.Title))
        {
            return BadRequest(new { message = "Enter a slug and title in both Danish and English" });
        }

        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (transaction is not null) await LockPageStructure(ct);
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);
        if (pages.Any(page => page.Key == key))
        {
            return Conflict(new { message = "A page with this key already exists" });
        }

        var lastOrder = pages.Select(page => SignupFormJson.ParsePage(page.Definition).Order).DefaultIfEmpty(0).Max();
        if (lastOrder == int.MaxValue)
        {
            return BadRequest(new { message = "Save a new page order before adding another page" });
        }
        var definition = new SignupPageDefinition
        {
            Title = TrimTexts(values.Title!),
            Slug = TrimTexts(values.Slug!),
            Order = lastOrder + 1,
            Sections = [],
        };
        var page = new SignupFormPage { Key = key, Definition = SignupFormJson.Serialize(definition) };
        db.SignupFormPages.Add(page);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        logger.LogInformation("Signup page {PageKey} created by user {UserId}", page.Key, CurrentUserId());
        return CreatedAtAction(nameof(GetPage), new { key = page.Key }, ToDto(page));
    }

    [HttpPut("page-order")]
    public async Task<ActionResult<IReadOnlyList<SignupFormPageSummaryDto>>> UpdatePageOrder(
        UpdateSignupFormPageOrderDto values,
        CancellationToken ct
    )
    {
        if (values.Pages is not { Count: > 0 } order ||
            order.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Key)) ||
            order.Select(entry => entry.Key).Distinct(StringComparer.Ordinal).Count() != order.Count)
        {
            return BadRequest(new { message = "Specify each page exactly once" });
        }

        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (transaction is not null) await LockPageStructure(ct);
        var pages = await db.SignupFormPages.ToDictionaryAsync(page => page.Key, StringComparer.Ordinal, ct);
        if (pages.Count != order.Count ||
            order.Any(entry => !pages.TryGetValue(entry.Key, out var page) || entry.Revision != page.Revision))
        {
            return Conflict(new { message = "The page list changed; refresh it and choose the order again" });
        }

        for (var index = 0; index < order.Count; index++)
        {
            var page = pages[order[index].Key];
            if (SignupFormJson.ParsePage(page.Definition).Order == index + 1) continue;

            // Update only order; do not strip existing keys or rules from an imported the previous system page.
            var document = JsonNode.Parse(page.Definition)!.AsObject();
            document["order"] = index + 1;
            page.Definition = SignupFormJson.Serialize(document);
            page.Revision++;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PageConflict();
        }
        if (transaction is not null) await transaction.CommitAsync(ct);
        logger.LogInformation("Signup pages reordered by user {UserId}", CurrentUserId());
        return Ok(Summarize(pages.Values));
    }

    // Serialize the short create/reorder operations with each other and with page edits, while allowing reads.
    private Task LockPageStructure(CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("LOCK TABLE signup_form_pages IN SHARE ROW EXCLUSIVE MODE", ct);

    private static IReadOnlyList<SignupFormPageSummaryDto> Summarize(IEnumerable<SignupFormPage> pages) =>
        pages.Select(page => (page, definition: SignupFormJson.ParsePage(page.Definition)))
            .OrderBy(entry => entry.definition.Order)
            .ThenBy(entry => entry.page.Key, StringComparer.Ordinal)
            .Select(entry => new SignupFormPageSummaryDto(
                entry.page.Key,
                entry.definition.Order,
                entry.definition.Slug,
                entry.definition.Title,
                entry.page.Revision,
                entry.definition.Sections?.Select(section => section.Module).OfType<string>().Distinct(StringComparer.Ordinal).ToArray() ?? []
            ))
            .ToList();

    private static bool HasBothLanguages(SignupTexts? texts) =>
        !string.IsNullOrWhiteSpace(texts?.Danish) && !string.IsNullOrWhiteSpace(texts?.English);

    private static SignupTexts TrimTexts(SignupTexts texts) =>
        texts with { Danish = texts.Danish!.Trim(), English = texts.English!.Trim() };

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
            "Signup page updated to revision {Revision} by user {UserId}",
            page.Revision,
            CurrentUserId()
        );
        return Ok(ToDto(page));
    }

    // The modules by key, as the previous system's "Vælg modul" lists them
    [HttpGet("config")]
    public async Task<ActionResult<IReadOnlyList<SignupConfigModuleDto>>> GetConfig(CancellationToken ct)
    {
        var modules = await db.SignupConfigModules.AsNoTracking().Where(module => module.Key != SignupPublicRelease.Key).ToListAsync(ct);
        return Ok(modules.OrderBy(module => module.Key, StringComparer.Ordinal).Select(ToDto).ToList());
    }

    [HttpGet("config/{key}")]
    public async Task<ActionResult<SignupConfigModuleDto>> GetConfigModule(string key, CancellationToken ct)
    {
        if (key == SignupPublicRelease.Key) return NotFound();
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(module => module.Key == key, ct);
        return module == null ? NotFound() : Ok(ToDto(module));
    }

    // The previous system's editConfig: one value, found by its keys, gets a new value; keys can't be added or removed
    [HttpPut("config/{key}/value")]
    public async Task<ActionResult<SignupConfigModuleDto>> UpdateConfigValue(
        string key,
        UpdateSignupConfigValueDto values,
        CancellationToken ct
    )
    {
        if (key == SignupPublicRelease.Key) return NotFound();
        var cutoffChange = key == SignupPublicContent.ActivitiesConfigKey && values.Path.SequenceEqual(["day_cutoff"]);
        await using var lease = cutoffChange && juniorGroups is not null ? await juniorGroups.AcquireWriteLeaseAsync(ct) : null;
        for (var attempt = 1; ; attempt++)
        {
            var module = await db.SignupConfigModules.SingleOrDefaultAsync(module => module.Key == key, ct);
            if (module == null)
            {
                return NotFound();
            }

            var config = SignupFormJson.ParseConfig(module.Definition);
            var oldCutoff = cutoffChange ? SignupPublicContent.NumberOf(config["day_cutoff"]) : 0;
            var (isValid, error) = SetConfigValue(config, values.Path, values.Value);
            if (!isValid)
            {
                return BadRequest(new { message = error });
            }

            if (cutoffChange && oldCutoff != SignupPublicContent.NumberOf(config["day_cutoff"])
                && juniorGroups is not null && await juniorGroups.HasDaySensitiveSchedulesAsync(ct))
                return Conflict(new { code = "junior_group_day_settings_in_use", message = "The day cutoff cannot change while Junior signup groups exist" });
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
                "Signup config updated to revision {Revision} by user {UserId}",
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
