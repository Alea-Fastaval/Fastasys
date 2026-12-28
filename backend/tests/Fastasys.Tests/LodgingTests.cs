using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class LodgingTests : IAsyncLifetime
{
    // Each scenario owns its entire database, including audit entries and generated IDs.
    private readonly PostgresHttpFixture fixture = new();
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    public ValueTask InitializeAsync() => fixture.InitializeAsync();

    public ValueTask DisposeAsync() => fixture.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Wednesday = new(2027, 3, 24);
    private static readonly DateOnly Friday = new(2027, 3, 26);

    [PostgresFact]
    public async Task AssignmentsArePerNightAndBatchDoesNotSaveWhenAnyRoomIsFull()
    {
        var seed = await SeedAsync();
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("lodging_edit");
        using var viewer = await new TestHelper(factory).CreateClientWithPrivilegeAsync("lodging_view");
        using var denied = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_view");

        var initial = await ReadAsync(viewer);
        var person = Assert.Single(initial.Participants, item => item.Id == seed.People[0]);
        Assert.Equal([Wednesday, Friday], person.RequestedNights);
        Assert.Equal(["regular"], person.PreferredRoomTypes);
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/api/lodging", Ct)).StatusCode);

        var first = Assign(seed.People[0], Wednesday, seed.Room.Id);
        var second = Assign(seed.People[1], Wednesday, seed.Room.Id);
        var otherNight = Assign(seed.People[1], Friday, seed.Room.Id);
        using var cannotWrite = await SaveAsync(viewer, first);
        Assert.Equal(HttpStatusCode.Forbidden, cannotWrite.StatusCode);
        using var conflict = await SaveAsync(editor, first, second, otherNight);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("capacity_conflict", (await conflict.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Empty((await ReadAsync(viewer)).Assignments);

        using var saved = await SaveAsync(editor, first, otherNight);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var unrequested = await SaveAsync(editor, Assign(seed.People[0], Wednesday.AddDays(1), seed.Room.Id));
        Assert.Equal(HttpStatusCode.BadRequest, unrequested.StatusCode);
        using var move = await SaveAsync(editor, new LodgingAssignmentDto(seed.People[0], Wednesday, null, "pending"), second);
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        using var exclude = await SaveAsync(editor, new LodgingAssignmentDto(seed.People[1], Friday, null, "notStaying"));
        Assert.Equal(HttpStatusCode.OK, exclude.StatusCode);
        var current = await ReadAsync(viewer);
        Assert.Contains(current.Assignments, item => item.ParticipantId == seed.People[1] && item.Date == Friday &&
            item.RoomId == null && item.State == "notStaying");
    }

    [PostgresFact]
    public async Task NightlyAssignmentHistoryCanBeFilteredAndIgnoresNoOpsAndRejections()
    {
        var seed = await SeedAsync();
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync(["lodging_edit", "audit_log_view"]);
        var participantId = seed.People[0];
        var assigned = Assign(participantId, Wednesday, seed.Room.Id);
        // Keep a genuine audit entry for another participant: the target filter must
        // exclude it, in addition to the no-op and rejected change producing no entries.
        using var unrelated = await SaveAsync(editor, Assign(seed.People[1], Friday, seed.Room.Id));
        Assert.Equal(HttpStatusCode.OK, unrelated.StatusCode);

        using var created = await SaveAsync(editor, assigned);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var unchanged = await SaveAsync(editor, assigned);
        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        using var rejected = await SaveAsync(editor, assigned with { Date = Wednesday.AddDays(1) });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var cleared = await SaveAsync(editor, assigned with { RoomId = null, State = "pending" });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);

        // The global target filter also matches another entity with the same numeric id.
        // Scope this scenario to the uniquely authenticated editor, while retaining the participant-prefix filter.
        var identity = await editor.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        var actorId = identity.GetProperty("userId").GetString();
        var url = $"/api/log/audit?target={participantId}&actor={actorId}";
        var history = await editor.GetFromJsonAsync<LogPage<AuditLogRow>>(url, Ct);
        Assert.Equal(2, history!.Total);
        Assert.All(history.Items, row =>
        {
            Assert.Equal("lodgingAssignment", row.TargetType);
            Assert.Equal($"{participantId}/2027-03-24", row.TargetId);
        });
        Assert.Equal(["delete", "create"], history.Items.Select(row => row.Action));

        var filtered = await editor.GetFromJsonAsync<LogPage<AuditLogRow>>(url + "&action=create&pageSize=1", Ct);
        Assert.Equal(1, filtered!.Total);
        Assert.Equal("create", Assert.Single(filtered.Items).Action);
    }

    [PostgresFact]
    public async Task CapacityReductionIsConfirmedAndRepairsDoNotRemoveOtherAssignedPeople()
    {
        var seed = await SeedAsync();
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync(["lodging_edit", "room_edit"]);
        var first = Assign(seed.People[0], Wednesday, seed.Room.Id);
        var second = Assign(seed.People[1], Wednesday, seed.Room.Id);
        using var saved = await SaveAsync(editor, first);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var url = $"/api/rooms/{seed.Room.Id}";
        using var preview = await editor.GetAsync($"{url}/lodging-impact?sleepingCapacity=0", Ct);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(new LodgingConflict(seed.Room.Id, Wednesday, 0, 1, 1),
            Assert.Single((await preview.Content.ReadFromJsonAsync<LodgingConflict[]>(Ct))!));

        var update = new RoomFieldsDto(seed.Room.Name, seed.Room.Location, 1, "", AllowsSleeping: false);
        using var unconfirmed = await editor.PutAsJsonAsync(url, update, Ct);
        Assert.Equal(HttpStatusCode.Conflict, unconfirmed.StatusCode);
        using var confirmed = await editor.PutAsJsonAsync(url,
            update with { LodgingImpactToken = preview.Headers.GetValues("X-Lodging-Impact-Token").Single() }, Ct);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        using var deletion = await editor.DeleteAsync(url, Ct);
        Assert.Equal(HttpStatusCode.Conflict, deletion.StatusCode);
        Assert.Equal(first, Assert.Single((await ReadAsync(editor)).Assignments));
        var conflicts = await editor.GetFromJsonAsync<LodgingConflict[]>("/api/lodging/conflicts", Ct);
        Assert.Equal(1, Assert.Single(conflicts!).Over);

        using var invalidNew = await SaveAsync(editor, second);
        Assert.Equal(HttpStatusCode.BadRequest, invalidNew.StatusCode);
        using var repaired = await SaveAsync(editor, first with { RoomId = null, State = "pending" });
        Assert.Equal(HttpStatusCode.OK, repaired.StatusCode);
        Assert.Empty((await ReadAsync(editor)).Conflicts);
    }

    [PostgresFact]
    public async Task ZeroCapacityLeavesExistingAssignmentsAndAllowsIncrementalRepairs()
    {
        var seed = await SeedAsync(beds: 3);
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync(["lodging_edit", "room_edit"]);
        var occupied = seed.People[..3].Select(id => Assign(id, Wednesday, seed.Room.Id)).ToArray();
        using var saved = await SaveAsync(editor, occupied);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var url = $"/api/rooms/{seed.Room.Id}";
        using var preview = await editor.GetAsync($"{url}/lodging-impact?sleepingCapacity=0", Ct);
        var edit = new RoomFieldsDto(seed.Room.Name, seed.Room.Location, 3, "", AllowsSleeping: true, SleepingCapacity: 0,
            LodgingImpactToken: preview.Headers.GetValues("X-Lodging-Impact-Token").Single());
        using var shrunk = await editor.PutAsJsonAsync(url, edit, Ct);
        Assert.Equal(HttpStatusCode.OK, shrunk.StatusCode);
        var room = await shrunk.Content.ReadFromJsonAsync<RoomDto>(Ct);
        Assert.NotNull(room);
        Assert.True(room.AllowsSleeping);
        Assert.Equal(0, room.SleepingCapacity);

        foreach (var (assignment, remaining) in occupied.Zip(new[] { 2, 1, 0 }))
        {
            using var repaired = await SaveAsync(editor, assignment with { RoomId = null, State = "pending" });
            Assert.Equal(HttpStatusCode.OK, repaired.StatusCode);
            var view = (await repaired.Content.ReadFromJsonAsync<LodgingSnapshot>(Ct))!;
            Assert.Equal(remaining, view.Assignments.Length);
            if (remaining > 0)
                Assert.Equal(new LodgingConflict(seed.Room.Id, Wednesday, 0, remaining, remaining), Assert.Single(view.Conflicts));
            else
                Assert.Empty(view.Conflicts);
        }
    }

    [PostgresFact]
    public async Task GroupsMergeOnlyWithConfirmationAndRemainIndependentFromAllocations()
    {
        var seed = await SeedAsync();
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("lodging_edit");
        using var first = await editor.PostAsJsonAsync("/api/lodging/groups", new { participantIds = seed.People[..2] }, Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await editor.PostAsJsonAsync("/api/lodging/groups", new { participantIds = seed.People[2..] }, Ct);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        int[] pair = [seed.People[0], seed.People[2]];
        using var prompt = await editor.PostAsJsonAsync("/api/lodging/groups", new { participantIds = pair }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, prompt.StatusCode);
        using var merge = await editor.PostAsJsonAsync("/api/lodging/groups", new { participantIds = pair, allowMerge = true }, Ct);
        Assert.Equal(HttpStatusCode.OK, merge.StatusCode);
        var merged = await ReadAsync(editor);
        Assert.NotNull(Assert.Single(merged.Participants.Select(item => item.GroupId).Distinct()));
        Assert.Empty(merged.Assignments);
        using var unlink = await editor.DeleteAsync($"/api/lodging/groups/members/{seed.People[0]}", Ct);
        Assert.Equal(HttpStatusCode.OK, unlink.StatusCode);
        Assert.Null(Assert.Single((await ReadAsync(editor)).Participants, item => item.Id == seed.People[0]).GroupId);
    }

    [PostgresFact]
    public async Task DefaultsDoNotAssignSpecialRequestsOrMakePartialAllocations()
    {
        var seed = await SeedAsync(isDefault: true);
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("lodging_edit");
        using var result = await editor.PostAsync("/api/lodging/defaults", null, Ct);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var snapshot = await ReadAsync(editor);
        Assert.Collection(snapshot.Assignments,
            row => Assert.Equal(Assign(seed.People[0], Wednesday, seed.Room.Id), row),
            row => Assert.Equal(Assign(seed.People[0], Friday, seed.Room.Id), row));
    }

    [PostgresFact]
    public async Task StaffMayManuallyAssignOrdinaryHallWithoutChangingWishesButNotForUnder15s()
    {
        var seed = await SeedAsync(beds: 2);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var adult = await db.Participants.FindAsync([seed.People[0]], Ct);
            var child = await db.Participants.FindAsync([seed.People[1]], Ct);
            adult!.SleepingAreas = [SleepingArea.Sober];
            child!.SleepingAreas = [SleepingArea.Family];
            child.BirthDate = new DateOnly(2014, 1, 1);
            await db.SaveChangesAsync(Ct);
        }
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("lodging_edit");
        using var blocked = await SaveAsync(editor, Assign(seed.People[1], Wednesday, seed.Room.Id));
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        using var saved = await SaveAsync(editor, Assign(seed.People[0], Wednesday, seed.Room.Id));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var snapshot = await ReadAsync(editor);
        Assert.Equal(["sober"], Assert.Single(snapshot.Participants, person => person.Id == seed.People[0]).PreferredRoomTypes);
        Assert.Equal(Assign(seed.People[0], Wednesday, seed.Room.Id), Assert.Single(snapshot.Assignments));
    }

    private async Task<(Room Room, int[] People)> SeedAsync(bool isDefault = false, int beds = 1)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var room = new Room
        {
            Name = "Hall",
            Location = "Centre",
            Capacity = beds,
            AllowsSleeping = true,
            SleepingCapacity = beds,
            LodgingRoomType = "regular",
            IsDefaultLodgingRoom = isDefault,
        };
        var firstNight = new TicketType { Kind = TicketKind.Sleeping, Day = Wednesday, Name = "Wednesday night" };
        var lastNight = new TicketType { Kind = TicketKind.Sleeping, Day = Friday, Name = "Friday night" };
        var old = new TicketType { Kind = TicketKind.Sleeping, Day = Wednesday.AddYears(-1), Name = "Old stay", IsAllConvention = true };
        db.Rooms.Add(room);
        db.TicketTypes.AddRange(firstNight, lastNight, old);
        var people = Enumerable.Range(0, 4).Select(index => new Participant
        {
            FirstName = $"Guest {index}",
            LastName = "Test",
            BirthDate = new DateOnly(1990, 1, 1),
            SleepingAreas = index != 2 ? [SleepingArea.Regular] : [SleepingArea.Regular, SleepingArea.Sober],
        }).ToArray();
        db.Participants.AddRange(people);
        foreach (var person in people)
        {
            db.ParticipantTickets.Add(new ParticipantTicket { Participant = person, TicketType = firstNight });
            db.ParticipantTickets.Add(new ParticipantTicket { Participant = person, TicketType = lastNight });
        }
        db.ParticipantTickets.Add(new ParticipantTicket { Participant = people[0], TicketType = old });
        await db.SaveChangesAsync(Ct);
        return (room, people.Select(person => person.Id).ToArray());
    }

    private static LodgingAssignmentDto Assign(int participant, DateOnly night, int room) => new(participant, night, room, "assigned");
    private static async Task<LodgingSnapshot> ReadAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<LodgingSnapshot>("/api/lodging", Ct))!;
    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, params LodgingAssignmentDto[] changes) =>
        client.PutAsJsonAsync("/api/lodging/assignments", new { changes }, Ct);
}
