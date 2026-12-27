using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class WebTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public async Task GetHealth_ReturnsSuccessStatusCode()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = factory.CreateClient();
        var response = await client.GetAsync("/health", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task TestHostsDoNotShareMutableData()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var first = new TestWebApplicationFactory();
        await using var second = new TestWebApplicationFactory();
        using var firstScope = first.Services.CreateScope();
        using var secondScope = second.Services.CreateScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<FastasysDbContext>();

        const string roomName = "Fixture isolation test";
        firstDb.Rooms.Add(new Room { Name = roomName });
        await firstDb.SaveChangesAsync(ct);

        Assert.True(await firstDb.Rooms.AnyAsync(room => room.Name == roomName, ct));
        Assert.False(await secondDb.Rooms.AnyAsync(room => room.Name == roomName, ct));
    }
}
