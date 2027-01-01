using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.ApiService.Modules.Activities.Runs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Security;

/// <summary>Activity rights are additive and restricted to a stable activity kind. Existing global rights remain explicit.</summary>
public sealed class ActivityAccess
{
    private static readonly ActivityType[] ScopedTypes = [ActivityType.Scenario, ActivityType.Quest, ActivityType.BoardGame, ActivityType.Junior];
    private static readonly ActivityType[] AllTypes = Enum.GetValues<ActivityType>();
    private const string ItemKey = "fastasys.activity-access";
    public static string Key(ActivityType kind, bool manage) => $"activity_{kind.ToString().ToLowerInvariant()}_{(manage ? "manage" : "view")}";
    public static bool IsActivityKey(string key) => key is "activity_view" or "activity_edit" or TeamPlacementAccess.Privilege
        || ScopedTypes.Any(kind => key == Key(kind, false) || key == Key(kind, true));

    public static IEnumerable<(string Name, string Key)> ScopedPrivileges => ScopedTypes.SelectMany(kind => new[]
    {
        ($"View {Label(kind)} activities", Key(kind, false)), ($"Manage {Label(kind)} activities", Key(kind, true))
    });
    private static string Label(ActivityType kind) => kind == ActivityType.Quest ? "FastaQuest" : kind.ToString();

    public ActivityType[] ViewTypes { get; }
    public ActivityType[] ManageTypes { get; }
    public bool GlobalView { get; }
    public bool GlobalManage { get; }
    public bool Teams { get; }
    public bool Roster { get; }
    public bool CanEditParticipants { get; }

    internal ActivityAccess(bool admin, IEnumerable<string> grants)
    {
        var keys = grants.ToHashSet(StringComparer.Ordinal);
        Teams = admin || keys.Contains(TeamPlacementAccess.Privilege);
        GlobalManage = admin || keys.Contains("activity_edit");
        GlobalView = GlobalManage || Teams || keys.Contains("activity_view");
        ManageTypes = GlobalManage ? AllTypes : ScopedTypes.Where(kind => keys.Contains(Key(kind, true))).ToArray();
        ViewTypes = GlobalView ? AllTypes : ScopedTypes.Where(kind => keys.Contains(Key(kind, false)) || ManageTypes.Contains(kind)).ToArray();
        // Unlike the existing explicitly global ActivityView, an activity-kind grant does not grant participant access.
        CanEditParticipants = admin || keys.Contains("participant_edit");
        Roster = GlobalView || keys.Contains("participant_view") || CanEditParticipants;
    }

    public static ActivityAccess? Current(HttpContext? context) => context?.Items[ItemKey] as ActivityAccess;
    internal static void Set(HttpContext context, ActivityAccess access) => context.Items[ItemKey] = access;

    internal static async Task<ActivityAccess> ReadAsync(FastasysDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return new(false, []);
        var staff = await db.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive)
            .Select(u => new
            {
                Admin = u.UserRoles.Any(ur => ur.Role.Name == "Admin"),
                Grants = u.UserRoles.SelectMany(ur => ur.Role.RolePrivileges).Select(rp => rp.Privilege.Key).ToList()
            }).SingleOrDefaultAsync(ct);
        return staff is null ? new(false, []) : new(staff.Admin && user.IsInRole("Admin"), staff.Grants);
    }
}

public enum ActivityAccessMode { View, Manage, Teams, Roster }
public enum ActivityResource { None, Activity, ActivityId, Run, Schedule, CreateActivity, CreateRun }

/// <summary>Global activity-only policies used by participant search, room rosters and team administration.</summary>
public sealed record ActivityGlobalGrant(ActivityAccessMode Mode) : IAuthorizationRequirement;

public sealed class ActivityGlobalGrantHandler(FastasysDbContext db, IHttpContextAccessor http) : AuthorizationHandler<ActivityGlobalGrant>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ActivityGlobalGrant requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;
        var access = await ActivityAccess.ReadAsync(db, context.User, http.HttpContext?.RequestAborted ?? CancellationToken.None);
        if (requirement.Mode switch
        {
            ActivityAccessMode.View => access.GlobalView,
            ActivityAccessMode.Manage => access.GlobalManage,
            ActivityAccessMode.Teams => access.Teams,
            _ => false
        })
            context.Succeed(requirement);
    }
}

/// <summary>Explicit HTTP boundary: a scoped grant never passes a global ActivityView/ActivityManagement policy.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ActivityAccessAttribute : TypeFilterAttribute
{
    public ActivityAccessAttribute(ActivityAccessMode mode, ActivityResource resource = ActivityResource.None)
        : base(typeof(ActivityAccessFilter)) => Arguments = [mode, resource];
}

public sealed class ActivityAccessFilter(FastasysDbContext db, ActivityAccessMode mode, ActivityResource resource) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var ct = context.HttpContext.RequestAborted;
        var access = await ActivityAccess.ReadAsync(db, context.HttpContext.User, ct);
        var permittedTypes = mode == ActivityAccessMode.Manage ? access.ManageTypes : access.ViewTypes;
        if (permittedTypes.Length == 0 || (mode == ActivityAccessMode.Teams && !access.Teams) || (mode == ActivityAccessMode.Roster && !access.Roster))
        {
            context.Result = new ForbidResult();
            return;
        }
        ActivityAccess.Set(context.HttpContext, access);
        var arguments = context.ActionArguments;
        if (resource == ActivityResource.CreateActivity)
        {
            if (arguments.TryGetValue("dto", out var value) && value is CreateActivityDto dto && !permittedTypes.Contains(dto.Type) && (!access.GlobalManage || Enum.IsDefined(dto.Type)))
            {
                context.Result = new ForbidResult();
                return;
            }
            await next();
            return;
        }
        if (resource == ActivityResource.None)
        {
            await next();
            return;
        }
        int? Id(string key) => arguments.TryGetValue(key, out var value) && value is int id ? id : null;
        var routeId = Id("id");
        var scheduleId = Id("scheduleId");
        var activityId = resource switch
        {
            ActivityResource.Activity => Id("id"),
            ActivityResource.ActivityId => Id("activityId"),
            ActivityResource.Run => await db.Runs.AsNoTracking().Where(r => r.Id == routeId).Select(r => (int?)r.Schedule.ActivityId).SingleOrDefaultAsync(ct),
            ActivityResource.Schedule => await db.Schedules.AsNoTracking().Where(s => s.Id == scheduleId).Select(s => (int?)s.ActivityId).SingleOrDefaultAsync(ct),
            ActivityResource.CreateRun => arguments.TryGetValue("dto", out var run) && run is CreateRunDto create
                ? await db.Schedules.AsNoTracking().Where(s => s.Id == create.ScheduleId).Select(s => (int?)s.ActivityId).SingleOrDefaultAsync(ct) : null,
            _ => null
        };
        if (activityId is null)
        {
            // Preserve existing global endpoints' own 404/validation responses; scoped callers get no existence oracle.
            if (mode == ActivityAccessMode.Manage ? access.GlobalManage : access.GlobalView) await next();
            else context.Result = new NotFoundResult();
            return;
        }
        var update = arguments.TryGetValue("dto", out var input) ? input as UpdateActivityDto : null;
        var isRestricted = mode == ActivityAccessMode.Manage ? !access.GlobalManage : !access.GlobalView;
        // Type reclassification must not race with any scoped read/write of an activity or its children.
        // Hold one transaction-scoped advisory lock on a dedicated, unpooled connection, independent of the
        // owning module's transaction. All HTTP catalog type-changing updates take the same lock.
        // This does not hold a row lock across another module's writes or consume its connection pool.
        await using var fence = db.Database.IsNpgsql() && (isRestricted || update is not null)
            ? new NpgsqlConnection(new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()!) { Pooling = false }.ConnectionString)
            : null;
        if (fence is not null) await fence.OpenAsync(ct);
        await using var transaction = fence is not null ? await fence.BeginTransactionAsync(ct) : null;
        if (transaction is not null)
        {
            await using var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(1179866198, @activity)", fence, transaction);
            command.Parameters.AddWithValue("activity", activityId.Value);
            await command.ExecuteNonQueryAsync(ct);
        }
        if (isRestricted)
        {
            var kind = await db.Activities.AsNoTracking().Where(a => a.Id == activityId).Select(a => (ActivityType?)a.Type).SingleOrDefaultAsync(ct);
            if (kind is null || !permittedTypes.Contains(kind.Value))
            {
                context.Result = new NotFoundResult();
                return;
            }
        }
        if (update is not null && !permittedTypes.Contains(update.Type) && (!access.GlobalManage || Enum.IsDefined(update.Type)))
        {
            context.Result = new ForbidResult();
            return;
        }
        await next();
    }
}
