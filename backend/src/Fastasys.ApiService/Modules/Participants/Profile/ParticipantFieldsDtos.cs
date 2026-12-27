using System.Text.Json;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Modules.Participants.Profile;

// The fields of the previous system create form (deltager/opret)
public abstract record ParticipantFieldsDto
{
    public DateOnly? BirthDate { get; init; }
    public int CategoryId { get; init; }
    public int AmountPaid { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Email { get; init; }
    public string? AddressLine1 { get; init; }
    public string? AddressLine2 { get; init; }
    public string? ZipCode { get; init; }
    public string? City { get; init; }
    public string? PhoneNumber { get; init; }
    public PreferredLanguage PreferredLanguage { get; init; }
    public bool SuperHero { get; init; }
    public bool IsAuthorOrDesigner { get; init; }
    public bool SetupHelpMonday { get; init; }
    public bool SetupHelpTuesday { get; init; }
    public int DesiredActivities { get; init; }
    public int DesiredHeroTasks { get; init; }
    public bool SuperGameMaster { get; init; }
    public string? YouthClub { get; init; }

    // The previous system's forms have Land, Arrangørområde, Scenarie and (on create) the activity languages, but ignore them
    // because the columns were renamed. Fixed on 2026-11-11: they are saved.
    // Land: null keeps the country (DK on create)
    public string? CountryCode { get; init; }

    // null is "Intet arrangørområde" / "Intet scenarie/brætspil"
    public int? OrganizerAreaId { get; init; }
    public int? GameActivityId { get; init; }

    // Only used when at least one is ticked, as in the previous system edit form; otherwise a new participant gets dansk
    // (the column default) and an existing one keeps their languages
    public IReadOnlyList<ParticipantLanguage>? ActivityLanguages { get; init; }
}

public record CreateParticipantDto : ParticipantFieldsDto;

// The fields of the previous system edit form (deltager/retdeltager): the create fields plus Annulleret
public record UpdateParticipantDto : ParticipantFieldsDto
{
    public bool IsAnnulled { get; init; }
}

// The previous system deltager/ajax/editable/:id: changes one field from the participant page
public record UpdateParticipantFieldDto(JsonElement Value);
