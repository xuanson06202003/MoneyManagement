using System.Security.Claims;

namespace MoneyManagement.Api;

internal sealed record PasswordChange(string? CurrentPassword, string? NewPassword);

internal static class AccountEndpoints
{
    public static void MapAccounts(this WebApplication app)
    {
        var api = app.MapGroup("/api/accounts");
        api.MapPost("/register", RegisterAsync).RequireRateLimiting("credentials");
        api.MapPost("/login", SignInAsync).RequireRateLimiting("credentials");
        api.MapGet("/session", () => Results.NoContent()).RequireAuthorization();
        api.MapPost("/logout", SignOutAsync).RequireAuthorization();
        api.MapPost("/delete", DeleteAsync).RequireAuthorization(HouseholdDevices.OwnerPolicy).RequireRateLimiting("credentials");
        api.MapPost("/password", ChangePasswordAsync).RequireAuthorization(HouseholdDevices.OwnerPolicy).RequireRateLimiting("credentials");

        app.MapGet("/account/delete", (HttpResponse response) => DeletionPage(response));
        app.MapPost("/account/delete", DeleteFromWebAsync).RequireRateLimiting("credentials");
    }

    private static async Task<IResult> RegisterAsync(Credentials credentials, MySqlAccounts accounts, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var username = MySqlAccounts.NormalizeUsername(credentials.Username);
        if (username is null || credentials.Password is not { Length: >= 15 and <= 128 } password)
            return Results.BadRequest();

        var account = await accounts.CreateAsync(username, password, cancellationToken);
        if (account is null)
            return Results.Conflict();

        response.Headers.CacheControl = "no-store";
        var session = await accounts.StartSessionAsync(account, cancellationToken);
        return session is null ? Results.Unauthorized() : Results.Ok(session);
    }

    private static async Task<IResult> SignInAsync(Credentials credentials, MySqlAccounts accounts, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var account = await accounts.VerifyAsync(credentials, cancellationToken);
        if (account is null)
            return Results.Unauthorized();

        response.Headers.CacheControl = "no-store";
        var session = await accounts.StartSessionAsync(account, cancellationToken);
        return session is null ? Results.Unauthorized() : Results.Ok(session);
    }

    private static async Task<IResult> SignOutAsync(HttpRequest request, ClaimsPrincipal user,
        MySqlAccounts accounts, HouseholdDevices devices, CancellationToken cancellationToken)
    {
        var token = SessionAuthenticationHandler.ReadTokenHash(request)!;
        if (user.IsInRole(HouseholdDevices.Owner))
            await accounts.EndSessionAsync(token, cancellationToken);
        else
            await devices.EndSessionAsync(token, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangePasswordAsync(PasswordChange change, HttpRequest request, ClaimsPrincipal user,
        MySqlAccounts accounts, CancellationToken ct)
    {
        if (change.NewPassword is not { Length: >= 15 and <= 128 } next || next == change.CurrentPassword)
            return Results.BadRequest();

        var username = await accounts.FindUsernameAsync(HouseholdDevices.AccountId(user), ct);
        var account = await accounts.VerifyAsync(new Credentials(username, change.CurrentPassword), ct);
        if (account is null || account.Id != HouseholdDevices.AccountId(user))
            return Results.Unauthorized();

        var changed = await accounts.ChangePasswordAsync(account, next, SessionAuthenticationHandler.ReadTokenHash(request)!, ct);
        return changed ? Results.NoContent() : Results.Unauthorized();
    }

    private static async Task<IResult> DeleteAsync(Credentials credentials, ClaimsPrincipal user, MySqlAccounts accounts,
        CancellationToken cancellationToken)
    {
        var account = await accounts.VerifyAsync(credentials, cancellationToken);
        if (account is null || account.Id != Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!))
            return Results.Unauthorized();

        return await accounts.DeleteAsync(account, cancellationToken) ? Results.NoContent() : Results.Unauthorized();
    }

    private static async Task<IResult> DeleteFromWebAsync(HttpRequest request, HttpResponse response, MySqlAccounts accounts,
        CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
            return Results.BadRequest();

        var form = await request.ReadFormAsync(cancellationToken);
        if (form["confirm"] != "yes")
            return DeletionPage(response, "Confirm that you want to delete your account.", 400);

        var account = await accounts.VerifyAsync(new Credentials(form["username"], form["password"]), cancellationToken);
        if (account is null)
            return DeletionPage(response, "The username or password was incorrect.", 401);

        if (!await accounts.DeleteAsync(account, cancellationToken))
            return DeletionPage(response, "The username or password was incorrect.", 401);
        return DeletionPage(response, "Your account and its synchronized ledger were deleted.", showForm: false);
    }

    private static IResult DeletionPage(HttpResponse response, string? message = null, int status = 200, bool showForm = true)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
        const string form = """
            <p>This permanently deletes your account and its synchronized ledger.</p>
            <form method="post" action="/account/delete">
            <p><label>Username <input name="username" required maxlength="32" autocomplete="username"></label></p>
            <p><label>Password <input name="password" type="password" required maxlength="128" autocomplete="current-password"></label></p>
            <p><label><input name="confirm" type="checkbox" value="yes" required> Delete my account and synchronized ledger</label></p>
            <button>Delete account</button>
            </form>
            """;
        return Results.Content($"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>MoneyManagement account deletion</title></head><body><main><h1>Delete your MoneyManagement account</h1>
            {(message is null ? "" : $"<p role=\"status\">{message}</p>")}{(showForm ? form : "")}</main></body></html>
            """, "text/html; charset=utf-8", statusCode: status);
    }
}
