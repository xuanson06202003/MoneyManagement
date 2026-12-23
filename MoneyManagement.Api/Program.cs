using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManagement.Api;
using MySqlConnector;

var seedDemo = args.Contains("--seed-demo", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(seedDemo ? args.Where(arg => arg != "--seed-demo").ToArray() : args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);

builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorizationBuilder().AddPolicy(HouseholdDevices.OwnerPolicy,
    policy => policy.RequireRole(HouseholdDevices.Owner));
builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);
builder.Services.AddSingleton<IPasswordHasher<Account>, PasswordHasher<Account>>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("credentials", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
    options.AddConcurrencyLimiter("reports", limit => limit.PermitLimit = 2);
});

var mysqlConnection = builder.Configuration.GetConnectionString("MySql");
if (string.IsNullOrWhiteSpace(mysqlConnection))
    throw new InvalidOperationException("Configure ConnectionStrings:MySql before starting the API.");
builder.Services.AddSingleton(_ => new MySqlDataSourceBuilder(mysqlConnection).Build());
builder.Services.AddSingleton<ILedgerStore, MySqlLedgerStore>();
builder.Services.AddSingleton<MySqlAccounts>();
builder.Services.AddSingleton<SpendingProfiles>();
builder.Services.AddSingleton<HouseholdDevices>();

var app = builder.Build();
if (seedDemo)
{
    await using (app)
    {
        await DemoDataset.SeedAsync(app, mysqlConnection);
    }

    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.Use(async (context, next) =>
    {
        if (!context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        await next(context);
    });
}

app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAccounts();
SpendingProfiles.Map(app);
CommunityReports.Map(app);
HouseholdDevices.Map(app);

var ledger = app.MapGroup("/api/ledger").RequireAuthorization();
HouseholdLedger.Map(ledger);
ledger.MapGet("", async (ClaimsPrincipal user, ILedgerStore store, CancellationToken cancellationToken) =>
{
    var userId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var snapshot = await store.FindAsync(userId, cancellationToken);
    return snapshot is null ? Results.NotFound() : Results.Ok(snapshot);
});

ledger.MapPut("", async (ClaimsPrincipal user, LedgerWrite request, ILedgerStore store,
    CancellationToken cancellationToken) =>
{
    if (request.Revision == Guid.Empty || request.ExpectedRevision == Guid.Empty ||
        request.Revision == request.ExpectedRevision)
        return Results.BadRequest(new { error = "Supply a new revision and a valid expected_revision or null." });

    if (request.Ledger.ValueKind != JsonValueKind.Object ||
        !HasProperty(request.Ledger, "settings", JsonValueKind.Object) ||
        !HasProperty(request.Ledger, "entries", JsonValueKind.Array) ||
        !HasProperty(request.Ledger, "bills", JsonValueKind.Array) ||
        !HasProperty(request.Ledger, "skips", JsonValueKind.Array))
        return Results.BadRequest(new { error = "The ledger must contain settings, entries, bills and skips." });

    var userId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var snapshot = new LedgerSnapshot(request.Revision, request.Ledger);
    var saved = await store.TrySaveAsync(userId, snapshot, request.ExpectedRevision, cancellationToken);
    return saved ? Results.NoContent() : Results.Conflict(new { error = "The ledger revision has changed." });
}).RequireAuthorization(HouseholdDevices.OwnerPolicy);

app.Run();

static bool HasProperty(JsonElement element, string property, JsonValueKind kind) =>
    element.TryGetProperty(property, out var value) && value.ValueKind == kind;
