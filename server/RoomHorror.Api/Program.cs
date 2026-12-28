using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using RoomHorror.Api.Economy;
using RoomHorror.Api.Lobby;
using RoomHorror.Api.Networking;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Config;

var builder = WebApplication.CreateBuilder(args);

// Request logging would write realtime session tokens from the query string to the log.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 64 * 1024;
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddSingleton<EnvelopeSerializer>();
builder.Services.AddSingleton<LobbyManager>();
builder.Services.AddSingleton(builder.Configuration.GetSection("GameBalance").Get<GameBalanceConfig>() ?? new GameBalanceConfig());
string profilesPath = Path.GetFullPath(
    builder.Configuration["Storage:ProfilesPath"] ?? Path.Combine("data", "profiles.json"), builder.Environment.ContentRootPath);
builder.Services.AddSingleton(new ProfileStore(
    profilesPath, builder.Configuration.GetSection("Economy").Get<EconomyConfig>() ?? new EconomyConfig()));
builder.Services.AddSingleton<ConnectionManager>();
builder.Services.AddHostedService<RoomCleanupService>();

var app = builder.Build();
app.Logger.LogInformation("Player profiles are stored in {ProfilesPath}.", profilesPath);
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(30)
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapProfileEndpoints();

app.MapPost("/api/rooms", (CreateRoomRequest? request, HttpContext context, ProfileStore profiles, LobbyManager lobby) =>
{
    try
    {
        return Results.Ok(lobby.CreateRoom(request, context.CurrentIdentity(profiles)));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapGet("/api/rooms/{code}", (string code, LobbyManager lobby) =>
{
    try
    {
        return Results.Ok(lobby.GetSummary(code));
    }
    catch (KeyNotFoundException exception)
    {
        return Results.NotFound(new { error = exception.Message });
    }
});

app.MapPost("/api/rooms/{code}/join", (
    string code, JoinRoomRequest? request, HttpContext context, ProfileStore profiles, LobbyManager lobby) =>
{
    try
    {
        return Results.Ok(lobby.JoinRoom(code, request, context.CurrentIdentity(profiles)));
    }
    catch (KeyNotFoundException exception)
    {
        return Results.NotFound(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapGet("/ws", async (
    HttpContext context,
    LobbyManager lobby,
    ConnectionManager connections,
    EnvelopeSerializer serializer,
    ILoggerFactory loggerFactory) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = "A WebSocket upgrade is required." });
        return;
    }

    string roomCode = context.Request.Query["roomCode"].ToString();
    string token = context.Request.Query["token"].ToString();
    Room? room = lobby.GetRoom(roomCode);
    if (room is null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new { error = "The room does not exist." });
        return;
    }

    RoomPlayer? player = room.FindPlayerByToken(token);
    if (player is null)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = "The session token is not valid for this room." });
        return;
    }

    using WebSocket webSocket = await context.WebSockets.AcceptWebSocketAsync();
    var connection = new RoomConnection(
        webSocket,
        room,
        player.PlayerId,
        connections,
        serializer,
        loggerFactory.CreateLogger<RoomConnection>());
    await connection.RunAsync(context.RequestAborted);
});

app.Run();
