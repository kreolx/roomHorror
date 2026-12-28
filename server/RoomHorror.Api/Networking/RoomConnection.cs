using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using RoomHorror.Api.Lobby;
using RoomHorror.Api.Protocol;

namespace RoomHorror.Api.Networking;

public sealed class RoomConnection : IPlayerConnection
{
    private const int MaximumMessageBytes = 64 * 1024;
    private const int MaximumQueuedMessages = 1024;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly WebSocket _webSocket;
    private readonly ConnectionManager _connections;
    private readonly EnvelopeSerializer _serializer;
    private readonly ILogger<RoomConnection> _logger;
    private readonly MessageRateLimiter _rateLimiter = new(TimeProvider.System);
    private readonly CancellationTokenSource _lifetime = new();

    // Every connection has its own queue and send loop, so a slow client never delays the others.
    private readonly Channel<string> _outgoing = Channel.CreateBounded<string>(
        new BoundedChannelOptions(MaximumQueuedMessages) { SingleReader = true, SingleWriter = false });
    private CloseRequest? _closeRequest;

    public RoomConnection(
        WebSocket webSocket,
        Room room,
        string playerId,
        ConnectionManager connections,
        EnvelopeSerializer serializer,
        ILogger<RoomConnection> logger)
    {
        _webSocket = webSocket;
        Room = room;
        PlayerId = playerId;
        _connections = connections;
        _serializer = serializer;
        _logger = logger;
    }

    public Room Room { get; }
    public string PlayerId { get; }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenRegistration registration = cancellationToken.Register(Abort);
        Task sendTask = RunSendLoopAsync();
        try
        {
            if (_connections.Attach(this))
            {
                await RunReceiveLoopAsync().ConfigureAwait(false);
            }
            else
            {
                RequestClose(WebSocketCloseStatus.PolicyViolation, "The room is no longer available.");
            }
        }
        catch (OperationCanceledException)
        {
            // Request aborted, host shutdown, or the close handshake timed out.
        }
        catch (WebSocketException exception)
        {
            _logger.LogDebug(exception, "WebSocket for player {PlayerId} disconnected.", PlayerId);
        }
        finally
        {
            _connections.Detach(this);
            RequestClose(WebSocketCloseStatus.NormalClosure, "Connection closed.");
            await sendTask.ConfigureAwait(false);
        }
    }

    public void Send(string json)
    {
        if (!_outgoing.Writer.TryWrite(json) && Volatile.Read(ref _closeRequest) is null)
        {
            _logger.LogInformation("Dropping player {PlayerId}: the client does not keep up with events.", PlayerId);
            Interlocked.CompareExchange(
                ref _closeRequest,
                new CloseRequest(WebSocketCloseStatus.PolicyViolation, "The client is too slow."),
                null);
            Abort();
        }
    }

    public void RequestClose(WebSocketCloseStatus status, string reason)
    {
        if (Interlocked.CompareExchange(ref _closeRequest, new CloseRequest(status, reason), null) is null)
        {
            _lifetime.CancelAfter(CloseTimeout);
            _outgoing.Writer.TryComplete();
        }
    }

    private void Abort()
    {
        _outgoing.Writer.TryComplete();
        _lifetime.Cancel();
    }

    private async Task RunSendLoopAsync()
    {
        try
        {
            await foreach (string json in _outgoing.Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                await _webSocket.SendAsync(
                    Encoding.UTF8.GetBytes(json).AsMemory(),
                    WebSocketMessageType.Text,
                    endOfMessage: true,
                    _lifetime.Token).ConfigureAwait(false);
            }

            if (_closeRequest is { } close && _webSocket.State is (WebSocketState.Open or WebSocketState.CloseReceived))
            {
                await _webSocket.CloseOutputAsync(close.Status, close.Reason, _lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogDebug(exception, "Sending to player {PlayerId} stopped.", PlayerId);
            Abort();
        }
    }

    private async Task RunReceiveLoopAsync()
    {
        byte[] buffer = new byte[8192];
        using var message = new MemoryStream();
        while (_webSocket.State is WebSocketState.Open or WebSocketState.CloseSent)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await _webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), _lifetime.Token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    RequestClose(WebSocketCloseStatus.NormalClosure, "Client closed the connection.");
                    return;
                }

                if (result.MessageType != WebSocketMessageType.Text)
                {
                    RequestClose(WebSocketCloseStatus.InvalidMessageType, "Only JSON text messages are supported.");
                    return;
                }

                if (message.Length + result.Count > MaximumMessageBytes)
                {
                    RequestClose(WebSocketCloseStatus.MessageTooBig, "The message exceeds the 64 KiB limit.");
                    return;
                }

                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (Volatile.Read(ref _closeRequest) is not null)
            {
                continue; // Only the close handshake matters now.
            }

            if (!_rateLimiter.TryAcquire())
            {
                RequestClose(WebSocketCloseStatus.PolicyViolation, "Too many messages.");
                return;
            }

            string json;
            try
            {
                json = StrictUtf8.GetString(message.GetBuffer(), 0, checked((int)message.Length));
            }
            catch (DecoderFallbackException)
            {
                RequestClose(WebSocketCloseStatus.InvalidPayloadData, "The message is not valid UTF-8.");
                return;
            }

            Dispatch(json);
        }
    }

    private void Dispatch(string json)
    {
        try
        {
            _connections.Dispatch(this, _serializer.Deserialize(json));
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            if (_serializer.TryGetCommandId(json, out string commandId))
            {
                _connections.RejectMalformed(this, commandId, "INVALID_ENVELOPE", exception.Message);
                return;
            }

            _logger.LogDebug(exception, "Closing an unassociated malformed command from player {PlayerId}.", PlayerId);
            RequestClose(WebSocketCloseStatus.PolicyViolation, "Malformed command envelope.");
        }
    }

    private sealed record CloseRequest(WebSocketCloseStatus Status, string Reason);
}
