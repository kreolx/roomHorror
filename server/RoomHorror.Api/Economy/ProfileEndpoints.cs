using RoomHorror.Api.Lobby;
using RoomHorror.Game.Config;

namespace RoomHorror.Api.Economy;

public sealed record RenameRequest(string? Name);

public sealed record PurchaseRequest(Guid OperationId, string? ItemType);

public sealed record ProfileResponse(string Name, int Coins, int Batteries, int Water, int Score, int Escapes, int Catches);

public sealed record ShopItemResponse(string ItemType, int Price);

public sealed record ShopResponse(IReadOnlyList<ShopItemResponse> Items, int MaxTakenToMatch);

public sealed record LeaderboardRow(int Rank, string Name, int Score, int Escapes, int Catches, bool IsYou);

/// <summary>HTTP endpoints of the lobby: profile, shop and leaderboard.</summary>
public static class ProfileEndpoints
{
    private const string SessionCookie = "room_horror_session";

    public static void MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/profile", (HttpContext context, ProfileStore profiles) =>
        {
            PlayerProfile? profile = context.CurrentProfile(profiles);
            if (profile is null)
            {
                (profile, string token) = profiles.Create();
                context.Response.Cookies.Append(SessionCookie, token, new CookieOptions
                {
                    // Scripts never see the token, and other sites cannot send it along.
                    HttpOnly = true,
                    SameSite = SameSiteMode.Strict,
                    Secure = context.Request.IsHttps,
                    MaxAge = TimeSpan.FromDays(365),
                    IsEssential = true
                });
            }

            return Results.Ok(ToResponse(profile));
        });

        app.MapPut("/api/profile/name", (RenameRequest request, HttpContext context, ProfileStore profiles) =>
            WithProfile(context, profiles, profile => profiles.Rename(profile.Id, request.Name)));

        app.MapGet("/api/shop", (ProfileStore profiles, GameBalanceConfig balance) => Results.Ok(new ShopResponse(
            [
                new ShopItemResponse(ProfileStore.BatteryItemType, profiles.Config.BatteryPrice),
                new ShopItemResponse(ProfileStore.WaterItemType, profiles.Config.WaterPrice)
            ],
            balance.MaxSupplies)));

        app.MapPost("/api/shop/purchases", (PurchaseRequest request, HttpContext context, ProfileStore profiles) =>
            request.OperationId == Guid.Empty
                ? Results.BadRequest(new { error = "A purchase needs an operationId." })
                : WithProfile(context, profiles, profile =>
                    profiles.Buy(profile.Id, request.OperationId.ToString("N"), request.ItemType ?? string.Empty)));

        app.MapGet("/api/leaderboard", (HttpContext context, ProfileStore profiles) =>
        {
            string? ownId = context.CurrentProfile(profiles)?.Id;
            LeaderboardRow[] rows = profiles.Ranking()
                .Select((profile, index) => new LeaderboardRow(
                    index + 1, profile.Name, profile.Score, profile.Escapes, profile.Catches, profile.Id == ownId))
                .Where(row => row.Rank <= profiles.Config.LeaderboardSize || row.IsYou)
                .ToArray();
            return Results.Ok(rows);
        });
    }

    /// <summary>The identity for a room; players without a profile play without a wallet.</summary>
    public static PlayerIdentity? CurrentIdentity(this HttpContext context, ProfileStore profiles) =>
        context.CurrentProfile(profiles) is { } profile ? new PlayerIdentity(profile.Id, profile.Name) : null;

    private static PlayerProfile? CurrentProfile(this HttpContext context, ProfileStore profiles) =>
        profiles.FindByToken(context.Request.Cookies[SessionCookie]);

    private static IResult WithProfile(HttpContext context, ProfileStore profiles, Func<PlayerProfile, PlayerProfile> change)
    {
        if (context.CurrentProfile(profiles) is not { } profile)
        {
            return Results.Json(new { error = "Open the game page first." }, statusCode: StatusCodes.Status401Unauthorized);
        }

        try
        {
            return Results.Ok(ToResponse(change(profile)));
        }
        catch (EconomyException exception)
        {
            return Results.Conflict(new { error = exception.Message });
        }
    }

    private static ProfileResponse ToResponse(PlayerProfile profile) => new(
        profile.Name, profile.Coins, profile.Stash.Batteries, profile.Stash.Water, profile.Score, profile.Escapes, profile.Catches);
}
