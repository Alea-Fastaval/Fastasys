using Fastasys.Persistence;
using Fastasys.Modules.Boardgames.Contracts;
using Fastasys.Modules.Boardgames.Loans;
using Fastasys.Modules.Boardgames.Persistence;
using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Boardgames;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public sealed class BoardgameLoanPostgresTests
{
    [PostgresFact]
    public async Task OwnershipTransferPreservesExistingLoansAndMigrationTarget()
    {
        const string previous = "20261228124823_TransferAnnualCalendarOwnership";
        const string transfer = "20261228135022_TransferBoardgamesOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var legacy = new FastasysDbContext(database.Options);
        await legacy.GetService<IMigrator>().MigrateAsync(previous, ct);
        var participant = new Participant { FirstName = "Existing", LastName = "Borrower" };
        legacy.Participants.Add(participant);
        await legacy.SaveChangesAsync(ct);
        await using var module = new BoardgamesDbContext(database.BoardgamesOptions);
        var loan = new BoardgameLoan
        {
            Boardgame = new Boardgame { Title = "Existing game", IsPresent = false },
            ParticipantId = participant.Id,
        };
        module.BoardgameLoans.Add(loan);
        await module.SaveChangesAsync(ct);
        var table = await TableId();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => module.Database.MigrateAsync(ct));
        Assert.Empty(await module.Database.GetAppliedMigrationsAsync(ct));
        await legacy.GetService<IMigrator>().MigrateAsync(transfer, ct);
        await module.Database.MigrateAsync(ct);
        Assert.Single(await module.Database.GetAppliedMigrationsAsync(ct));
        Assert.False(legacy.Database.HasPendingModelChanges());
        Assert.False(module.Database.HasPendingModelChanges());
        var migration = legacy.GetService<IMigrationsAssembly>().CreateMigration(
            legacy.GetService<IMigrationsAssembly>().Migrations[transfer], legacy.Database.ProviderName!);
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        var target = legacy.GetService<IModelRuntimeInitializer>().Initialize(migration.TargetModel, designTime: true);
        Assert.Null(target.FindEntityType("Fastasys.ApiService.Data.Entities.Boardgame"));
        Assert.Null(target.FindEntityType("Fastasys.ApiService.Data.Entities.BoardgameLoan"));
        Assert.Null(target.FindEntityType("Fastasys.ApiService.Data.Entities.LoanItem"));
        Assert.NotNull(target.FindEntityType("Fastasys.ApiService.Data.Entities.Newsletter"));
        await AssertPreserved();

        await module.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.GetService<IMigrator>().MigrateAsync(previous, ct);
        await AssertPreserved();
        await legacy.GetService<IMigrator>().MigrateAsync(transfer, ct);
        await module.Database.MigrateAsync(ct);
        await module.Database.MigrateAsync(ct);
        await AssertPreserved();

        Task<long> TableId() => legacy.Database.SqlQueryRaw<long>(
            """SELECT '"BoardgameLoans"'::regclass::oid::bigint AS "Value" """).SingleAsync(ct);

        async Task AssertPreserved()
        {
            Assert.Equal(table, await TableId());
            var stored = await module.BoardgameLoans.AsNoTracking().Include(l => l.Boardgame).SingleAsync(ct);
            Assert.Equal(loan.Id, stored.Id);
            Assert.Equal(participant.Id, stored.ParticipantId);
            Assert.Equal(loan.Boardgame.Title, stored.Boardgame.Title);
            Assert.Equal(loan.LoanedAt, stored.LoanedAt, TimeSpan.FromTicks(10));
            Assert.False(stored.Boardgame.IsPresent);
        }
    }

    [PostgresFact]
    public async Task RejectedCheckoutPreservesLoanAndReturnRetainsBorrowerHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        var game = new Boardgame { Title = "Synthetic loan test", Barcode = "BG-Test" };
        var participant = new Participant { FirstName = "Synthetic", LastName = "Borrower", Nickname = "", IsAnnulled = true };
        await using (var setup = new FastasysDbContext(database.Options))
        {
            setup.Add(participant);
            await setup.SaveChangesAsync(ct);
            await using var catalog = new BoardgamesDbContext(database.BoardgamesOptions);
            catalog.Boardgames.Add(game);
            await catalog.SaveChangesAsync(ct);
        }

        await using (var db = new BoardgamesDbContext(database.BoardgamesOptions))
        {
            await using var participants = new FastasysDbContext(database.Options);
            var controller = Controller(db, participants);
            Assert.IsType<NotFoundObjectResult>(await controller.Checkout(game.Id, new(-1), ct));
        }
        await using (var db = new BoardgamesDbContext(database.BoardgamesOptions))
        {
            Assert.True((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            Assert.False(await db.BoardgameLoans.AnyAsync(l => l.BoardgameId == game.Id, ct));
            // The preexisting checkout rule permits any existing participant, including annulled participants.
            await using var participants = new FastasysDbContext(database.Options);
            Assert.IsType<OkObjectResult>(await Controller(db, participants).Checkout(game.Id, new(participant.Id), ct));
        }

        int loanId;
        DateTime loanedAt;
        await using (var db = new BoardgamesDbContext(database.BoardgamesOptions))
        {
            var original = await db.BoardgameLoans.SingleAsync(l => l.BoardgameId == game.Id, ct);
            loanId = original.Id;
            loanedAt = original.LoanedAt;
            Assert.Equal(participant.Id, original.ParticipantId);
            Assert.Null(original.ReturnedAt);
            Assert.False((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            await using var participants = new FastasysDbContext(database.Options);
            Assert.IsType<BadRequestObjectResult>(await Controller(db, participants).Checkout(game.Id, new(participant.Id), ct));
        }
        await using (var db = new BoardgamesDbContext(database.BoardgamesOptions))
        {
            var retained = await db.BoardgameLoans.SingleAsync(l => l.BoardgameId == game.Id, ct);
            Assert.Equal(loanId, retained.Id);
            Assert.Equal(loanedAt, retained.LoanedAt);
            Assert.Null(retained.ReturnedAt);
            Assert.False((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            await using var participants = new FastasysDbContext(database.Options);
            Assert.IsType<OkObjectResult>(await Controller(db, participants).Return(game.Id, ct));
        }
        await using (var db = new BoardgamesDbContext(database.BoardgamesOptions))
        {
            var returned = await db.BoardgameLoans.SingleAsync(l => l.BoardgameId == game.Id, ct);
            Assert.Equal(loanId, returned.Id);
            Assert.Equal(loanedAt, returned.LoanedAt);
            Assert.NotNull(returned.ReturnedAt);
            Assert.True((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            await using var participants = new FastasysDbContext(database.Options);
            var controller = Controller(db, participants);
            var result = Assert.IsType<OkObjectResult>(await controller.GetLoans());
            var history = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var entry = Assert.Single(history.EnumerateArray(), l => l.GetProperty("id").GetInt32() == loanId);
            Assert.Equal(game.Title, entry.GetProperty("boardgameTitle").GetString());
            Assert.Equal(participant.Id, entry.GetProperty("participantId").GetInt32());
            Assert.Equal("Synthetic Borrower", entry.GetProperty("participantName").GetString());
            Assert.Equal(returned.ReturnedAt, entry.GetProperty("returnedAt").GetDateTime());
            // A repeated return is still accepted without overwriting the original history.
            var returnedAt = returned.ReturnedAt;
            Assert.IsType<OkObjectResult>(await controller.Return(game.Id, ct));
            await db.Entry(returned).ReloadAsync(ct);
            Assert.Equal(returnedAt, returned.ReturnedAt);
        }
    }

    [PostgresFact]
    public async Task AuthorizedLookupAndSimultaneousHttpCheckoutsHaveExactlyOneWinner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var root = new TestWebApplicationFactory();
        var historyQuery = new HistoryQueryCapture();
        await using var host = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<FastasysDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<FastasysDbContext>>();
            services.AddDbContext<FastasysDbContext>(options =>
                options.UseNpgsql(database.Options.Extensions.OfType<RelationalOptionsExtension>().Single().ConnectionString));
            services.RemoveAll<DbContextOptions<BoardgamesDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<BoardgamesDbContext>>();
            services.AddDbContext<BoardgamesDbContext>(options =>
            {
                ModuleDbContexts.ConfigurePostgres(options, database.ConnectionString, BoardgamesDbContext.HistoryTable);
                options.AddInterceptors(historyQuery);
            });
        }));
        var game = new Boardgame { Title = "Synthetic concurrent checkout", Barcode = "BG-Concurrent" };
        var first = new Participant { FirstName = "Synthetic", LastName = "McTest", Nickname = "Borrower Blue" };
        var second = new Participant { FirstName = "Synthetic", LastName = "Other", Nickname = "Borrower Red", IsAnnulled = true };
        await using (var setup = new FastasysDbContext(database.Options))
        {
            setup.AddRange(first, second);
            await AddStaffAsync(setup, "distributor", "boardgame_distribute_edit", ct);
            await AddStaffAsync(setup, "viewer", "boardgame_view", ct);
            await setup.SaveChangesAsync(ct);
            await using var catalog = new BoardgamesDbContext(database.BoardgamesOptions);
            catalog.Boardgames.Add(game);
            await catalog.SaveChangesAsync(ct);
        }

        using var distributor = await SignInAsync(host, "distributor");
        using var viewer = await SignInAsync(host, "viewer");
        using var guest = host.CreateClient();
        const string lookup = "/api/boardgames/borrowers";
        using var denied = await viewer.GetAsync(lookup + "?search=Borrower", ct);
        using var anonymous = await guest.GetAsync(lookup + "?search=Borrower", ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var keyword = await distributor.GetFromJsonAsync<JsonElement>(lookup + "?search=synthetic%20mctest", ct);
        var match = Assert.Single(keyword.EnumerateArray());
        Assert.Equal(first.Id, match.GetProperty("id").GetInt32());
        Assert.Equal(first.Nickname, match.GetProperty("name").GetString());
        Assert.Equal(2, match.EnumerateObject().Count());
        var byNumber = await distributor.GetFromJsonAsync<ParticipantIdentityMatch[]>(lookup + $"?search={second.Id}", ct);
        Assert.Equal(new ParticipantIdentityMatch(second.Id, second.Nickname), Assert.Single(byNumber!));
        Assert.Empty((await distributor.GetFromJsonAsync<ParticipantIdentityMatch[]>(lookup + "?search=s", ct))!);

        var checkout = $"/api/boardgames/{game.Id}/checkout";
        using var rejected = await distributor.PostAsJsonAsync(checkout, new CheckoutBoardgameDto(-1), ct);
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);

        // Hold the row until BOTH ordinary HTTP requests are waiting on the same game.
        await using var barrier = new FastasysDbContext(database.Options);
        await using var lockTransaction = await barrier.Database.BeginTransactionAsync(ct);
        await barrier.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "Boardgames" WHERE "Id" = {game.Id} FOR UPDATE""", ct);
        var requests = new[]
        {
            distributor.PostAsJsonAsync(checkout, new CheckoutBoardgameDto(first.Id), ct),
            distributor.PostAsJsonAsync(checkout, new CheckoutBoardgameDto(second.Id), ct),
        };
        try
        {
            await using var observer = new FastasysDbContext(database.Options);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (await observer.Database.SqlQueryRaw<int>(
                """SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE 'SELECT 1 FROM "Boardgames"%'"""
            ).SingleAsync(timeout.Token) < 2)
                await Task.Delay(20, timeout.Token);
        }
        finally
        {
            await lockTransaction.CommitAsync(CancellationToken.None);
        }

        var responses = await Task.WhenAll(requests);
        using var response1 = responses[0];
        using var response2 = responses[1];
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        Assert.Equal("Boardgame is currently on loan", (await loser.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("message").GetString());

        await using var read = new BoardgamesDbContext(database.BoardgamesOptions);
        Assert.False((await read.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
        var winner = await read.BoardgameLoans.SingleAsync(loan => loan.BoardgameId == game.Id, ct);
        Assert.Equal(response1.IsSuccessStatusCode ? first.Id : second.Id, winner.ParticipantId);
        using var returned = await distributor.PostAsJsonAsync($"/api/boardgames/{game.Id}/return", new { }, ct);
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        await read.Entry(winner).ReloadAsync(ct);
        Assert.NotNull(winner.ReturnedAt);

        const string historyUrl = "/api/boardgames/loans";
        using var deniedHistory = await viewer.GetAsync(historyUrl, ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedHistory.StatusCode);
        using var historyResponse = await distributor.GetAsync(historyUrl, ct);
        historyResponse.EnsureSuccessStatusCode();
        var entry = Assert.Single((await historyResponse.Content.ReadFromJsonAsync<JsonElement>(ct)).EnumerateArray());
        Assert.Equal(winner.Id, entry.GetProperty("id").GetInt32());
        Assert.Equal(game.Title, entry.GetProperty("boardgameTitle").GetString());
        Assert.Equal(
            winner.ParticipantId == first.Id ? first.Nickname : second.Nickname,
            entry.GetProperty("participantName").GetString()
        );
        Assert.Equal(winner.ReturnedAt, entry.GetProperty("returnedAt").GetDateTime());
        Assert.Equal(9, historyQuery.ColumnCount);
        Assert.DoesNotContain("AdminNote", historyQuery.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Email", historyQuery.Sql, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class HistoryQueryCapture : DbCommandInterceptor
    {
        public string Sql { get; private set; } = "";
        public int ColumnCount { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (
                command.CommandText.Contains("\"BoardgameLoans\"", StringComparison.Ordinal)
                && command.CommandText.Contains("ORDER BY", StringComparison.Ordinal)
            )
            {
                Sql = command.CommandText;
                ColumnCount = result.FieldCount;
            }
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }
    }

    private static async Task AddStaffAsync(FastasysDbContext db, string name, string key, CancellationToken ct)
    {
        var right = await db.Privileges.SingleAsync(p => p.Key == key, ct);
        var user = new User
        {
            Username = name,
            PasswordHash = TestHelper.TestPasswordHash,
            Email = name + "@example.invalid",
        };
        var role = new Role { Name = name };
        role.RolePrivileges.Add(new RolePrivilege { Privilege = right });
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> host, string name)
    {
        var client = host.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(name, TestHelper.TestPassword), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        return client;
    }

    private static BoardgamesController Controller(BoardgamesDbContext db, FastasysDbContext participants)
    {
        var eligibility = ParticipantModuleTestServices.Resolve<IParticipantEligibility>(participants);
        return new(new BoardgameOperations(db, ParticipantModuleTestServices.Resolve<IBoardgameBorrowers>(participants)), eligibility);
    }
}
