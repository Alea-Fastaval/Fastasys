using Microsoft.AspNetCore.DataProtection;
using Fastasys.Modules.Participants;
using Fastasys.Modules.Activities;
using Fastasys.Modules.HeroForce;
using Fastasys.Modules.Rooms;
using Fastasys.Modules.Wear;
using Fastasys.Modules.Food;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.ReadProjections.Dashboard;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Participants;
using Fastasys.ApiService.Security;
using System.Text;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules;
using Fastasys.Modules.Boardgames;
using Fastasys.Modules.Communications;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Fastasys.ApiService.helpers;

using Scalar.AspNetCore;

// Only the explicit one-shot command initializes the form outside Development.
var addMissingSignupDefinitions = args is ["--provision-signup-form", "--add-missing"];
var provisionSignupForm = addMissingSignupDefinitions || args is ["--provision-signup-form"];
var repairSignupForm = args is ["--repair-signup-form"];
var migrateDatabase = args is ["--migrate-database"];
var builder = WebApplication.CreateBuilder(provisionSignupForm || repairSignupForm || migrateDatabase ? [] : args);

if (builder.Environment.IsEnvironment("Testing"))
{
    builder.Logging.ClearProviders();
}

builder.Services.AddHealthChecks();
builder.Services.AddSingleton<RequestDiagnostics>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, LogAccessHandler>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, ActivityGlobalGrantHandler>();
builder.Services.AddHostedService<RequestDiagnosticsWriter>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditRequest, HttpAuditRequest>();
builder.Services.AddSingleton<AmountPaidLogInterceptor>();

builder.Services.AddDbContext<FastasysDbContext>((services, options) =>
{
    // Logs every saved change to a participant's amount paid
    options.AddInterceptors(services.GetRequiredService<AmountPaidLogInterceptor>());

    if (builder.Environment.IsEnvironment("Testing"))
    {
        options.UseInMemoryDatabase("FastasysDbFallback");
        return;
    }

    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured outside the Testing environment.");
    }

    options.UseNpgsql(connectionString);
});

// The convention's dates (the previous system con.*)
builder.Services.Configure<ConventionOptions>(builder.Configuration.GetSection(ConventionOptions.Section));
builder.Services.Configure<SignupConfirmationMailOptions>(builder.Configuration.GetSection(SignupConfirmationMailOptions.Section));

// The clock, so tests can set the time (used by the signup's opening)
builder.Services.AddSingleton(TimeProvider.System);

// The public signup client: CORS, request limits and the client's address behind the proxy
builder.Services.AddSignupClientAccess(builder.Configuration);

// Register custom services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<AccessPreview>();
var protection = builder.Services.AddDataProtection();
// A durable payment link and encrypted checkout outlive a container restart. Isolate keys
// per deployment (including staging) and store them on the API-only protected volume.
if (builder.Configuration["DataProtection:KeyDirectory"] is { Length: > 0 } keyDirectory)
{
    protection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory))
        .SetApplicationName($"Fastasys.{builder.Environment.EnvironmentName}");
}
builder.Services.AddFastasysModules();

// JWT Authentication Setup
var jwtSecret = builder.Configuration["Jwt:Secret"] ?? "FastasysSuperSecretSecurityKey2026!FormatLengthForHS256";
var key = Encoding.UTF8.GetBytes(jwtSecret);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidateIssuer = false,
        ValidateAudience = false,
        ClockSkew = TimeSpan.Zero
    };
}).AddProgrammeAuthentication(builder.Configuration);

// Authorization Policies
// There should be a binding between every Privilege in the DBseeder, and a policy name this builder
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(ProgrammeAuthentication.Policy, policy => policy.AddAuthenticationSchemes(ProgrammeAuthentication.Scheme)
        .RequireAuthenticatedUser().RequireAssertion(context => ProgrammeAuthentication.HasReadScope(context.User)))
    // The previous system: the Read-only role may view and search participants; Infonaut, Participant admin and the other
    // roles with ParticipantController/* may also change them
    .AddPolicy("ParticipantView", "participant_view", "participant_edit")
    .AddPolicy("ParticipantManagement", "participant_edit")
    // The previous system: Infonaut and Admin check participants in. Here participant editors and the check-in privilege, which the
    // Infonaut role gets (agreed 2026-12-08).
    .AddPolicy("CheckIn", "participant_edit", "checkin_edit")
    .AddPolicy("CheckInLiveView", policy => policy.RequireAuthenticatedUser()
        .RequireClaim("iss", builder.Configuration["Jwt:Issuer"] ?? "Fastasys")
        .RequireClaim("aud", builder.Configuration["Jwt:Audience"] ?? "FastasysClients"))
    .AddPolicy("ActivityView", policy => policy.RequireAuthenticatedUser().AddRequirements(new ActivityGlobalGrant(ActivityAccessMode.View)))
    .AddPolicy(TeamPlacementAccess.Policy, policy => policy.RequireAuthenticatedUser().AddRequirements(new ActivityGlobalGrant(ActivityAccessMode.Teams)))
    .AddPolicy("ActivityManagement", policy => policy.RequireAuthenticatedUser().AddRequirements(new ActivityGlobalGrant(ActivityAccessMode.Manage)))
    .AddPolicy("ActivitySettingsManagement", "activity_settings_edit")
    .AddPolicy("RoomView", "room_view", "room_edit", "room_map_edit")
    .AddPolicy("RoomEdit", "room_edit")
    .AddPolicy("RoomMapEdit", "room_map_edit")
    // Opening the signup; later also editing the signup form (agreed 2026-11-24)
    .AddPolicy("SignupManagement", "signup_form_edit")
    .AddPolicy("JuniorWaitlistManagement", "junior_waitlist_manage")
    .AddPolicy("SignupConfirmationSend", "signup_form_edit", "send_participant_email_edit")
    .AddPolicy("LogView", policy => policy.RequireAuthenticatedUser().AddRequirements(new LogAccess("syslog_view")))
    .AddPolicy("AuditLogView", policy => policy.RequireAuthenticatedUser().AddRequirements(new LogAccess("audit_log_view")))
    .AddPolicy("EmailTemplateView", "email_template_view", "email_template_edit")
    .AddPolicy("EmailTemplateManagement", "email_template_edit")
    // The previous system: the Indgang pages (EntranceController/*) are for superuser and Infonaut; any role with
    // ParticipantController/* may change a participant's tickets. Fastasys uses its entrance privileges for them.
    .AddPolicy("TicketTypeView", "entrance_view", "entrance_edit")
    .AddPolicy("TicketTypeManagement", "entrance_edit")
    .AddPolicy("ParticipantTicketManagement", "entrance_participant_edit")
    // The previous system: the Read-only role may see the wear types, Bestillings-oversigt and the order lists; the roles with
    // WearController/* do the rest, and only admin may create, change and delete wear types. Only Infonaut and admin
    // may change a participant's wear. Fastasys uses its wear privileges; the order lists show participants, so they
    // take the full wear list privilege (or the right to hand wear out, which marks orders on them).
    .AddPolicy("WearView", "wear_view", "wear_edit")
    .AddPolicy("WearManagement", "wear_edit")
    .AddPolicy("WearListView", "wear_list_view", "wear_distribute_edit")
    .AddPolicy("WearDistribution", "wear_distribute_edit")
    .AddPolicy("ParticipantWearManagement", "wear_participant_edit")
    // The previous system: any role with ParticipantController/* may change when a participant can help the hero force (its
    // Read-only roles don't see the link). Fastasys uses its privilege for a participant's hero force.
    .AddPolicy("ParticipantHeroForceManagement", "hero_force_participant_edit")
    .AddPolicy("HeroForceView", "hero_force_view", "hero_force_edit", "hero_force_management")
    .AddPolicy("HeroForceEdit", "hero_force_edit", "hero_force_management")
    .AddPolicy("HeroForceManagement", "hero_force_management")
    .AddPolicy("BoardgameView", "boardgame_view", "boardgame_edit", "boardgame_distribute_edit")
    .AddPolicy("BoardgameDistribution", "boardgame_distribute_edit")
    .AddPolicy("ShopManagement", "shop_management")
    .AddPolicy("FoodManagement", "food_edit")
    .AddPolicy("FoodOrdering", "food_participant_edit")
    .AddPolicy("FoodDistribution", "food_distribute_edit")
    .AddPolicy("FoodMarketplace", "food_marketplace_edit")
    .AddPolicy("FoodMarketplaceView", "food_marketplace_view", "food_marketplace_edit")
    .AddPolicy("FoodServingView", "food_view", "food_edit", "food_participant_edit", "food_distribute_edit", "food_marketplace_view", "food_marketplace_edit")
    .AddPolicy("FoodParticipantLookup", "food_participant_edit", "food_distribute_edit", "food_marketplace_edit");

// Add Controllers, EndpointsApiExplorer & SwaggerGen documentation metadata
builder.Services.AddControllers()
    .AddApplicationPart(typeof(Fastasys.ApiService.Modules.Signup.Forms.SignupFormController).Assembly)
    .AddApplicationPart(typeof(Fastasys.ApiService.Controllers.ParticipantsController).Assembly);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddProblemDetails();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Fastasys API",
        Version = "v1",
        Description = "Fastaval Convention Management System - ASP.NET Core Web API"
    });

    var jwtSecurityScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter the JWT only, without the Bearer prefix. Swagger adds it automatically.",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    };

    options.AddSecurityDefinition("Bearer", jwtSecurityScheme);
    options.AddSecurityRequirement((doc) => new OpenApiSecurityRequirement
    {
        { new OpenApiSecuritySchemeReference("Bearer", doc), new List<string>() }
    });



});

var app = builder.Build();

if (migrateDatabase)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.MigrateDatabaseAsync();
    app.Logger.LogInformation("Fastasys database migrations completed.");
    return;
}

if (provisionSignupForm)
{
    await using var scope = app.Services.CreateAsyncScope();
    var form = scope.ServiceProvider.GetRequiredService<Fastasys.Modules.Signup.SignupFormData>();
    var (pagesAdded, configModulesAdded) = await SignupFormSeed.ProvisionAsync(form, addMissing: addMissingSignupDefinitions);
    app.Logger.LogInformation("Signup form provisioning complete: {PageCount} pages and {ModuleCount} configuration modules added.",
        pagesAdded, configModulesAdded);
    return;
}

if (repairSignupForm)
{
    await using var scope = app.Services.CreateAsyncScope();
    var form = scope.ServiceProvider.GetRequiredService<Fastasys.Modules.Signup.SignupFormData>();
    var (pagesRepaired, configModulesAdded) = await SignupFormSeed.RepairMissingCoreAsync(form);
    app.Logger.LogInformation("Signup form repair complete: {PageCount} pages repaired and {ModuleCount} configuration modules added.",
        pagesRepaired, configModulesAdded);
    return;
}

// Configure HTTP pipeline
// The client's address from the proxy first, so the request limits use it
app.UseForwardedHeaders();
app.UseExceptionHandler();

app.UseRouting();
app.UseMiddleware<RequestDiagnosticsMiddleware>();
app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<ActiveStaffAccountMiddleware>();
app.UseMiddleware<AccessPreviewMiddleware>();
app.UseAuthorization();

// Map controllers first so endpoint routing metadata is available
app.MapControllers();
app.MapHealthChecks("/health");
app.MapCheckInLiveUpdates();
app.MapDashboardLiveUpdates();

// Enable Swagger JSON (the OpenAPI document Scalar and Swagger UI read)
app.UseSwagger();

// Modern Scalar API Reference UI at /scalar/v1
app.MapScalarApiReference(options =>
{
    options.Title = "Fastasys API Reference";
    options.Theme = ScalarTheme.Purple;
    options.WithOpenApiRoutePattern("/swagger/v1/swagger.json");
});

// Classic Swagger UI at /swagger
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Fastasys API v1");
    options.RoutePrefix = "swagger";
});


// Friendly redirects so visiting /, /scalar, or /docs takes you straight to Scalar UI
app.MapGet("/", () => Results.Redirect("/scalar/v1"));
app.MapGet("/scalar", () => Results.Redirect("/scalar/v1"));
app.MapGet("/docs", () => Results.Redirect("/scalar/v1"));


if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
    await scope.ServiceProvider.MigrateDatabaseAsync();
    SignupFormSeed.Seed(scope.ServiceProvider.GetRequiredService<Fastasys.Modules.Signup.SignupFormData>());
    if (DbSeeder.Seed(db) is { } adminId)
    {
        await scope.ServiceProvider.SeedDemoParticipantsAsync();
        await scope.ServiceProvider.SeedDemoActivitiesAsync();
        await scope.ServiceProvider.SeedDemoBoardgamesAsync();
        await scope.ServiceProvider.SeedDemoFoodAsync();
        await scope.ServiceProvider.SeedDemoRoomsAsync();
        await scope.ServiceProvider.SeedDemoHeroShiftsAsync();
        await scope.ServiceProvider.SeedDemoWearAsync(Fastasys.ApiService.Data.Entities.ParticipantCategory.ParticipantId, Fastasys.ApiService.Data.Entities.ParticipantCategory.OrganizerId);
        await scope.ServiceProvider.SeedDemoCommunicationsAsync(adminId);
    }
}

app.Run();

namespace Fastasys.ApiService
{
    public partial class Program { }
}
