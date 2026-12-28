using Fastasys.ApiService.Modules.Rooms.Attributes;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Fastasys.Tests;

public class RoomAttributesTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    private const string DefinitionsUrl = "/api/room-attributes";
    private const string RoomsUrl = "/api/rooms";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly RoomFieldsDto Fields = new("A26", "Skolen", 16, "Rum til aktiviteter");

    [PostgresFact]
    public async Task SharedCatalogAndRoomAssignmentsRequireRoomPermissions()
    {
        using var anonymous = factory.CreateClient();
        using var denied = await anonymous.GetAsync(DefinitionsUrl, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var roomEditor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var definition = await AddDefinition(roomEditor, "Tilladelsestest", "boolean");
        foreach (var entitlement in new[] { "room_view", "room_map_edit", "activity_edit" })
        {
            using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync(entitlement);
            using var get = await client.GetAsync(DefinitionsUrl, Ct);
            using var post = await client.PostAsJsonAsync(DefinitionsUrl, new SaveRoomAttributeDefinitionDto("Kopi", "boolean"), Ct);
            using var put = await client.PutAsJsonAsync($"{DefinitionsUrl}/{definition.Id}", new SaveRoomAttributeDefinitionDto("Ny", "boolean"), Ct);
            using var delete = await client.DeleteAsync($"{DefinitionsUrl}/{definition.Id}", Ct);
            Assert.Equal(entitlement == "activity_edit" ? HttpStatusCode.Forbidden : HttpStatusCode.OK, get.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        }
    }

    [PostgresFact]
    public async Task CatalogValidatesNamesTypesAndPreventsChangingOrDeletingUsedDefinitions()
    {
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var definition = await AddDefinition(editor, " Projektor test ", "boolean");
        Assert.Equal("Projektor test", definition.Name);
        using var duplicate = await editor.PostAsJsonAsync(DefinitionsUrl, new SaveRoomAttributeDefinitionDto("projektor test", "text"), Ct);
        await AssertCode(duplicate, HttpStatusCode.Conflict, "attribute_name_exists");
        using var invalid = await editor.PostAsJsonAsync(DefinitionsUrl, new SaveRoomAttributeDefinitionDto("Projektortype", "float"), Ct);
        await AssertCode(invalid, HttpStatusCode.BadRequest, "invalid_attribute_definition");

        var room = await SaveRoom(editor, HttpMethod.Post, RoomsUrl, Fields with { Attributes = [Value(definition, true)] });
        var url = $"{DefinitionsUrl}/{definition.Id}";
        using var rename = await editor.PutAsJsonAsync(url, new SaveRoomAttributeDefinitionDto("Projektor HDMI", "boolean"), Ct);
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        using var changeType = await editor.PutAsJsonAsync(url, new SaveRoomAttributeDefinitionDto("Projektor HDMI", "text"), Ct);
        await AssertCode(changeType, HttpStatusCode.Conflict, "attribute_in_use");
        using var delete = await editor.DeleteAsync(url, Ct);
        await AssertCode(delete, HttpStatusCode.Conflict, "attribute_in_use");

        var updated = await SaveRoom(editor, HttpMethod.Put, $"{RoomsUrl}/{room.Id}", Fields with { Attributes = [] });
        Assert.Empty(updated.Attributes);
        using var nowChangeType = await editor.PutAsJsonAsync(url, new SaveRoomAttributeDefinitionDto("Projektor HDMI", "text"), Ct);
        Assert.Equal(HttpStatusCode.OK, nowChangeType.StatusCode);
        using var nowDelete = await editor.DeleteAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NoContent, nowDelete.StatusCode);
    }

    [PostgresFact]
    public async Task TypedValuesPersistAndUnknownDuplicateOrIncorrectValuesCannotPartiallySave()
    {
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        using var reader = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_view");
        var projector = await AddDefinition(editor, "Har projektor", "boolean");
        var chairs = await AddDefinition(editor, "Stole", "integer");
        var note = await AddDefinition(editor, "Adgang", "text");
        var room = await SaveRoom(editor, HttpMethod.Post, RoomsUrl, Fields with
        {
            Attributes = [Value(projector, false), Value(chairs, 0), Value(note, "  Hent nøgle i Info  ")],
        });

        var url = $"{RoomsUrl}/{room.Id}";
        await AssertSavedRoom();
        using var legacyUpdate = await editor.PutAsJsonAsync(url, new { Fields.Name, Fields.Location, Fields.Capacity, Fields.Description }, Ct);
        Assert.Equal(HttpStatusCode.OK, legacyUpdate.StatusCode);
        Assert.Equal(3, (await legacyUpdate.Content.ReadFromJsonAsync<RoomDto>(Ct))!.Attributes.Count);
        foreach (var invalid in new RoomAttributeAssignmentDto?[][]
        {
            [new(999_999, JsonSerializer.SerializeToElement("Ukendt"))],
            [Value(projector, true), Value(projector, false)],
            [Value(projector, "false")],
            [Value(chairs, -1)],
            [Value(chairs, 1.5)],
            [Value(note, new string('x', 241))],
            [Value(note, " ")],
            [null],
        })
        {
            using var response = await editor.PutAsJsonAsync(url, Fields with { Name = "Do not persist", Attributes = invalid }, Ct);
            await AssertCode(response, HttpStatusCode.BadRequest, "invalid_room_attributes");
            await AssertSavedRoom();
        }

        var edited = await SaveRoom(editor, HttpMethod.Put, url, Fields with { Attributes = [Value(projector, true), Value(chairs, 18)] });
        Assert.Equal(2, edited.Attributes.Count);
        Assert.True(edited.Attributes.Single(v => v.DefinitionId == projector.Id).Value.GetBoolean());
        Assert.Equal(18, edited.Attributes.Single(v => v.DefinitionId == chairs.Id).Value.GetInt32());

        using var deletedRoom = await editor.DeleteAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deletedRoom.StatusCode);
        using var deletedDefinition = await editor.DeleteAsync($"{DefinitionsUrl}/{projector.Id}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deletedDefinition.StatusCode);

        async Task AssertSavedRoom()
        {
            var rooms = await reader.GetFromJsonAsync<RoomDto[]>(RoomsUrl, Ct);
            var saved = Assert.Single(rooms!, r => r.Id == room.Id);
            Assert.Equal(Fields.Name, saved.Name);
            Assert.Equal(3, saved.Attributes.Count);
            Assert.False(saved.Attributes.Single(v => v.DefinitionId == projector.Id).Value.GetBoolean());
            Assert.Equal(0, saved.Attributes.Single(v => v.DefinitionId == chairs.Id).Value.GetInt32());
            Assert.Equal("Hent nøgle i Info", saved.Attributes.Single(v => v.DefinitionId == note.Id).Value.GetString());
        }
    }

    [PostgresFact]
    public async Task DropdownOptionsKeepIdentityThroughRenamesAndCannotRemoveUsedOptions()
    {
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var first = new RoomAttributeOptionDto(Guid.NewGuid(), "Stillezone");
        var second = new RoomAttributeOptionDto(Guid.NewGuid(), "Fri tale");
        var input = new SaveRoomAttributeDefinitionDto("Støjtype", "dropdown", [first, second]);

        using var create = await editor.PostAsJsonAsync(DefinitionsUrl, input, Ct);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var definition = (await create.Content.ReadFromJsonAsync<RoomAttributeDefinitionDto>(Ct))!;
        Assert.Equal(new[] { first, second }, definition.Options);
        var room = await SaveRoom(editor, HttpMethod.Post, RoomsUrl, Fields with { Attributes = [Value(definition, first.Id)] });
        Assert.Equal(first.Id, Assert.Single(room.Attributes).Value.GetGuid());

        var url = $"{DefinitionsUrl}/{definition.Id}";
        using var duplicate = await editor.PutAsJsonAsync(url, input with { Options = [first, first with { Label = "Nu med andet navn" }] }, Ct);
        await AssertCode(duplicate, HttpStatusCode.BadRequest, "invalid_attribute_definition");
        using var assignedOptionRemoval = await editor.PutAsJsonAsync(url, input with { Options = [second] }, Ct);
        await AssertCode(assignedOptionRemoval, HttpStatusCode.Conflict, "attribute_in_use");

        var renamedOption = first with { Label = "Meget stille" };
        using var rename = await editor.PutAsJsonAsync(url, input with { Options = [renamedOption] }, Ct);
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal(renamedOption, Assert.Single((await rename.Content.ReadFromJsonAsync<RoomAttributeDefinitionDto>(Ct))!.Options));
        using var stale = await editor.PutAsJsonAsync($"{RoomsUrl}/{room.Id}", Fields with { Attributes = [Value(definition, second.Id)] }, Ct);
        await AssertCode(stale, HttpStatusCode.BadRequest, "invalid_room_attributes");

        var rooms = await editor.GetFromJsonAsync<RoomDto[]>(RoomsUrl, Ct);
        Assert.Equal(first.Id, Assert.Single(Assert.Single(rooms!, candidate => candidate.Id == room.Id).Attributes).Value.GetGuid());
    }

    [PostgresFact]
    public async Task LongTextAndSleepingCapacityAreValidatedAndOldUpdatesPreserveThem()
    {
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var longNote = await AddDefinition(editor, "Langt om lokalet", "longText");
        var text = new string('x', 350) + "\nAnden linje";
        var room = await SaveRoom(editor, HttpMethod.Post, RoomsUrl,
            Fields with { AllowsSleeping = true, SleepingCapacity = 8, Attributes = [Value(longNote, text)] });
        Assert.True(room.AllowsSleeping);
        Assert.Equal(8, room.SleepingCapacity);
        Assert.Equal(text, Assert.Single(room.Attributes).Value.GetString());

        var url = $"{RoomsUrl}/{room.Id}";
        using var legacy = await editor.PutAsJsonAsync(url, new { Fields.Name, Fields.Location, Fields.Capacity, Fields.Description }, Ct);
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        var fromLegacy = (await legacy.Content.ReadFromJsonAsync<RoomDto>(Ct))!;
        Assert.True(fromLegacy.AllowsSleeping);
        Assert.Equal(8, fromLegacy.SleepingCapacity);
        Assert.Equal(text, Assert.Single(fromLegacy.Attributes).Value.GetString());

        using var invalid = await editor.PutAsJsonAsync(url, Fields with { AllowsSleeping = true, SleepingCapacity = -1 }, Ct);
        await AssertCode(invalid, HttpStatusCode.BadRequest, "invalid_sleeping_capacity");
        var excessCapacity = Fields with { AllowsSleeping = true, SleepingCapacity = 10000 };
        using var rejectedCreate = await editor.PostAsJsonAsync(RoomsUrl, excessCapacity, Ct);
        await AssertCode(rejectedCreate, HttpStatusCode.BadRequest, "invalid_sleeping_capacity");
        using var rejectedUpdate = await editor.PutAsJsonAsync(url, excessCapacity, Ct);
        await AssertCode(rejectedUpdate, HttpStatusCode.BadRequest, "invalid_sleeping_capacity");
        var stored = Assert.Single((await editor.GetFromJsonAsync<RoomDto[]>(RoomsUrl, Ct))!, item => item.Id == room.Id);
        Assert.Equal(8, stored.SleepingCapacity);

        using var missing = await editor.PostAsJsonAsync(RoomsUrl, Fields with { AllowsSleeping = true }, Ct);
        await AssertCode(missing, HttpStatusCode.BadRequest, "invalid_sleeping_capacity");
        using var overlong = await editor.PutAsJsonAsync(url, Fields with { Attributes = [Value(longNote, new string('x', 4001))] }, Ct);
        await AssertCode(overlong, HttpStatusCode.BadRequest, "invalid_room_attributes");

        var switchedOff = await SaveRoom(editor, HttpMethod.Put, url, Fields with { AllowsSleeping = false, SleepingCapacity = 8 });
        Assert.False(switchedOff.AllowsSleeping);
        Assert.Null(switchedOff.SleepingCapacity);
        Assert.Equal(text, Assert.Single(switchedOff.Attributes).Value.GetString());
    }

    [PostgresFact]
    public async Task MigrationPreservesLegacyRoomsAndEnforcesDefinitionAndRoomRelationships()
    {
        await using var testDb = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        await migrator.MigrateAsync("20261215190000_AddVenueRoomMaps", Ct);
        await db.Database.ExecuteSqlRawAsync("""INSERT INTO "Rooms" ("Name", "Location", "Capacity", "Description") VALUES ('Et gammelt lokale', 'Skolen', 28, '')""", Ct);
        await db.Database.MigrateAsync(Ct);

        var room = await db.Rooms.Include(item => item.Attributes).SingleAsync(Ct);
        Assert.Empty(room.Attributes);
        Assert.False(room.AllowsSleeping);
        Assert.Null(room.SleepingCapacity);
        room.AllowsSleeping = true;
        room.SleepingCapacity = 10;
        var definition = new RoomAttributeDefinition { Name = "Stole", NameKey = "STOLE", Type = "integer" };
        db.RoomAttributeDefinitions.Add(definition);
        await db.SaveChangesAsync(Ct);
        room.Attributes.Add(new RoomAttributeValue { DefinitionId = definition.Id, IntegerValue = 28 });
        await db.SaveChangesAsync(Ct);

        await using (var independent = new FastasysDbContext(testDb.Options))
        {
            var stored = await independent.RoomAttributeValues.AsNoTracking().SingleAsync(Ct);
            Assert.Equal(28, stored.IntegerValue);
            var assignedDefinition = await independent.RoomAttributeDefinitions.SingleAsync(Ct);
            independent.RoomAttributeDefinitions.Remove(assignedDefinition);
            await Assert.ThrowsAsync<DbUpdateException>(() => independent.SaveChangesAsync(Ct));
        }

        await using (var independent = new FastasysDbContext(testDb.Options))
        {
            var legacyRoom = await independent.Rooms.SingleAsync(Ct);
            independent.Rooms.Remove(legacyRoom);
            await independent.SaveChangesAsync(Ct);
            Assert.Empty(await independent.RoomAttributeValues.ToArrayAsync(Ct));
            independent.RoomAttributeDefinitions.Remove(await independent.RoomAttributeDefinitions.SingleAsync(Ct));
            await independent.SaveChangesAsync(Ct);
        }
    }

    private static async Task AssertCode(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    private static RoomAttributeAssignmentDto Value<T>(RoomAttributeDefinitionDto definition, T value) =>
        new(definition.Id, JsonSerializer.SerializeToElement(value));

    private static async Task<RoomAttributeDefinitionDto> AddDefinition(HttpClient client, string name, string type)
    {
        using var response = await client.PostAsJsonAsync(DefinitionsUrl, new SaveRoomAttributeDefinitionDto(name, type), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RoomAttributeDefinitionDto>(Ct))!;
    }

    private static async Task<RoomDto> SaveRoom(HttpClient client, HttpMethod method, string url, RoomFieldsDto fields)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(fields) };
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RoomDto>(Ct))!;
    }
}
