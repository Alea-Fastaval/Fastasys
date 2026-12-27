using Fastasys.ApiService.Modules.Signup.Forms;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Data;

/// <summary>
/// The signup form as the previous system had it: its 11 page files (include/signup/pages/*.json) and 8 config files
/// (include/signup/config/*.json), committed as seed data (agreed 2026-12-05) and embedded in the assembly. Each table is
/// filled by the development seed or the explicit operator command. Existing definitions are owned by the editor.
/// </summary>
public static class SignupFormSeed
{
    private const string ResourcePrefix = "Fastasys.ApiService.Data.Seed.Signup.";

    public static void Seed(FastasysDbContext db)
    {
        if (!db.SignupFormPages.Any())
        {
            db.SignupFormPages.AddRange(CreatePages());
        }

        if (!db.SignupConfigModules.Any())
        {
            db.SignupConfigModules.AddRange(CreateConfigModules());
        }

        db.SaveChanges();
    }

    /// <summary>
    /// Explicit PostgreSQL bootstrap for a migrated database. It touches only the signup definitions, not the
    /// opening settings or other development data. Partial catalogs require explicit approval to add missing defaults.
    /// </summary>
    public static async Task<(int PagesAdded, int ConfigModulesAdded)> ProvisionAsync(
        FastasysDbContext db,
        CancellationToken ct = default,
        bool addMissing = false
    )
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize the empty-table checks with concurrent provisioning and editor writes.
        // The lock does not block readers of the form.
        await db.Database.ExecuteSqlRawAsync(
            "LOCK TABLE signup_form_pages, signup_config_modules IN SHARE ROW EXCLUSIVE MODE",
            ct
        );
        var existingPages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);
        var existingModuleKeys = await db.SignupConfigModules.Select(module => module.Key).ToListAsync(ct);
        var pageKeys = existingPages.Select(page => page.Key).ToHashSet(StringComparer.Ordinal);
        var moduleKeys = existingModuleKeys.ToHashSet(StringComparer.Ordinal);
        var pages = CreatePages().Where(page => !pageKeys.Contains(page.Key)).ToArray();
        var modules = CreateConfigModules().Where(module => !moduleKeys.Contains(module.Key)).ToArray();

        if (!addMissing && ((pageKeys.Count > 0 && pages.Length > 0) || (moduleKeys.Count > 0 && modules.Length > 0)))
        {
            throw new InvalidOperationException(
                $"Signup definitions are incomplete ({pages.Length} missing seed pages, {modules.Length} missing seed modules). "
                    + "No changes made. Review the missing defaults before rerunning with --add-missing."
            );
        }

        if (existingPages.Count > 0 && pages.Length > 0)
        {
            // Keep every organizer-controlled position. Append missing defaults in their original relative order.
            var lastOrder = existingPages.Max(page => SignupFormJson.ParsePage(page.Definition).Order);
            if ((long)lastOrder + pages.Length > int.MaxValue)
            {
                throw new InvalidOperationException("Reorder the existing signup pages before adding missing defaults.");
            }

            foreach (var (page, definition) in pages
                .Select(page => (Page: page, Definition: SignupFormJson.ParsePage(page.Definition)))
                .OrderBy(item => item.Definition.Order)
                .ThenBy(item => item.Page.Key, StringComparer.Ordinal))
            {
                page.Definition = SignupFormJson.Serialize(definition with { Order = ++lastOrder });
            }
        }
        db.SignupFormPages.AddRange(pages);
        db.SignupConfigModules.AddRange(modules);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return (pages.Length, modules.Length);
    }

    private static SignupFormPage[] CreatePages() =>
        [.. ReadResources("pages").Select(file => new SignupFormPage
        {
            Key = file.Key,
            Definition = PageFromSeed(file.Key, file.Json),
        })];

    private static SignupConfigModule[] CreateConfigModules() =>
        [.. ReadResources("config").Select(file => new SignupConfigModule
        {
            Key = file.Key,
            Definition = ConfigFromSeed(file.Json),
        })];

    // The files in Data/Seed/Signup/<folder>, by key (the file name without .json), sorted by key
    public static IReadOnlyList<(string Key, string Json)> ReadResources(string folder)
    {
        var assembly = typeof(SignupFormSeed).Assembly;
        var prefix = $"{ResourcePrefix}{folder}.";
        const string suffix = ".json";

        return
        [
            .. assembly
                .GetManifestResourceNames()
                .Where(name => name.StartsWith(prefix, StringComparison.Ordinal)
                    && name.EndsWith(suffix, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(name =>
                {
                    using var stream = assembly.GetManifestResourceStream(name)!;
                    using var reader = new StreamReader(stream);
                    return (name[prefix.Length..^suffix.Length], reader.ReadToEnd());
                }),
        ];
    }

    // A page file as it is stored: "true" texts become true, number option values become texts, and the page must pass
    // the editor's checks
    public static string PageFromSeed(string key, string json)
    {
        var page = SignupFormJson.ParsePage(json);
        var (isValid, error) = SignupFormRules.ValidatePage(page);
        if (!isValid)
        {
            throw new InvalidOperationException($"The seeded signup page {key} is invalid:\n{error}");
        }

        return SignupFormJson.Serialize(page);
    }

    // A config file as it is stored. The previous system's editor saved numbers as texts, which is how main.json got "age_young":
    // "21"; those texts become numbers again (agreed 2026-12-05). Only main.json has any, all at the top level.
    public static string ConfigFromSeed(string json)
    {
        var config = SignupFormJson.ParseConfig(json);
        foreach (var (name, value) in config.ToList())
        {
            if (value is JsonValue text
                && text.TryGetValue<string>(out var digits)
                && digits.Length > 0
                && digits.All(char.IsAsciiDigit)
                && int.TryParse(digits, out var number))
            {
                config[name] = number;
            }
        }

        return SignupFormJson.Serialize(config);
    }
}
