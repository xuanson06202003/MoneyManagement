using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MoneyManagement.Core;

namespace MoneyManagement.Services;

internal sealed record SyncSession(Guid UserId, string Username, string Token, DateTimeOffset ExpiresAt, Guid? DeviceId = null)
{
    public bool IsValid => UserId != Guid.Empty && !string.IsNullOrWhiteSpace(Username) &&
        Token is { Length: 64 } && Token.All(char.IsAsciiHexDigit);

    public bool IsContributor => DeviceId.HasValue;

    public bool IsExpired => ExpiresAt <= DateTimeOffset.UtcNow;
}

internal sealed record SyncCredentials(string Username, string Password);
internal sealed record InviteCode(string Code, DateTimeOffset ExpiresAt);
internal sealed record DeviceAccess(Guid DeviceId, string Label, DateTimeOffset ExpiresAt);
internal sealed record JoinDevice(string Code, string Label);
internal sealed record ChangeOwnerPassword(string CurrentPassword, string NewPassword);
internal sealed record AppendEntries(string Currency, LedgerEntry[] Entries);
internal sealed record RemoteLedger(Guid Revision, FinanceState Ledger);
internal sealed record LedgerUpload(Guid Revision, Guid? ExpectedRevision, FinanceState Ledger);

internal sealed class LedgerSyncApi(Uri endpoint)
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    public string Scope { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.AbsoluteUri)))[..24];

    public static LedgerSyncApi? FromBuild()
    {
        var url = typeof(LedgerSyncApi).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(item => item.Key == "MoneyManagement.ApiUrl")?.Value;
#if DEBUG
#if ANDROID
        url ??= "http://10.0.2.2:5183/";
#else
        url ??= "http://localhost:5183/";
#endif
#endif
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.AbsolutePath != "/" ||
            address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0)
            return null;

        var permitted = address.Scheme == Uri.UriSchemeHttps;
#if DEBUG
        permitted |= address.Scheme == Uri.UriSchemeHttp && (address.IsLoopback || address.Host == "10.0.2.2");
#endif
        return permitted ? new LedgerSyncApi(address) : null;
    }

    public async Task<SyncSession> SignInAsync(SyncCredentials credentials, bool register)
    {
        using var request = Request(HttpMethod.Post, register ? "api/accounts/register" : "api/accounts/login");
        request.Content = JsonContent.Create(credentials, SyncJson.Default.SyncCredentials);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync(SyncJson.Default.SyncSession);
        return session is { IsValid: true, IsExpired: false } ? session : throw new JsonException("Invalid session.");
    }

    public async Task SignOutAsync(SyncSession session)
    {
        using var request = Request(HttpMethod.Post, "api/accounts/logout", session);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            response.EnsureSuccessStatusCode();
    }

    public async Task CheckSessionAsync(SyncSession session)
    {
        using var request = Request(HttpMethod.Get, "api/accounts/session", session);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteAccountAsync(SyncSession session, string password)
    {
        using var request = Request(HttpMethod.Post, "api/accounts/delete", session);
        request.Content = JsonContent.Create(new SyncCredentials(session.Username, password), SyncJson.Default.SyncCredentials);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    public async Task<SpendingProfile> LoadProfileAsync(SyncSession session)
    {
        using var request = Request(HttpMethod.Get, "api/profile", session);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(SyncJson.Default.SpendingProfile)
            ?? throw new JsonException("Missing spending profile.");
    }

    public async Task SaveProfileAsync(SyncSession session, SpendingProfile profile)
    {
        using var request = Request(HttpMethod.Put, "api/profile", session);
        request.Content = JsonContent.Create(profile, SyncJson.Default.SpendingProfile);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    public async Task<SyncSession> JoinAsync(JoinDevice join)
    {
        using var request = Request(HttpMethod.Post, "api/household/join");
        request.Content = JsonContent.Create(join, SyncJson.Default.JoinDevice);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync(SyncJson.Default.SyncSession);
        return session is { IsValid: true, IsExpired: false, IsContributor: true }
            ? session : throw new JsonException("Invalid device session.");
    }

    public async Task<InviteCode> InviteAsync(SyncSession session)
    {
        using var request = Request(HttpMethod.Post, "api/household/invite", session);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(SyncJson.Default.InviteCode)
            ?? throw new JsonException("Missing invitation.");
    }

    public async Task<DeviceAccess[]> ListDevicesAsync(SyncSession session)
    {
        using var request = Request(HttpMethod.Get, "api/household/devices", session);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(SyncJson.Default.DeviceAccessArray)
            ?? throw new JsonException("Missing device list.");
    }

    public async Task RevokeDeviceAsync(SyncSession session, Guid id)
    {
        using var request = Request(HttpMethod.Delete, $"api/household/devices/{id:D}", session);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    public async Task ChangePasswordAsync(SyncSession session, ChangeOwnerPassword password)
    {
        using var request = Request(HttpMethod.Post, "api/accounts/password", session);
        request.Content = JsonContent.Create(password, SyncJson.Default.ChangeOwnerPassword);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    public async Task<RemoteLedger?> AppendEntriesAsync(SyncSession session, AppendEntries entries)
    {
        using var request = Request(HttpMethod.Post, "api/ledger/entries", session);
        request.Content = JsonContent.Create(entries, SyncJson.Default.AppendEntries);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Conflict)
            return null;
        response.EnsureSuccessStatusCode();
        return await ReadLedgerAsync(response);
    }

    public async Task<RemoteLedger?> DownloadAsync(SyncSession session)
    {
        using var request = Request(HttpMethod.Get, "api/ledger", session);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await ReadLedgerAsync(response);
    }

    private static async Task<RemoteLedger> ReadLedgerAsync(HttpResponseMessage response)
    {
        var snapshot = await response.Content.ReadFromJsonAsync(SyncJson.Default.RemoteLedger);
        if (snapshot is null || snapshot.Revision == Guid.Empty || snapshot.Ledger is not
            { Settings: not null, Entries: not null, Bills: not null, Skips: not null })
            throw new JsonException("Invalid ledger.");

        return snapshot;
    }

    public async Task<CommunityReport?> GetCommunityReportAsync(SyncSession session, ReportPeriod period, string currency)
    {
        var quarter = period.Quarter is int value ? $"&quarter={value}" : "";
        using var request = Request(HttpMethod.Get,
            $"api/reports/community?year={period.Start.Year}{quarter}&currency={Uri.EscapeDataString(currency)}", session);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(SyncJson.Default.CommunityReport);
    }

    public async Task<bool> UploadAsync(SyncSession session, LedgerUpload upload)
    {
        using var request = Request(HttpMethod.Put, "api/ledger", session);
        request.Content = JsonContent.Create(upload, SyncJson.Default.LedgerUpload);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Conflict)
            return false;

        response.EnsureSuccessStatusCode();
        return true;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, SyncSession? session = null)
    {
        var request = new HttpRequestMessage(method, new Uri(endpoint, path));
        if (session is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        return request;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(SyncCredentials))]
[JsonSerializable(typeof(SyncSession))]
[JsonSerializable(typeof(RemoteLedger))]
[JsonSerializable(typeof(LedgerUpload))]
[JsonSerializable(typeof(SpendingProfile))]
[JsonSerializable(typeof(CommunityReport))]
[JsonSerializable(typeof(InviteCode))]
[JsonSerializable(typeof(DeviceAccess[]))]
[JsonSerializable(typeof(JoinDevice))]
[JsonSerializable(typeof(ChangeOwnerPassword))]
[JsonSerializable(typeof(AppendEntries))]
internal partial class SyncJson : JsonSerializerContext;
