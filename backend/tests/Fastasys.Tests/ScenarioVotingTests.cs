using Fastasys.Modules.Voting.Persistence;
using Fastasys.Modules.Voting.Scenario;
using Fastasys.ApiService.Modules.Voting.Domain;
using Fastasys.ApiService.Modules.Voting.Scenario;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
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

    private static VotingSchedule VotingSession(ActivityType type = ActivityType.Scenario, bool isFuture = false) => new()
    {
        Activity = new VotingActivity { Type = type.ToString(), Title = "Skyggen", TitleEnglish = "The Shadow" },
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
        await using var db = new VotingDbContext(new DbContextOptionsBuilder<VotingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var scenario = VotingSession();
        var boardgame = VotingSession(ActivityType.BoardGame);
        var upcoming = VotingSession(isFuture: true);
        db.AddRange(scenario, boardgame, upcoming);
        await db.SaveChangesAsync(Ct);
        var controller = Controller(db);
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
        await using var db = new VotingDbContext(new DbContextOptionsBuilder<VotingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var scenario = VotingSession();
        db.AddRange(scenario, new VotingActivity { Type = ActivityType.Scenario.ToString(), Title = "Zero ballots" });
        db.ScenarioBallots.AddRange(
            new ScenarioBallot { CodeHash = "yes", Schedule = scenario, Choice = true, CastAt = Now },
            new ScenarioBallot { CodeHash = "no", Schedule = scenario, Choice = false, CastAt = Now },
            new ScenarioBallot { CodeHash = "uncast", Schedule = scenario }
        );
        await db.SaveChangesAsync(Ct);
        var context = new DefaultHttpContext();
        var controller = Controller(db);
        controller.ControllerContext = new ControllerContext { HttpContext = context };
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
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var scenario = Session();
        scenario.AdditionalBlocks.Add(new ScheduleBlock { StartTime = Now.UtcDateTime.AddMinutes(-30), EndTime = Now.UtcDateTime.AddHours(1) });
        db.Schedules.Add(scenario);
        await db.SaveChangesAsync(Ct);
        await using var voting = new VotingDbContext(database.VotingOptions);
        var code = ScenarioBallotCode.Generate();
        voting.ScenarioBallots.Add(new ScenarioBallot
        {
            ScheduleId = scenario.Id,
            CodeHash = ScenarioBallotCode.Hash(code)!,
            ExpiresAt = Now.AddDays(1),
        });
        await voting.SaveChangesAsync(Ct);
        // The primary block ended, but the additional play block still prevents inspection and redemption.
        var early = Controller(voting);
        Assert.IsType<NotFoundResult>(await early.Inspect(new(code), Ct));
        Assert.IsType<NotFoundResult>(await early.Cast(new(code, true), Ct));
        Assert.IsType<BadRequestResult>(await early.Cast(new("bad-code", true), Ct));
        Assert.Null((await voting.ScenarioBallots.AsNoTracking().SingleAsync(Ct)).CastAt);
        await using var first = new VotingDbContext(database.VotingOptions);
        await using var second = new VotingDbContext(database.VotingOptions);
        var results = await Task.WhenAll(
            Controller(first, Now.AddHours(2)).Cast(new(code, true), Ct),
            Controller(second, Now.AddHours(2)).Cast(new(code, false), Ct)
        );
        Assert.Single(results.OfType<NoContentResult>());
        Assert.Single(results.OfType<NotFoundResult>());
        var recorded = await voting.ScenarioBallots.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(Now.AddHours(2), recorded.CastAt);

        // Cancelled schedules remain part of the jury's recorded result.
        scenario.CancelledAt = Now.AddHours(3);
        await db.SaveChangesAsync(Ct);
        var jury = Controller(voting, Now.AddHours(3));
        jury.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", ScenarioVotingController.JudgePrivilege)], "test")),
            },
        };
        var juryResult = Assert.IsType<OkObjectResult>(await jury.Results(Ct));
        var row = Assert.Single(JsonSerializer.SerializeToElement(juryResult.Value).EnumerateArray(),
            item => item.GetProperty("Id").GetInt32() == scenario.ActivityId);
        Assert.Equal(1, row.GetProperty("Issued").GetInt32());
        Assert.Equal(recorded.Choice == true ? 1 : 0, row.GetProperty("Yes").GetInt32());
        Assert.Equal(recorded.Choice == false ? 1 : 0, row.GetProperty("No").GetInt32());
    }

    private static ScenarioVotingController Controller(VotingDbContext db, DateTimeOffset? now = null) =>
        new(new ScenarioVotingOperations(db, new Clock(now ?? Now), new ScenarioVotingFacts(db)));
}
