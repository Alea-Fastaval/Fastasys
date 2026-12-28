using Fastasys.Modules.Tickets.Persistence;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Catalog;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Tickets.Entitlements;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// Pins the previous system's Indgang pages (EntranceController) and the tickets on the participant (deltagere_indgang), ported on
// 2026-11-24 with explicit kind fields instead of words in the name and the four agreed bug fixes.
public class TicketTypesTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FastasysDbContext CreateDbContext()
    {
        var context = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        context.Database.EnsureCreated();
        return context;
    }

    // Fastaval 2027: Wednesday 24 to Monday 29 March
    private static readonly ConventionOptions Convention = new()
    {
        Start = new DateOnly(2027, 3, 24),
        End = new DateOnly(2027, 3, 29),
    };

    private static TicketTypesController Types(TicketCatalogTestDatabase database) =>
        new(database.Api, Options.Create(Convention), NullLogger<TicketTypesController>.Instance, new TicketCatalogOperations(database.Catalog));

    private static ParticipantTicketsController Tickets(FastasysDbContext db) =>
        new(db, ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(db), NullLogger<ParticipantTicketsController>.Instance);

    private static TicketType Type(
        int id,
        string name,
        int day = 24,
        TicketKind kind = TicketKind.Entrance,
        bool partout = false
    ) =>
        new()
        {
            Id = id,
            Name = name,
            Price = 75,
            Day = new DateOnly(2027, 3, day),
            Kind = kind,
            IsAllConvention = partout,
        };

    private static CreateTicketTypeDto ValidCreate() =>
        new()
        {
            Name = "Indgang - Partout",
            Price = 300,
            Day = new DateOnly(2027, 3, 24),
            Kind = TicketKind.Entrance,
            IsAllConvention = true,
        };

    // A ticket for one day, Thursday
    private static CreateTicketTypeDto DayTicket() =>
        ValidCreate() with
        {
            Name = "Indgang - Enkelt",
            Price = 75,
            Day = new DateOnly(2027, 3, 25),
            IsAllConvention = false,
        };

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    private static async Task SeedAsync(
        FastasysDbContext db,
        IEnumerable<TicketType> types,
        params (int Participant, int Type)[] tickets
    )
    {
        db.TicketTypes.AddRange(types);
        foreach (var id in tickets.Select(t => t.Participant).Distinct())
            db.Participants.Add(
                new Participant
                {
                    Id = id,
                    FirstName = "Deltager",
                    LastName = id.ToString(),
                }
            );
        db.ParticipantTickets.AddRange(
            tickets.Select(t => new ParticipantTicket { ParticipantId = t.Participant, TicketTypeId = t.Type })
        );
        await db.SaveChangesAsync(Ct);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync("""SELECT setval(pg_get_serial_sequence('ticket_types', 'Id'), (SELECT MAX("Id") FROM ticket_types))""", Ct);
        db.ChangeTracker.Clear();
    }

    [PostgresFact]
    public async Task GetAll_SortsByNameLikeStrcmp_WithTheNumberSold()
    {
        // The previous system entryTypes: usort with strcmp (byte-wise, so capitals first), ties in id order; "Antal solgt"
        // counts every participant who has the type
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(
            db,
            [
                Type(1, "indgang"),
                Type(2, "Overnatning - Enkelt", day: 25),
                Type(3, "Indgang - Enkelt"),
                Type(4, "Indgang - Enkelt", day: 25),
            ],
            (1, 3),
            (2, 3),
            (2, 2)
        );

        var types = Value(await Types(database).GetAll()).ToList();

        Assert.Equal([3, 4, 2, 1], types.Select(t => t.Id));
        Assert.Equal([2, 0, 1, 0], types.Select(t => t.SoldCount));
    }

    [PostgresFact]
    public async Task TheCountsLeaveOutAnnulledParticipants()
    {
        // The previous system counted the tickets of annulled participants too; they are left out (agreed 2026-11-25), in "Antal
        // solgt" and in the statistics. Their tickets still keep the type from being deleted.
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(
            db,
            [Type(1, "Indgang - Partout", partout: true), Type(2, "Ottofest", day: 27, kind: TicketKind.Other)],
            (1, 1),
            (2, 1),
            (2, 2),
            (3, 2)
        );
        (await db.Participants.SingleAsync(p => p.Id == 2, Ct)).IsAnnulled = true;
        (await db.Participants.SingleAsync(p => p.Id == 3, Ct)).IsAnnulled = true;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        Assert.Equal([1, 0], Value(await Types(database).GetAll()).OrderBy(t => t.Id).Select(t => t.SoldCount));
        Assert.Equal(1, Value(await Types(database).Get(1)).SoldCount);
        Assert.Equal(0, Value(await Types(database).Get(2)).SoldCount);
        var stats = Value(await Types(database).GetStats()).SelectMany(g => g.Types).ToDictionary(t => t.Id, t => t.Count);
        Assert.Equal(1, stats[1]);
        Assert.Equal(0, stats[2]);
        var update = new UpdateTicketTypeDto
        {
            Name = "Ottofest",
            Price = 100,
            Day = new DateOnly(2027, 3, 27),
            Kind = TicketKind.Other,
        };
        Assert.Equal(0, Value(await Types(database).Update(2, update)).SoldCount);

        Assert.IsType<ConflictObjectResult>(await Types(database).Delete(2));
    }

    [PostgresFact]
    public async Task Get_ShowsOneTypeOr404()
    {
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db, [Type(5, "Ottofest", kind: TicketKind.Other)], (1, 5));

        var type = Value(await Types(database).Get(5));

        Assert.Equal(
            new TicketTypeDto(
                5,
                "Ottofest",
                75,
                new DateOnly(2027, 3, 24),
                TicketKind.Other,
                false,
                TicketAgeGroup.All,
                false,
                false,
                false,
                true,
                1
            ),
            type
        );
        Assert.IsType<NotFoundObjectResult>((await Types(database).Get(6)).Result);
    }

    [PostgresFact]
    public async Task Create_StoresTheFields()
    {
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;

        var result = await Types(database).Create(ValidCreate());

        var created = Assert.IsType<TicketTypeDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);
        var stored = await db.TicketTypes.SingleAsync(Ct);
        Assert.Equal(stored.Id, created.Id);
        Assert.Equal("Indgang - Partout", stored.Name);
        Assert.Equal(300, stored.Price);
        Assert.Equal(new DateOnly(2027, 3, 24), stored.Day);
        Assert.Equal(TicketKind.Entrance, stored.Kind);
        Assert.True(stored.IsAllConvention);
        Assert.Equal(0, created.SoldCount);
    }

    public static TheoryData<CreateTicketTypeDto, bool> Inputs =>
        new()
        {
            { ValidCreate(), true },
            // The previous system: empty($post->type), which is also true for "0"
            { ValidCreate() with { Name = null }, false },
            { ValidCreate() with { Name = "" }, false },
            { ValidCreate() with { Name = "0" }, false },
            { ValidCreate() with { Name = " " }, true },
            // indgang.type is varchar(64)
            { ValidCreate() with { Name = new string('x', 64) }, true },
            { ValidCreate() with { Name = new string('x', 65) }, false },
            // The previous system create: ctype_digit, whole kroner of 0 or more
            { ValidCreate() with { Price = 0 }, true },
            { ValidCreate() with { Price = -1 }, false },
            { ValidCreate() with { Price = null }, false },
            // The previous system turned an empty start into 1970-01-01 (fixed 2026-11-24)
            { DayTicket() with { Day = null }, false },
            // The day is one of the convention's days (agreed 2026-11-25)
            { DayTicket() with { Day = new DateOnly(2027, 3, 29) }, true },
            { DayTicket() with { Day = new DateOnly(2027, 3, 23) }, false },
            { DayTicket() with { Day = new DateOnly(2027, 3, 30) }, false },
            // A partout type needs no day; it gets the convention's first day (agreed 2026-11-25)
            { ValidCreate() with { Day = null }, true },
            { ValidCreate() with { Day = new DateOnly(2027, 3, 30) }, true },
            { ValidCreate() with { Kind = null }, false },
            { ValidCreate() with { Kind = (TicketKind)99 }, false },
            // The signup's kinds and age groups (agreed 2026-12-06)
            { ValidCreate() with { Kind = TicketKind.BankFee }, true },
            { ValidCreate() with { AgeGroup = TicketAgeGroup.Child }, true },
            { ValidCreate() with { AgeGroup = null }, true },
            { ValidCreate() with { AgeGroup = (TicketAgeGroup)99 }, false },
        };

    [Theory]
    [MemberData(nameof(Inputs))]
    public void Validate_PinsTheFormRules(CreateTicketTypeDto dto, bool isValid)
    {
        var (valid, error) = TicketCatalogOperations.Validate(dto, Convention.Start, Convention.End);

        Assert.Equal(isValid, valid);
        Assert.Equal(isValid, error.Length == 0);
    }

    [Fact]
    public void Validate_LetsATypeKeepADayOutsideTheConvention_AndChecksNoDayWithoutTheDates()
    {
        var february = DayTicket() with { Day = new DateOnly(2027, 2, 3) };

        // A type that already has the day may keep it, but not move to another day outside the convention
        Assert.True(TicketCatalogOperations.Validate(february, Convention.Start, Convention.End, new DateOnly(2027, 2, 3)).IsValid);
        Assert.False(TicketCatalogOperations.Validate(february, Convention.Start, Convention.End, new DateOnly(2027, 3, 24)).IsValid);
        // Without the convention's dates in the configuration the day can't be checked
        Assert.True(TicketCatalogOperations.Validate(february, null, null).IsValid);
        Assert.True(
            TicketCatalogOperations.Validate(february, Convention.Start, null).IsValid
        );
    }

    [Fact]
    public void DayToStore_GivesAPartoutTypeTheConventionsFirstDay()
    {
        var partout = ValidCreate() with { Day = new DateOnly(2027, 3, 27) };

        Assert.Equal(new DateOnly(2027, 3, 24), TicketCatalogOperations.DayToStore(partout, Convention.Start));
        Assert.Equal(
            new DateOnly(2027, 3, 24),
            TicketCatalogOperations.DayToStore(partout, Convention.Start, new DateOnly(2027, 3, 26))
        );
        // A type for one day keeps the day it was given
        Assert.Equal(new DateOnly(2027, 3, 25), TicketCatalogOperations.DayToStore(DayTicket(), Convention.Start));

        // Without the first day in the configuration, a partout type keeps its day, or takes the one sent, and needs one
        var noDates = new ConventionOptions();
        Assert.Equal(
            new DateOnly(2027, 3, 26),
            TicketCatalogOperations.DayToStore(partout, noDates.Start, new DateOnly(2027, 3, 26))
        );
        Assert.Equal(new DateOnly(2027, 3, 27), TicketCatalogOperations.DayToStore(partout, noDates.Start));
        Assert.False(TicketCatalogOperations.Validate(partout with { Day = null }, noDates.Start, noDates.End).IsValid);
        Assert.True(
            TicketCatalogOperations.Validate(partout with { Day = null }, noDates.Start, noDates.End, new DateOnly(2027, 3, 26)).IsValid
        );
    }

    [Fact]
    public void DayToStore_GivesAnAleaMembershipTheConventionsFirstDay()
    {
        // An Alea membership isn't for a day either (agreed 2026-11-25), partout or not
        var membership = DayTicket() with { Name = "Alea medlemskab", Kind = TicketKind.AleaMembership, Day = null };

        Assert.False(TicketCatalogOperations.HasOwnDay(TicketKind.AleaMembership, false));
        Assert.True(TicketCatalogOperations.HasOwnDay(TicketKind.Other, false));
        Assert.False(TicketCatalogOperations.HasOwnDay(TicketKind.Other, true));
        Assert.Equal(new DateOnly(2027, 3, 24), TicketCatalogOperations.DayToStore(membership, Convention.Start));
        Assert.Equal(
            new DateOnly(2027, 3, 24),
            TicketCatalogOperations.DayToStore(membership with { Day = new DateOnly(2027, 3, 30) }, Convention.Start)
        );
        Assert.True(TicketCatalogOperations.Validate(membership, Convention.Start, Convention.End).IsValid);
        Assert.True(
            TicketCatalogOperations.Validate(membership with { Day = new DateOnly(2027, 3, 30) }, Convention.Start, Convention.End).IsValid
        );
    }

    [PostgresFact]
    public async Task CreateAndUpdate_StoreTheConventionsFirstDayForAPartoutType()
    {
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db, [Type(1, "Overnatning - Partout", day: 27, kind: TicketKind.Sleeping, partout: true)]);

        var created = Assert.IsType<TicketTypeDto>(
            Assert
                .IsType<CreatedAtActionResult>((await Types(database).Create(ValidCreate() with { Day = null })).Result)
                .Value
        );
        var updated = Value(
            await Types(database)
                .Update(
                    1,
                    new UpdateTicketTypeDto
                    {
                        Name = "Overnatning - Partout",
                        Price = 200,
                        Kind = TicketKind.Sleeping,
                        IsAllConvention = true,
                    }
                )
        );

        Assert.Equal(new DateOnly(2027, 3, 24), created.Day);
        Assert.Equal(new DateOnly(2027, 3, 24), updated.Day);
    }

    [PostgresFact]
    public async Task Update_ChecksThePriceLikeCreate()
    {
        // The previous system's edit form stored any price ("abc" or empty became 0); it is checked like create (fixed 2026-11-24)
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db, [Type(1, "Indgang - Enkelt")]);
        var update = new UpdateTicketTypeDto
        {
            Name = "Dagsbillet",
            Price = -5,
            Day = new DateOnly(2027, 3, 26),
            Kind = TicketKind.Entrance,
        };

        Assert.IsType<BadRequestObjectResult>((await Types(database).Update(1, update)).Result);
        Assert.Equal(75, (await db.TicketTypes.SingleAsync(Ct)).Price);

        var updated = Value(await Types(database).Update(1, update with { Price = 80 }));
        Assert.Equal(
            new TicketTypeDto(
                1,
                "Dagsbillet",
                80,
                new DateOnly(2027, 3, 26),
                TicketKind.Entrance,
                false,
                TicketAgeGroup.All,
                false,
                false,
                false,
                true,
                0
            ),
            updated
        );
        Assert.IsType<NotFoundObjectResult>((await Types(database).Update(2, update with { Price = 80 })).Result);
    }

    [PostgresFact]
    public async Task Update_KeepsADayOutsideTheConvention_ButDoesntMoveToOne()
    {
        // The previous system's own Billetgebyr was for a day in February, before the convention
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        var fee = Type(1, "Billetgebyr", kind: TicketKind.Other);
        fee.Day = new DateOnly(2027, 2, 3);
        await SeedAsync(db, [fee]);
        var update = new UpdateTicketTypeDto
        {
            Name = "Billetgebyr",
            Price = 15,
            Day = new DateOnly(2027, 2, 3),
            Kind = TicketKind.Other,
        };

        Assert.Equal(15, Value(await Types(database).Update(1, update)).Price);
        Assert.IsType<BadRequestObjectResult>(
            (await Types(database).Update(1, update with { Day = new DateOnly(2027, 3, 30) })).Result
        );
        Assert.Equal(new DateOnly(2027, 2, 3), (await db.TicketTypes.SingleAsync(Ct)).Day);
    }

    [PostgresFact]
    public async Task CreateAndUpdate_StoreTheSignupFields()
    {
        // The fields that replace the previous system's words in the name for the signup (agreed 2026-12-06): "Indgang - Partout -
        // Arrangør - Alea" for a young organizer who is an Alea member, not offered in the signup
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        var dto = ValidCreate() with
        {
            AgeGroup = TicketAgeGroup.Young,
            IsForAleaMembers = true,
            IsForOrganizers = true,
            IsOfferedInSignup = false,
        };

        var created = Assert.IsType<TicketTypeDto>(
            Assert.IsType<CreatedAtActionResult>((await Types(database).Create(dto)).Result).Value
        );
        db.ChangeTracker.Clear();

        var stored = await db.TicketTypes.SingleAsync(Ct);
        Assert.Equal(TicketAgeGroup.Young, stored.AgeGroup);
        Assert.True(stored.IsForAleaMembers);
        Assert.True(stored.IsForOrganizers);
        Assert.False(stored.IsFastaFamily);
        Assert.False(stored.IsOfferedInSignup);
        Assert.Equal(
            (TicketAgeGroup.Young, true, true, false),
            (created.AgeGroup, created.IsForAleaMembers, created.IsForOrganizers, created.IsOfferedInSignup)
        );

        var update = new UpdateTicketTypeDto
        {
            Name = "Overnatning - FastaFamily",
            Price = 250,
            Kind = TicketKind.Sleeping,
            IsAllConvention = true,
            AgeGroup = TicketAgeGroup.Child,
            IsFastaFamily = true,
        };
        var updated = Value(await Types(database).Update(stored.Id, update));

        Assert.Equal(TicketAgeGroup.Child, updated.AgeGroup);
        Assert.False(updated.IsForAleaMembers);
        Assert.False(updated.IsForOrganizers);
        Assert.True(updated.IsFastaFamily);
        Assert.True(updated.IsOfferedInSignup);
    }

    public static TheoryData<TicketKind, bool, bool> KindsAndTheirSignupFields =>
        new()
        {
            // kind, keeps the age group and the Alea/organizer ticks, keeps FastaFamily
            { TicketKind.Entrance, true, false },
            { TicketKind.Sleeping, true, true },
            { TicketKind.AleaMembership, false, false },
            { TicketKind.Other, false, false },
            { TicketKind.Junior, false, false },
            { TicketKind.JuniorReserve, false, false },
            { TicketKind.Parent, false, false },
            { TicketKind.Mattress, false, false },
            { TicketKind.TicketFee, false, false },
            { TicketKind.Bus, false, false },
            { TicketKind.Party, false, false },
            { TicketKind.RichUncle, false, false },
            { TicketKind.SecretUncle, false, false },
            { TicketKind.BankFee, false, false },
        };

    [Theory]
    [MemberData(nameof(KindsAndTheirSignupFields))]
    public void Apply_KeepsTheSignupFieldsOnlyForTheKindsThatUseThem(
        TicketKind kind,
        bool keepsAudience,
        bool keepsFastaFamily
    )
    {
        // The form hides the fields for the other kinds, so a type changed to another kind keeps no hidden ticks
        var type = new TicketType();
        var dto = ValidCreate() with
        {
            Kind = kind,
            AgeGroup = TicketAgeGroup.Adult,
            IsForAleaMembers = true,
            IsForOrganizers = true,
            IsFastaFamily = true,
            IsOfferedInSignup = false,
        };

        TicketCatalogOperations.Apply(type, dto, new DateOnly(2027, 3, 24));

        Assert.Equal(keepsAudience ? TicketAgeGroup.Adult : TicketAgeGroup.All, type.AgeGroup);
        Assert.Equal(keepsAudience, type.IsForAleaMembers);
        Assert.Equal(keepsAudience, type.IsForOrganizers);
        Assert.Equal(keepsFastaFamily, type.IsFastaFamily);
        // Every kind can be left out of the signup
        Assert.False(type.IsOfferedInSignup);
        Assert.Equal(keepsAudience, TicketKinds.HasAudience(kind));
    }

    [Fact]
    public void TheSignupFieldsDefaultToEveryoneAndOffered()
    {
        // An existing client or a request without the fields: for everyone, offered in the signup
        var dto = System.Text.Json.JsonSerializer.Deserialize<CreateTicketTypeDto>(
            """{"name":"Indgang - Partout","price":300,"kind":"Entrance","isAllConvention":true}""",
            System.Text.Json.JsonSerializerOptions.Web
        )!;
        var type = new TicketType();

        TicketCatalogOperations.Apply(type, dto, new DateOnly(2027, 3, 24));

        Assert.Equal(TicketAgeGroup.All, type.AgeGroup);
        Assert.False(type.IsForAleaMembers || type.IsForOrganizers || type.IsFastaFamily);
        Assert.True(type.IsOfferedInSignup);
        Assert.True(new TicketType().IsOfferedInSignup);
    }

    [Fact]
    public void TheModelSendsAnUntickedOfferedInSignup()
    {
        // The column defaults to true for the existing rows. With false as EF's sentinel, EF would leave an unticked
        // "Kan vælges i tilmeldingen" out of the insert and PostgreSQL would store true.
        using var db = new TicketsDbContext(new DbContextOptionsBuilder<TicketsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var property = db.Model.FindEntityType(typeof(TicketType))!.FindProperty(nameof(TicketType.IsOfferedInSignup))!;

        Assert.Equal(true, property.GetDefaultValue());
        Assert.Equal(true, property.Sentinel);
    }

    [PostgresFact]
    public async Task Delete_RefusesATypeThatParticipantsHave()
    {
        // The previous system's foreign key from deltagere_indgang refused it with an error page; it is refused with a reason
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db, [Type(1, "Indgang - Partout"), Type(2, "Ottofest")], (1, 1));

        var refused = Assert.IsType<ConflictObjectResult>(await Types(database).Delete(1));
        Assert.Contains("inUse", refused.Value!.ToString());
        Assert.IsType<OkObjectResult>(await Types(database).Delete(2));
        Assert.IsType<NotFoundObjectResult>(await Types(database).Delete(2));

        Assert.Equal([1], db.TicketTypes.Select(t => t.Id));
    }

    [Fact]
    public void ToStats_GroupsByName_AndListsEveryKind()
    {
        // EntranceModel::getEntryStats groups the types by name, in the order the names first appear
        var types = new List<TicketType>
        {
            Type(1, "Indgang - Partout", partout: true),
            Type(2, "Indgang - Enkelt", day: 25),
            Type(3, "Overnatning - Enkelt", day: 25, kind: TicketKind.Sleeping),
            Type(4, "Indgang - Enkelt", day: 24),
            Type(6, "Alea medlemskab", kind: TicketKind.AleaMembership),
            Type(7, "Ottofest", day: 27, kind: TicketKind.Other),
        };
        var counts = new Dictionary<int, int>
        {
            [1] = 10,
            [2] = 7,
            [4] = 3,
            [6] = 5,
        };

        var stats = TicketCatalogOperations.ToStats(types, counts);

        Assert.Equal(
            ["Indgang - Partout", "Indgang - Enkelt", "Overnatning - Enkelt", "Alea medlemskab", "Ottofest"],
            stats.Select(g => g.Name)
        );
        Assert.Equal(
            [new TicketStatsTypeDto(1, new DateOnly(2027, 3, 24), TicketKind.Entrance, true, 10)],
            stats[0].Types
        );
        Assert.True(stats[0].IsAllConvention);
        Assert.Equal(
            [
                new TicketStatsTypeDto(2, new DateOnly(2027, 3, 25), TicketKind.Entrance, false, 7),
                new TicketStatsTypeDto(4, new DateOnly(2027, 3, 24), TicketKind.Entrance, false, 3),
            ],
            stats[1].Types
        );
        Assert.Equal(TicketKind.Sleeping, stats[2].Kind);
        Assert.Equal(0, Assert.Single(stats[2].Types).Count);
        Assert.Equal(TicketKind.AleaMembership, stats[3].Kind);
        Assert.Equal(5, Assert.Single(stats[3].Types).Count);
        Assert.Equal(TicketKind.Other, stats[4].Kind);
    }

    [Fact]
    public void ToStats_ListsEveryTypeWithTheSameNameAndDay()
    {
        // The previous system keyed the types by name and start, so a later type with the same name and start hid the earlier one
        // and its count. Every partout type has the same day now, so they would hide each other (fixed 2026-11-25).
        var types = new List<TicketType>
        {
            Type(1, "Partout", partout: true),
            Type(2, "Partout", partout: true),
            Type(3, "Indgang - Enkelt", day: 25),
            Type(4, "Indgang - Enkelt", day: 25),
        };
        var counts = new Dictionary<int, int>
        {
            [1] = 3,
            [2] = 4,
            [3] = 1,
            [4] = 2,
        };

        var stats = TicketCatalogOperations.ToStats(types, counts);

        Assert.Equal([1, 2], stats[0].Types.Select(t => t.Id));
        Assert.Equal([3, 4], stats[0].Types.Select(t => t.Count));
        Assert.Equal([3, 4], stats[1].Types.Select(t => t.Id));
        Assert.Equal([1, 2], stats[1].Types.Select(t => t.Count));
    }

    [Fact]
    public void ToStats_TakesTheHeadingsKindFromTheFirstType()
    {
        var types = new List<TicketType>
        {
            Type(3, "Campingvogn", kind: TicketKind.Sleeping, partout: true),
            Type(5, "Campingvogn", kind: TicketKind.Other, day: 25),
        };

        var group = Assert.Single(TicketCatalogOperations.ToStats(types, new Dictionary<int, int>()));

        Assert.Equal(TicketKind.Sleeping, group.Kind);
        Assert.True(group.IsAllConvention);
        Assert.Equal(2, group.Types.Count);
    }

    [Fact]
    public async Task ParticipantTickets_ListsTheTicketsAndEveryType_InIdOrder()
    {
        using var db = CreateDbContext();
        await SeedAsync(
            db,
            [
                Type(3, "Ottofest", kind: TicketKind.Other),
                Type(1, "Indgang - Partout", partout: true),
                Type(2, "Indgang - Enkelt"),
            ],
            (1, 3),
            (1, 1),
            (2, 2)
        );

        var page = Value(await Tickets(db).Get(1));

        Assert.Equal(1, page.ParticipantId);
        Assert.Equal([1, 3], page.Tickets.Select(t => t.Id));
        Assert.Equal([1, 2, 3], page.TicketTypes.Select(t => t.Id));
        Assert.Equal(
            new TicketTypeOptionDto(1, "Indgang - Partout", new DateOnly(2027, 3, 24), TicketKind.Entrance, true),
            page.Tickets[0]
        );
        Assert.IsType<NotFoundObjectResult>((await Tickets(db).Get(9)).Result);
    }

    [Fact]
    public async Task ParticipantTickets_UpdateReplacesTheTickets()
    {
        // The previous system handleEntranceUpdate deletes the participant's tickets and inserts the posted ones. An id that isn't
        // a ticket type is skipped, as in the previous system; a type posted twice is kept once (the previous system crashed, fixed 2026-11-24).
        using var db = CreateDbContext();
        await SeedAsync(
            db,
            [Type(1, "Indgang - Partout"), Type(2, "Indgang - Enkelt"), Type(3, "Ottofest")],
            (1, 1),
            (1, 2),
            (2, 1)
        );

        var result = await Tickets(db).Update(1, new UpdateParticipantTicketsDto([3, 2, 3, 99]));

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(
            [2, 3],
            db.ParticipantTickets.Where(t => t.ParticipantId == 1).Select(t => t.TicketTypeId).Order()
        );
        Assert.Equal([1], db.ParticipantTickets.Where(t => t.ParticipantId == 2).Select(t => t.TicketTypeId));

        db.ChangeTracker.Clear();
        Assert.IsType<NoContentResult>(await Tickets(db).Update(1, new UpdateParticipantTicketsDto(null)));
        Assert.Empty(db.ParticipantTickets.Where(t => t.ParticipantId == 1));
        Assert.IsType<NotFoundObjectResult>(await Tickets(db).Update(9, new UpdateParticipantTicketsDto([1])));
    }

    private Task<HttpClient> ClientAsync(string? privilege) =>
        new TestHelper(factory).CreateClientAsync(privilege);

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized)]
    [InlineData("participant_edit", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("entrance_participant_edit", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("entrance_view", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("entrance_edit", HttpStatusCode.OK, HttpStatusCode.Created)]
    public async Task TicketTypes_EntranceViewMayLook_EntranceEditMayChange(
        string? privilege,
        HttpStatusCode look,
        HttpStatusCode create
    )
    {
        using var client = await ClientAsync(privilege);

        Assert.Equal(look, (await client.GetAsync("/api/ticket-types", Ct)).StatusCode);
        Assert.Equal(look, (await client.GetAsync("/api/ticket-types/stats", Ct)).StatusCode);
        Assert.Equal(create, (await client.PostAsJsonAsync("/api/ticket-types", ValidCreate(), Ct)).StatusCode);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("participant_edit", HttpStatusCode.Forbidden)]
    [InlineData("entrance_edit", HttpStatusCode.Forbidden)]
    [InlineData("entrance_participant_edit", HttpStatusCode.NotFound)]
    public async Task ParticipantTickets_NeedEntranceParticipantEdit(string? privilege, HttpStatusCode expected)
    {
        // An unknown participant: 404 once the user may change tickets at all
        using var client = await ClientAsync(privilege);

        Assert.Equal(expected, (await client.GetAsync("/api/participants/987654/tickets", Ct)).StatusCode);
        Assert.Equal(
            expected,
            (
                await client.PutAsJsonAsync("/api/participants/987654/tickets", new UpdateParticipantTicketsDto([]), Ct)
            ).StatusCode
        );
    }
}
