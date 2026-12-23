using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace MoneyManagement.Api;

internal sealed class SessionAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, MySqlAccounts accounts, HouseholdDevices devices)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "LedgerSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var hash = ReadTokenHash(Request);
        if (hash is null)
            return AuthenticateResult.NoResult();

        var id = await accounts.FindSessionAsync(hash, Context.RequestAborted);
        var role = id.HasValue ? HouseholdDevices.Owner : HouseholdDevices.Contributor;
        id ??= await devices.FindAccountAsync(hash, Context.RequestAborted);
        if (id is null)
            return AuthenticateResult.Fail("Session expired or revoked.");

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.Value.ToString("D")),
            new Claim(ClaimTypes.Role, role)], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    internal static byte[]? ReadTokenHash(HttpRequest request)
    {
        return AuthenticationHeaderValue.TryParse(request.Headers.Authorization, out var value) &&
            string.Equals(value.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) &&
            value.Parameter is { Length: 64 } token && token.All(char.IsAsciiHexDigit)
            ? SHA256.HashData(Convert.FromHexString(token)) : null;
    }
}
