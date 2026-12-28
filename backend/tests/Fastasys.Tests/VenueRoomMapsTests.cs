using Fastasys.ApiService.Modules.Rooms.Maps;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class VenueRoomMapsTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    private const string Path = "/api/room-maps";
    private const string VenueId = "mariagerfjord-2026";
    private const string Venue = $"{Path}/{VenueId}";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="
    );

    [PostgresFact]
    public async Task ReplacingImageRetainsSavedPinsAndOnlyMapEditorsCanWrite()
    {
        var ct = TestContext.Current.CancellationToken;
        var test = new TestHelper(factory);
        using var guest = factory.CreateClient();
        using var viewer = await test.CreateClientWithPrivilegeAsync("room_view");
        using var roomEditor = await test.CreateClientWithPrivilegeAsync("room_edit");
        using var mapEditor = await test.CreateClientWithPrivilegeAsync("room_map_edit");
        using var unrelated = await test.CreateClientWithPrivilegeAsync("participant_view");
        var roomId = await AddRoom();
        var originalDraft = new UpdateVenueMapMarkers(null, [new VenueMapMarker("B34", 0.53m, 0.22m), new VenueMapMarker($"room:{roomId}", 0.3m, 0.4m)]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(Path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelated.GetAsync(Path, ct)).StatusCode);
        var original = await Current(viewer);
        Assert.Null(original.Version);
        Assert.False(original.HasCustomImage);
        Assert.False(original.HasCustomMarkers);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{Venue}/image", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"{Venue}/markers", originalDraft, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await roomEditor.PutAsJsonAsync($"{Venue}/markers", originalDraft, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(roomEditor, null, Png)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(mapEditor, null, TestImages.Gif(1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(mapEditor, null, TestImages.Png(1, 1))).StatusCode);

        var firstUpload = await Result(await Upload(mapEditor, null, Png));
        Assert.False(firstUpload.HasCustomMarkers);
        Assert.True(firstUpload.HasCustomImage);
        Assert.NotNull(firstUpload.ImageVersion);

        var unavailable = new UpdateVenueMapMarkers(firstUpload.Version, [new VenueMapMarker("room:999999", 0.3m, 0.4m)]);
        Assert.Equal(HttpStatusCode.BadRequest, (await mapEditor.PutAsJsonAsync($"{Venue}/markers", unavailable, ct)).StatusCode);
        var outOfBounds = new UpdateVenueMapMarkers(firstUpload.Version, [new VenueMapMarker("B34", 1.1m, 0.4m)]);
        Assert.Equal(HttpStatusCode.BadRequest, (await mapEditor.PutAsJsonAsync($"{Venue}/markers", outOfBounds, ct)).StatusCode);

        var saved = await Result(await mapEditor.PutAsJsonAsync($"{Venue}/markers", originalDraft with { Version = firstUpload.Version }, ct));
        Assert.True(saved.HasCustomMarkers);
        Assert.Equal(originalDraft.Markers, saved.Markers);
        Assert.Equal(firstUpload.ImageVersion, saved.ImageVersion);
        Assert.NotEqual(firstUpload.Version, saved.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await Upload(mapEditor, firstUpload.Version, Png)).StatusCode);

        var replaced = await Result(await Upload(mapEditor, saved.Version, Png));
        Assert.True(replaced.HasCustomImage);
        Assert.True(replaced.HasCustomMarkers);
        Assert.Equal(saved.Markers, replaced.Markers);
        Assert.NotEqual(saved.ImageVersion, replaced.ImageVersion);
        Assert.Equal(HttpStatusCode.Conflict, (await mapEditor.PutAsJsonAsync($"{Venue}/markers", originalDraft with { Version = saved.Version }, ct)).StatusCode);
        var read = await Current(roomEditor);
        Assert.Equal(replaced.Version, read.Version);
        Assert.Equal(saved.Markers, read.Markers);
        var file = await viewer.GetAsync($"{Venue}/image", ct);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("image/png", file.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await file.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync($"{Venue}/image", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelated.GetAsync($"{Venue}/image", ct)).StatusCode);

        async Task<int> AddRoom()
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var room = new Room { Name = "Testlokale", Location = "Mariagerfjord Gymnasium", Capacity = 1 };
            db.Add(room);
            await db.SaveChangesAsync(ct);
            return room.Id;
        }

        async Task<VenueRoomMapDto> Current(HttpClient client)
        {
            var moves = await client.GetFromJsonAsync<VenueRoomMapDto[]>(Path, ct);
            Assert.NotNull(moves);
            Assert.Equal(2, moves.Length);
            return Assert.Single(moves, item => item.Id == VenueId);
        }

        async Task<VenueRoomMapDto> Result(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<VenueRoomMapDto>(ct))!;
        }

        async Task<HttpResponseMessage> Upload(HttpClient client, Guid? version, byte[] bytes)
        {
            using var body = new MultipartFormDataContent();
            if (version is Guid value) body.Add(new StringContent(value.ToString()), "version");
            body.Add(new ByteArrayContent(bytes), "image", "venue.png");
            return await client.PutAsync($"{Venue}/image", body, ct);
        }
    }
}
