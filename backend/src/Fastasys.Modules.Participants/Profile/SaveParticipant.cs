using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.Globalization;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

public enum ProfileWriteOutcome { Saved, NotFound, Invalid, Conflict }
public record ProfileWriteResult(ProfileWriteOutcome Outcome, int Id, string? Message = null);

public sealed class SaveParticipant(IProfileStore store, IProfileValidationFacts facts)
{
    private const int MaxTinyUnsigned = 255;
    private const int MinTinySigned = -128;
    private const int MaxTinySigned = 127;

    public async Task<ProfileWriteResult> CreateAsync(CreateParticipantDto dto)
    {
        if (dto.CategoryId == ParticipantCategoryIds.Junior)
            return new(ProfileWriteOutcome.Conflict, 0, JuniorAdmissionMessage);
        var (isValid, error) = await ValidateAsync(dto);
        if (!isValid) return new(ProfileWriteOutcome.Invalid, 0, error);

        var now = DateTime.UtcNow;
        var participant = store.New();
        participant.CreatedAt = participant.UpdatedAt = participant.SignedUpAt = now;
        participant.AmountPaid = dto.AmountPaid;
        Apply(participant, dto);
        Normalize(participant);

        // Two participants created at the same time can get the same lowest free id; the second one tries again
        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var usedIds = await store.UsedIdsAsync();
            participant.Id = ParticipantRules.LowestFreeId(usedIds);
            store.Add(participant);
            try
            {
                await store.SaveAsync();
                break;
            }
            catch (DbUpdateException) when (attempt < attempts)
            {
                store.Detach(participant);
            }
        }

        return new(ProfileWriteOutcome.Saved, participant.Id);
    }

    public async Task<ProfileWriteResult> UpdateAsync(int id, UpdateParticipantDto dto)
    {
        var participant = await store.FindAsync(id);
        if (participant == null) return new(ProfileWriteOutcome.NotFound, id, "Participant not found");

        var (isValid, error) = await ValidateAsync(dto);
        if (!isValid) return new(ProfileWriteOutcome.Invalid, id, error);

        if (JuniorAdmissionChanged(participant.CategoryId, participant.IsAnnulled, dto.CategoryId, dto.IsAnnulled))
            return new(ProfileWriteOutcome.Conflict, id, JuniorAdmissionMessage);

        // Existing profile forms still work, but cannot overwrite an audited balance (including stale forms).
        Apply(participant, dto);
        if (!await facts.HasAuditedPaymentsAsync(id)) participant.AmountPaid = dto.AmountPaid;
        participant.IsAnnulled = dto.IsAnnulled;
        return await StoreUpdatedProfileAsync(participant, id);
    }

    public async Task<ProfileWriteResult> UpdateFieldAsync(int id, string field, JsonElement value)
    {
        var participant = await store.FindAsync(id);
        if (participant == null) return new(ProfileWriteOutcome.NotFound, id, "Participant not found");

        var previousCategory = participant.CategoryId;
        var previousAnnulled = participant.IsAnnulled;
        if (field == "amountPaid")
        {
            int? amount = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var paid) ? paid : null;
            if (await facts.HasAuditedPaymentsAsync(id))
                return new(ProfileWriteOutcome.Conflict, id, "Audited payments must be corrected through Payments.");
            if (!amount.HasValue) return new(ProfileWriteOutcome.Invalid, id, "Value must be a whole number");
            participant.AmountPaid = amount.Value;
        }
        else
        {
            var (isValid, error) = await ApplyFieldAsync(participant, field, value);
            if (!isValid) return new(ProfileWriteOutcome.Invalid, id, error);
        }

        if (JuniorAdmissionChanged(previousCategory, previousAnnulled, participant.CategoryId, participant.IsAnnulled))
            return new(ProfileWriteOutcome.Conflict, id, JuniorAdmissionMessage);
        return await StoreUpdatedProfileAsync(participant, id);
    }

    private const string JuniorAdmissionMessage = "Junior admission must use the signup or waitlist workflow.";

    private static bool JuniorAdmissionChanged(int beforeCategory, bool beforeAnnulled, int category, bool annulled) =>
        (category != beforeCategory && (category == ParticipantCategoryIds.Junior || beforeCategory == ParticipantCategoryIds.Junior))
        || (category == ParticipantCategoryIds.Junior && beforeAnnulled && !annulled);

    private async Task<ProfileWriteResult> StoreUpdatedProfileAsync(ParticipantProfileData participant, int id)
    {
        Normalize(participant);
        participant.UpdatedAt = DateTime.UtcNow;
        if (!await store.TrySaveAsync())
            return new(ProfileWriteOutcome.Conflict, id, "The participant balance changed. Reload and retry.");

        return new(ProfileWriteOutcome.Saved, id);
    }

    private async Task<(bool IsValid, string Error)> ValidateAsync(ParticipantFieldsDto dto)
    {
        if (!await store.CategoryExistsAsync(dto.CategoryId)) return (false, "Unknown category");
        if (!Enum.IsDefined(dto.PreferredLanguage)) return (false, "Unknown preferred language");

        var (textValid, textError) = ValidateLengths(
            ("First name", dto.FirstName, 128),
            ("Last name", dto.LastName, 256),
            ("Email", dto.Email, 512),
            ("Address", dto.AddressLine1, 128),
            ("Address line 2", dto.AddressLine2, 128),
            ("Zip code", dto.ZipCode, 32),
            ("City", dto.City, 128),
            ("Phone number", dto.PhoneNumber, 32),
            ("Youth club", dto.YouthClub, 128));
        if (!textValid) return (false, textError);

        if (dto.DesiredActivities is < 0 or > MaxTinyUnsigned) return (false, $"Desired activities must be between 0 and {MaxTinyUnsigned}");
        if (dto.DesiredHeroTasks is < 0 or > MaxTinyUnsigned) return (false, $"Desired hero tasks must be between 0 and {MaxTinyUnsigned}");

        if (dto.CountryCode != null && !await IsKnownCountryAsync(dto.CountryCode)) return (false, "Unknown country");
        if (dto.OrganizerAreaId != null && !await IsKnownOrganizerAreaAsync(dto.OrganizerAreaId.Value)) return (false, "Unknown organizer area");
        if (dto.GameActivityId != null && !await IsKnownGameAsync(dto.GameActivityId.Value)) return (false, "Unknown scenario or board game");
        if (dto.ActivityLanguages != null && dto.ActivityLanguages.Any(l => !Enum.IsDefined(l))) return (false, "Unknown activity language");

        return (true, string.Empty);
    }

    private Task<bool> IsKnownCountryAsync(string code) => store.CountryExistsAsync(code);

    private Task<bool> IsKnownOrganizerAreaAsync(int id) => facts.IsActiveOrganizerAreaAsync(id);

    // The participant page and the forms only offer scenarios and board games (the previous system ParticipantModel::getGames)
    private Task<bool> IsKnownGameAsync(int id) =>
        facts.IsKnownGameAsync(id);

    private static (bool IsValid, string Error) ValidateLengths(params (string Name, string? Value, int Max)[] fields)
    {
        foreach (var (name, value, max) in fields)
        {
            if ((value?.Length ?? 0) > max) return (false, $"{name} can be at most {max} characters");
        }

        return (true, string.Empty);
    }

    private static void Apply(ParticipantProfileData participant, ParticipantFieldsDto dto)
    {
        participant.BirthDate = dto.BirthDate;
        participant.CategoryId = dto.CategoryId;
        participant.FirstName = dto.FirstName ?? string.Empty;
        participant.LastName = dto.LastName ?? string.Empty;
        participant.Email = dto.Email ?? string.Empty;
        participant.AddressLine1 = dto.AddressLine1 ?? string.Empty;
        participant.AddressLine2 = dto.AddressLine2 ?? string.Empty;
        participant.ZipCode = dto.ZipCode ?? string.Empty;
        participant.City = dto.City ?? string.Empty;
        participant.PhoneNumber = dto.PhoneNumber ?? string.Empty;
        participant.PreferredLanguage = dto.PreferredLanguage;
        participant.SuperHero = dto.SuperHero;
        participant.IsAuthorOrDesigner = dto.IsAuthorOrDesigner;
        participant.SetupHelpMonday = dto.SetupHelpMonday;
        participant.SetupHelpTuesday = dto.SetupHelpTuesday;
        participant.DesiredActivities = dto.DesiredActivities;
        participant.DesiredHeroTasks = dto.DesiredHeroTasks;
        participant.SuperGameMaster = dto.SuperGameMaster;
        participant.YouthClub = dto.YouthClub ?? string.Empty;
        participant.OrganizerAreaId = dto.OrganizerAreaId;
        // The participant form no longer sends an own-game field. Preserve old links
        // on a normal edit, while accepting an explicit non-null value from older staff clients.
        if (dto.GameActivityId.HasValue) participant.GameActivityId = dto.GameActivityId;
        if (dto.CountryCode != null) participant.CountryCode = dto.CountryCode;
        if (dto.ActivityLanguages is { Count: > 0 })
        {
            participant.ActivityLanguages = dto.ActivityLanguages.Distinct().Order().ToList();
        }
    }

    // The previous system Deltagere::insert and ::update normalize the phone number and e-mail on every save
    private static void Normalize(ParticipantProfileData participant)
    {
        participant.PhoneNumber = ParticipantRules.NormalizePhone(participant.PhoneNumber);
        participant.Email = ParticipantRules.NormalizeEmail(participant.Email);
    }

    // Sets one field from the participant page. Returns whether the value was valid and, if not, why.
    private async Task<(bool IsValid, string Error)> ApplyFieldAsync(ParticipantProfileData p, string field, JsonElement value)
    {
        switch (field)
        {
            // The previous system edits the name and the address as one text each; they are two fields each here, so a name
            // or address with spaces is no longer split wrongly (bug fixed on 2026-11-11)
            case "firstName": return SetText(value, 128, v => p.FirstName = v);
            case "lastName": return SetText(value, 256, v => p.LastName = v);
            case "addressLine1": return SetText(value, 128, v => p.AddressLine1 = v);
            case "addressLine2": return SetText(value, 128, v => p.AddressLine2 = v);
            case "nickname": return SetText(value, 256, v => p.Nickname = v);
            case "email": return SetText(value, 512, v => p.Email = v);
            case "phoneNumber": return SetText(value, 32, v => p.PhoneNumber = v);
            case "zipCode": return SetText(value, 32, v => p.ZipCode = v);
            case "city": return SetText(value, 128, v => p.City = v);
            case "youthClub": return SetText(value, 128, v => p.YouthClub = v);
            case "adminNote": return SetText(value, null, v => p.AdminNote = v);
            case "messageToParticipant": return SetText(value, null, v => p.MessageToParticipant = v);
            case "paymentNote": return SetText(value, null, v => p.PaymentNote = v);
            case "commentNote": return SetText(value, null, v => p.CommentNote = v);
            case "heroForceNote": return SetText(value, null, v => p.HeroForceNote = v);
            case "juniorContact": return SetText(value, null, v => p.JuniorContact = v);
            case "juniorComment": return SetText(value, null, v => p.JuniorComment = v);
            case "sleepingNote": return SetText(value, null, v => p.SleepingNote = v);

            case "photoConsent": return SetBool(value, v => p.PhotoConsent = v);
            case "isAuthorOrDesigner": return SetBool(value, v => p.IsAuthorOrDesigner = v);
            case "superGameMaster": return SetBool(value, v => p.SuperGameMaster = v);
            case "juniorGameMaster": return SetBool(value, v => p.JuniorGameMaster = v);
            case "superRulesGuide": return SetBool(value, v => p.SuperRulesGuide = v);
            case "setupHelpMonday": return SetBool(value, v => p.SetupHelpMonday = v);
            case "setupHelpTuesday": return SetBool(value, v => p.SetupHelpTuesday = v);
            case "financialSupport": return SetBool(value, v => p.FinancialSupport = v);
            case "isAnnulled": return SetBool(value, v => p.IsAnnulled = v);
            case "isActivityLocked": return SetBool(value, v => p.IsActivityLocked = v);

            case "extraVouchers": return SetInt(value, MinTinySigned, MaxTinySigned, v => p.ExtraVouchers = v);
            case "desiredActivities": return SetInt(value, 0, MaxTinyUnsigned, v => p.DesiredActivities = v);
            case "desiredHeroTasks": return SetInt(value, 0, MaxTinyUnsigned, v => p.DesiredHeroTasks = v);
            case "maxGameMasterRuns": return SetOptionalInt(value, 0, MaxTinyUnsigned, v => p.MaxGameMasterRuns = v);
            case "maxRulesGuideGames": return SetOptionalInt(value, 0, MaxTinyUnsigned, v => p.MaxRulesGuideGames = v);

            // The previous system stored 0000-00-00 when the date couldn't be read; an invalid date is now refused (bug fixed
            // on 2026-11-11). null means unknown.
            case "birthDate":
                if (value.ValueKind == JsonValueKind.Null) { p.BirthDate = null; return (true, string.Empty); }
                if (value.ValueKind == JsonValueKind.String
                    && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    p.BirthDate = date;
                    return (true, string.Empty);
                }
                return (false, "Birth date must be a date (yyyy-MM-dd) or null");

            case "pronouns":
                if (value.ValueKind == JsonValueKind.String && ParticipantRules.IsValidPronouns(value.GetString()))
                {
                    p.Pronouns = value.GetString()!;
                    return (true, string.Empty);
                }
                return (false, "Unknown pronouns");

            case "preferredLanguage":
                if (value.ValueKind == JsonValueKind.String && Enum.TryParse<PreferredLanguage>(value.GetString(), out var language)
                    && Enum.IsDefined(language) && !int.TryParse(value.GetString(), out _))
                {
                    p.PreferredLanguage = language;
                    return (true, string.Empty);
                }
                return (false, "Unknown preferred language");

            case "categoryId":
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var categoryId)
                    && await store.CategoryExistsAsync(categoryId))
                {
                    p.CategoryId = categoryId;
                    return (true, string.Empty);
                }
                return (false, "Unknown category");

            case "countryCode":
                if (value.ValueKind == JsonValueKind.String && value.GetString() is { } code
                    && await IsKnownCountryAsync(code))
                {
                    p.CountryCode = code;
                    return (true, string.Empty);
                }
                return (false, "Unknown country");

            // The previous system "Intet arrangørområde" clears it
            case "organizerAreaId":
                if (value.ValueKind == JsonValueKind.Null) { p.OrganizerAreaId = null; return (true, string.Empty); }
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var areaId)
                    && await IsKnownOrganizerAreaAsync(areaId))
                {
                    p.OrganizerAreaId = areaId;
                    return (true, string.Empty);
                }
                return (false, "Unknown organizer area");

            // The previous system "Intet scenarie/brætspil" clears it
            // "Skabelon:" in the IDkort box (the previous system "participant-template", ParticipantModel::updateParticipantIdTemplate):
            // null or 0 ("Default") removes the participant's own template
            case "idCardTemplateId":
                if (value.ValueKind == JsonValueKind.Null || (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var none) && none == 0))
                {
                    p.IdCardTemplateId = null;
                    return (true, string.Empty);
                }
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var templateId)
                    && await store.TemplateExistsAsync(templateId))
                {
                    p.IdCardTemplateId = templateId;
                    return (true, string.Empty);
                }
                return (false, "Unknown ID card template");

            case "gameActivityId":
                if (value.ValueKind == JsonValueKind.Null) { p.GameActivityId = null; return (true, string.Empty); }
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var gameId)
                    && await IsKnownGameAsync(gameId))
                {
                    p.GameActivityId = gameId;
                    return (true, string.Empty);
                }
                return (false, "Unknown scenario or board game");

            default:
                return (false, "Unknown field");
        }
    }

    private static (bool IsValid, string Error) SetText(JsonElement value, int? maxLength, Action<string> set)
    {
        if (value.ValueKind != JsonValueKind.String) return (false, "Value must be a text");
        var text = value.GetString()!;
        if (maxLength != null && text.Length > maxLength) return (false, $"Value can be at most {maxLength} characters");
        set(text);
        return (true, string.Empty);
    }

    private static (bool IsValid, string Error) SetBool(JsonElement value, Action<bool> set)
    {
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return (false, "Value must be true or false");
        set(value.GetBoolean());
        return (true, string.Empty);
    }

    private static (bool IsValid, string Error) SetInt(JsonElement value, int min, int max, Action<int> set)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number)) return (false, "Value must be a whole number");
        if (number < min || number > max) return (false, $"Value must be between {min} and {max}");
        set(number);
        return (true, string.Empty);
    }

    private static (bool IsValid, string Error) SetOptionalInt(JsonElement value, int min, int max, Action<int?> set)
    {
        if (value.ValueKind == JsonValueKind.Null) { set(null); return (true, string.Empty); }
        return SetInt(value, min, max, v => set(v));
    }

}
