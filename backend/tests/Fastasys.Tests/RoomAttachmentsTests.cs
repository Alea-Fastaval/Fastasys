using Fastasys.ApiService.Modules.Rooms.Attachments;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class RoomAttachmentsTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="
    );

    [PostgresFact]
    public async Task AttachmentsArePrivateToRoomViewersAndWritesRequireRoomEdit()
    {
        var ct = TestContext.Current.CancellationToken;
        var test = new TestHelper(factory);
        var roomId = await AddRoom(ct);
        var otherRoomId = await AddRoom(ct);
        var path = AttachmentsPath(roomId);
        using var guest = factory.CreateClient();
        using var viewer = await test.CreateClientWithPrivilegeAsync("room_view");
        using var editor = await test.CreateClientWithPrivilegeAsync("room_edit");
        using var mapEditor = await test.CreateClientWithPrivilegeAsync("room_map_edit");
        using var unrelated = await test.CreateClientWithPrivilegeAsync("participant_view");

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelated.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(AttachmentsPath(int.MaxValue), ct)).StatusCode);
        Assert.Empty((await viewer.GetFromJsonAsync<RoomAttachmentDto[]>(path, ct))!);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendFile(viewer, HttpMethod.Post, path, "lokale.png", Png, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendFile(mapEditor, HttpMethod.Post, path, "lokale.png", Png, ct)).StatusCode);

        using var added = await SendFile(editor, HttpMethod.Post, path, "lokale.png", Png, ct, "text/html");
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var attachment = (await added.Content.ReadFromJsonAsync<RoomAttachmentDto>(ct))!;
        Assert.NotEqual(Guid.Empty, attachment.Id);
        Assert.Equal("image/png", attachment.ContentType);
        Assert.Equal("lokale.png", attachment.FileName);
        Assert.Equal(Png.Length, attachment.Size);
        var itemPath = $"{path}/{attachment.Id}";
        var contentPath = $"{itemPath}/content";

        using var list = await viewer.GetAsync(path, ct);
        Assert.True(list.Headers.CacheControl?.Private);
        Assert.True(list.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain("bytes", await list.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
        AssertAttachmentEqual(attachment, Assert.Single((await list.Content.ReadFromJsonAsync<RoomAttachmentDto[]>(ct))!));

        using var downloaded = await viewer.GetAsync(contentPath, ct);
        Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
        Assert.Equal("image/png", downloaded.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", downloaded.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(downloaded.Headers.CacheControl?.Private);
        Assert.True(downloaded.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", Assert.Single(downloaded.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(Png, await downloaded.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal(HttpStatusCode.OK, (await mapEditor.GetAsync(contentPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(contentPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelated.GetAsync(contentPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendFile(viewer, HttpMethod.Put, itemPath, "lokale.png", Png, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync(itemPath, ct)).StatusCode);

        var wrongItem = $"{AttachmentsPath(otherRoomId)}/{attachment.Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{wrongItem}/content", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendFile(editor, HttpMethod.Put, wrongItem, "lokale.png", Png, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.DeleteAsync(wrongItem, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await editor.DeleteAsync(itemPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(contentPath, ct)).StatusCode);
        Assert.Empty((await viewer.GetFromJsonAsync<RoomAttachmentDto[]>(path, ct))!);
    }

    [PostgresFact]
    public async Task RejectedReplacementRetainsOriginalAndAcceptedReplacementKeepsId()
    {
        var ct = TestContext.Current.CancellationToken;
        var test = new TestHelper(factory);
        var path = AttachmentsPath(await AddRoom(ct));
        using var editor = await test.CreateClientWithPrivilegeAsync("room_edit");
        using var added = await SendFile(editor, HttpMethod.Post, path, "original.png", Png, ct);
        var original = (await added.Content.ReadFromJsonAsync<RoomAttachmentDto>(ct))!;
        var itemPath = $"{path}/{original.Id}";
        var contentPath = $"{itemPath}/content";

        Assert.Equal(HttpStatusCode.BadRequest, (await SendFile(editor, HttpMethod.Put, itemPath, "forkert.png",
            "<html>ikke et foto</html>"u8.ToArray(), ct, "image/png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendFile(editor, HttpMethod.Put, itemPath, "forkert.svg",
            "<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendFile(editor, HttpMethod.Put, itemPath, "for-stor.png",
            new byte[8 * 1024 * 1024 + 1], ct)).StatusCode);
        AssertAttachmentEqual(original, Assert.Single((await editor.GetFromJsonAsync<RoomAttachmentDto[]>(path, ct))!));
        Assert.Equal(Png, await editor.GetByteArrayAsync(contentPath, ct));

        var note = "Praktiske oplysninger: hæv skærmen."u8.ToArray();
        using var replaced = await SendFile(editor, HttpMethod.Put, itemPath, "Notat.txt", note, ct);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var replacement = (await replaced.Content.ReadFromJsonAsync<RoomAttachmentDto>(ct))!;
        Assert.Equal(original.Id, replacement.Id);
        Assert.Equal("Notat.txt", replacement.FileName);
        Assert.Equal("text/plain", replacement.ContentType);
        Assert.Equal(note.Length, replacement.Size);
        using var downloaded = await editor.GetAsync(contentPath, ct);
        Assert.Equal("text/plain", downloaded.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", downloaded.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", downloaded.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(note, await downloaded.Content.ReadAsByteArrayAsync(ct));
    }

    [PostgresFact]
    public async Task DocumentsRequireAcceptedFileExtensionsAndContent()
    {
        var ct = TestContext.Current.CancellationToken;
        var test = new TestHelper(factory);
        using var editor = await test.CreateClientWithPrivilegeAsync("room_edit");
        var path = AttachmentsPath(await AddRoom(ct));

        Assert.Equal(HttpStatusCode.BadRequest, (await SendFile(editor, HttpMethod.Post, path, "forkert.txt",
            [0xC0, 0x80], ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendFile(editor, HttpMethod.Post, path, "forkert.pdf",
            "%PDF-1.7\nIkke afsluttet"u8.ToArray(), ct)).StatusCode);

        var pdf = "%PDF-1.7\n% synthetic test document\nstartxref\n0\n%%EOF\n"u8.ToArray();
        using var result = await SendFile(editor, HttpMethod.Post, path, "oversigt.pdf", pdf, ct);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        var metadata = (await result.Content.ReadFromJsonAsync<RoomAttachmentDto>(ct))!;
        Assert.Equal("application/pdf", metadata.ContentType);
        Assert.NotNull(result.Headers.Location);
        using var downloaded = await editor.GetAsync(result.Headers.Location, ct);
        Assert.Equal("attachment", downloaded.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(pdf, await downloaded.Content.ReadAsByteArrayAsync(ct));
    }

    private async Task<int> AddRoom(CancellationToken ct)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var room = new Room { Name = "Testlokale", Location = "Mariagerfjord Gymnasium", Capacity = 1 };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(ct);
        return room.Id;
    }

    private static string AttachmentsPath(int roomId) => $"/api/rooms/{roomId}/attachments";

    private static async Task<HttpResponseMessage> SendFile(HttpClient client, HttpMethod method, string path,
        string name, byte[] bytes, CancellationToken ct, string contentType = "application/octet-stream")
    {
        using var request = new HttpRequestMessage(method, path);
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(content, "file", name);
        request.Content = form;
        return await client.SendAsync(request, ct);
    }
    private static void AssertAttachmentEqual(RoomAttachmentDto expected, RoomAttachmentDto actual)
    {
        // PostgreSQL timestamps are represented to microsecond precision, unlike DateTimeOffset ticks.
        Assert.InRange(Math.Abs((expected.UpdatedAt - actual.UpdatedAt).Ticks), 0, 9);
        Assert.Equal(expected with { UpdatedAt = actual.UpdatedAt }, actual);
    }
}
