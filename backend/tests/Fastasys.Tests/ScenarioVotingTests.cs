using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class ScenarioVotingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2027, 3, 25, 16, 0, 0, TimeSpan.Zero);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static Schedule Session(ActivityType type = ActivityType.Scenario, bool isFuture = false) => new()
    {
        Activity = new Activity { Type = type, Title = "Skyggen", TitleEnglish = "The Shadow" },
        StartTime = Now.UtcDateTime.AddHours(-2),
        EndTime = Now.UtcDateTime.AddHours(isFuture ? 1 : -1),
    };

    [Fact]
    public void NormalizesCodesAndDoesNotAcceptMalformedOnes()
    {
        var code = ScenarioBallotCode.Generate();
        Assert.Equal(19, code.Length);
        Assert.Equal(64, ScenarioBallotCode.Hash(code)!.Length);
        Assert.Equal(ScenarioBallotCode.Hash(code), ScenarioBallotCode.Hash(code.ToLowerInvariant().Replace("-", "")));
        Assert.Null(ScenarioBallotCode.Hash("bad-code"));
        Assert.Null(ScenarioBallotCode.Hash(new string('A', 41)));
    }

    [Fact]
    public async Task OnlyScenarioCodesCanBeIssuedAndAPlayableCodeIsNotStoredInPlaintext()
    {
        await using var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var scenario = Session();
        var boardgame = Session(ActivityType.BoardGame);
        var upcoming = Session(isFuture: true);
        db.AddRange(scenario, boardgame, upcoming);
        await db.SaveChangesAsync(Ct);
        var controller = new ScenarioVotingController(db, new Clock(Now));
        Assert.IsType<NotFoundResult>(await controller.Issue(new(boardgame.Id, 1, Now.AddDays(1)), Ct));
        Assert.IsType<BadRequestObjectResult>(await controller.Issue(new(scenario.Id, 201, Now.AddDays(1)), Ct));

        var response = Assert.IsType<OkObjectResult>(await controller.Issue(new(scenario.Id, 1, Now.AddDays(1)), Ct));
        var code = JsonSerializer.SerializeToElement(response.Value).GetProperty("codes")[0].GetString()!;
        Assert.Equal(ScenarioBallotCode.Hash(code), (await db.ScenarioBallots.SingleAsync(Ct)).CodeHash);
        Assert.IsType<OkObjectResult>(await controller.Inspect(new(code), Ct));
        var unavailable = Assert.IsType<OkObjectResult>(await controller.Issue(new(upcoming.Id, 1, Now.AddDays(1)), Ct));
        var earlyCode = JsonSerializer.SerializeToElement(unavailable.Value).GetProperty("codes")[0].GetString()!;
        Assert.IsType<NotFoundResult>(await controller.Inspect(new(earlyCode), Ct));
    }

    [Fact]
    public async Task OnlyTheJuryCanSeeResultsWithZeroBallotsAndNegativeVotesSeparate()
    {
        await using var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var scenario = Session();
        db.AddRange(scenario, new Activity { Type = ActivityType.Scenario, Title = "Zero ballots" });
        db.ScenarioBallots.AddRange(
            new ScenarioBallot { CodeHash = "yes", Schedule = scenario, Choice = true, CastAt = Now },
            new ScenarioBallot { CodeHash = "no", Schedule = scenario, Choice = false, CastAt = Now },
            new ScenarioBallot { CodeHash = "uncast", Schedule = scenario }
        );
        await db.SaveChangesAsync(Ct);
        var context = new DefaultHttpContext();
        var controller = new ScenarioVotingController(db, new Clock(Now))
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };
        Assert.IsType<ForbidResult>(await controller.Results(Ct));
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", ScenarioVotingController.JudgePrivilege)], "test"));
        var result = Assert.IsType<OkObjectResult>(await controller.Results(Ct));
        var rows = JsonSerializer.SerializeToElement(result.Value);
        Assert.Equal(2, rows.GetArrayLength());
        Assert.Equal(3, rows[0].GetProperty("Issued").GetInt32());
        Assert.Equal(1, rows[0].GetProperty("Yes").GetInt32());
        Assert.Equal(1, rows[0].GetProperty("No").GetInt32());
        Assert.Equal(0, rows[1].GetProperty("Issued").GetInt32());
        Assert.DoesNotContain("CodeHash", rows.ToString());
    }

    [PostgresFact]
    public async Task ConcurrentRedemptionCanOnlyRecordOneChoice()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var scenario = Session();
        var code = ScenarioBallotCode.Generate();
        db.ScenarioBallots.Add(new ScenarioBallot
        {
            Schedule = scenario,
            CodeHash = ScenarioBallotCode.Hash(code)!,
            ExpiresAt = Now.AddDays(1),
        });
        await db.SaveChangesAsync(Ct);
        await using var first = new FastasysDbContext(database.Options);
        await using var second = new FastasysDbContext(database.Options);
        var results = await Task.WhenAll(
            new ScenarioVotingController(first, new Clock(Now)).Cast(new(code, true), Ct),
            new ScenarioVotingController(second, new Clock(Now)).Cast(new(code, false), Ct)
        );
        Assert.Single(results.OfType<NoContentResult>());
        Assert.Single(results.OfType<NotFoundResult>());
        Assert.NotNull((await db.ScenarioBallots.AsNoTracking().SingleAsync(Ct)).CastAt);
    }
}
