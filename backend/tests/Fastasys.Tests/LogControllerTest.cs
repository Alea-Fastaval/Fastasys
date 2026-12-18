using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fastasys.Tests;

public class LogControllerTest(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestHelper helper = new(factory);

    private static FastasysDbContext MemoryDb() =>
        new(new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static ILogger CreateTestingLogger(FastasysDbContext db) => new LoggingPersistenceLogger(db);

    [Fact]
    public async Task EmptyDatabaseIsEmpty()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        Assert.Empty(await logController.GetLogs(1, 100, "", 0));
    }

    [Fact]
    public async Task LoggingIncreasesTheCount()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        Assert.Empty(await logController.GetLogs(1, 100, "", 0));
        logger.LogCritical("The critical log");
        Assert.NotEmpty(await logController.GetLogs(1, 100, "", 0));
    }

    [Fact]
    public async Task GetLogsFindsLog()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        Assert.Equal([], await logController.GetLogs(1, 100, "", 0));
        logger.LogCritical("The critical log");
        logger.LogTrace("The critical log");
        Assert.NotEmpty(await logController.GetLogs(1, 100, "", 0));
    }

    [Fact]
    public async Task GetLogsPagingFindsOnlyPage()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 60; i++)
        {
            logger.LogInformation(message: i.ToString());
        }
        var result = await logController.GetLogs(4, 10, "", 0);
        Assert.NotEqual([], result);
        Assert.Equal(10, result.Count);
        Assert.Equal(30, result.First().Id);
        Assert.Equal(21, result.Last().Id);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(1)]
    public async Task GetLogsTwoPagesExactlySplitInterval(int page)
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 60; i++)
        {
            logger.LogInformation(message: i.ToString());
        }
        var resultOne = await logController.GetLogs(page, 10, "", 0);
        var resultTwo = await logController.GetLogs(page + 1, 10, "", 0);
        Assert.Equal(resultOne.Last().Id, resultTwo.First().Id + 1);
    }

    [Fact]
    public async Task GetLogsNewestElement()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 60; i++)
        {
            logger.LogInformation(message: i.ToString());
        }
        var result = await logController.GetLogs(1, 25, "", 0);
        Assert.Equal(60, result.First().Id);
    }

    [Fact]
    public async Task GetLogsPageLargerThanRows()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 60; i++)
        {
            logger.LogInformation(message: i.ToString());
        }
        var result = await logController.GetLogs(1, 200, "", 0);
        Assert.Equal(60, result.Count);
    }

    [Fact]
    public async Task GetLogsFilters()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 30; i++)
        {
            logger.LogInformation("HI");
            logger.LogInformation("WOW");
            logger.LogInformation("HI JOHN");
        }
        var result = await logController.GetLogs(1, 20, "HI", 0);
        Assert.Equal(20, result.Count);
        result.ForEach(entry => Assert.Contains("HI", entry.Message));
    }

    [Fact]
    public async Task GetLogsFilterOnLogLevel()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 3; i++)
        {
            logger.LogTrace("TRACE");
            logger.LogDebug("DEBUG");
            logger.LogInformation("INFO");
            logger.LogWarning("WARN");
            logger.LogError("ERROR");
            logger.LogCritical("CRITICAL");
        }

        Assert.Equal(18, (await logController.GetLogs(1, 50, "", 0)).Count);
        Assert.Equal(15, (await logController.GetLogs(1, 50, "", 1)).Count);
        Assert.Equal(12, (await logController.GetLogs(1, 50, "", 2)).Count);
        Assert.Equal(9, (await logController.GetLogs(1, 50, "", 3)).Count);
        Assert.Equal(6, (await logController.GetLogs(1, 50, "", 4)).Count);
        Assert.Equal(3, (await logController.GetLogs(1, 50, "", 5)).Count);
    }

    [Fact]
    public async Task GetLogsFilterOnLogLevelSpecific()
    {
        await using var db = MemoryDb();
        var logger = CreateTestingLogger(db);
        var logController = new LogController(db);

        for (int i = 0; i < 30; i++)
        {
            logger.LogTrace("TRACE");
        }

        logger.LogError("ERROR");

        for (int i = 0; i < 30; i++)
        {
            logger.LogTrace("TRACE");
        }

        Assert.Equal(50, (await logController.GetLogs(1, 50, "", 0)).Count);
        Assert.Single(await logController.GetLogs(1, 50, "", 1));
        Assert.Single(await logController.GetLogs(1, 50, "", 2));
        Assert.Single(await logController.GetLogs(1, 50, "", 3));
        Assert.Single(await logController.GetLogs(1, 50, "", 4));
        Assert.Empty(await logController.GetLogs(1, 50, "", 5));
    }

    [Fact]
    public async Task GetLogsMissingPrivilegesFails()
    {
        var client = await helper.CreateClientWithPrivilegeAsync("something");

        var response = await client.GetAsync("/api/log", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetLogsPrivilegesWorks()
    {
        var client = await helper.CreateClientWithPrivilegeAsync("syslog_view");

        var response = await client.GetAsync("/api/log", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetLogsHttpReturnsEmpty()
    {
        var client = await helper.CreateClientWithPrivilegeAsync("syslog_view");

        var response = await client.GetAsync("/api/log", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("[]", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetLogsHttpReturnsContent()
    {
        var client = await helper.CreateClientWithPrivilegeAsync("syslog_view");

        var response = await client.GetAsync(
            "/api/log?page=1&pagesize=100&filter=&logLevel=0",
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.NotEqual("[]", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
