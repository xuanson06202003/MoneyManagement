using System.Security.Claims;
using MoneyManagement.Core;
using MySqlConnector;

namespace MoneyManagement.Api;

internal sealed class SpendingProfiles(MySqlDataSource dataSource)
{
    public static void Map(WebApplication app)
    {
        var profile = app.MapGroup("/api/profile").RequireAuthorization(HouseholdDevices.OwnerPolicy);
        profile.MapGet("", async (ClaimsPrincipal user, SpendingProfiles profiles, CancellationToken cancellationToken) =>
        {
            var id = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
            return Results.Ok(await profiles.LoadAsync(id, cancellationToken));
        });
        profile.MapPut("", async (ClaimsPrincipal user, SpendingProfile input, SpendingProfiles profiles,
            CancellationToken cancellationToken) =>
        {
            if (!input.IsValid())
                return Results.BadRequest();

            var id = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
            return await profiles.SaveAsync(id, input, cancellationToken) ? Results.NoContent() : Results.Unauthorized();
        });
    }

    private async Task<SpendingProfile> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT age_band, province FROM spending_profiles WHERE user_id = @id";
        command.Parameters.AddWithValue("@id", userId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return SpendingProfile.Empty;

        return new(reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    private async Task<bool> SaveAsync(Guid userId, SpendingProfile profile, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("@id", userId.ToString("D"));
        if (profile == SpendingProfile.Empty)
            command.CommandText = "DELETE FROM spending_profiles WHERE user_id = @id";
        else
        {
            command.CommandText = """
                INSERT INTO spending_profiles (user_id, age_band, province) VALUES (@id, @ageBand, @province)
                ON DUPLICATE KEY UPDATE age_band = @ageBand, province = @province
                """;
            command.Parameters.AddWithValue("@ageBand", profile.AgeBand);
            command.Parameters.AddWithValue("@province", profile.Province);
        }

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }
        catch (MySqlException error) when (error.ErrorCode == MySqlErrorCode.NoReferencedRow2)
        {
            return false;
        }
    }
}
