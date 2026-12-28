using System.Text.Json;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Core;
using Xunit;

namespace RoomHorror.Api.Tests;

public sealed class EnvelopeSerializerTests
{
    private readonly EnvelopeSerializer _serializer = new();

    [Fact]
    public void SerializeProducesCamelCaseJsonWithPascalCaseEnumAndOmitsNullEnvelopeRevision()
    {
        var envelope = new ServerEventEnvelope<DoorStatePayload>
        {
            ProtocolVersion = ProtocolConstants.Version,
            Type = "door.state",
            MatchId = "match-123",
            ServerTick = 42,
            Sequence = 7,
            Revision = null,
            Payload = new DoorStatePayload
            {
                EndpointId = "d1",
                State = DoorState.Open,
                Revision = 3,
                LinkId = null
            }
        };

        string json = _serializer.Serialize(envelope);

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.Equal(1, root.GetProperty("protocolVersion").GetInt32());
        Assert.Equal("door.state", root.GetProperty("type").GetString());
        Assert.Equal("match-123", root.GetProperty("matchId").GetString());
        Assert.Equal(42, root.GetProperty("serverTick").GetInt64());
        Assert.Equal(7, root.GetProperty("sequence").GetInt64());
        Assert.False(root.TryGetProperty("revision", out _));
        Assert.False(root.TryGetProperty("ProtocolVersion", out _));

        JsonElement payload = root.GetProperty("payload");
        Assert.Equal("d1", payload.GetProperty("endpointId").GetString());
        Assert.Equal("Open", payload.GetProperty("state").GetString());
        Assert.Equal(3, payload.GetProperty("revision").GetInt64());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("linkId").ValueKind);
    }

    [Fact]
    public void SerializeOmitsRevisionEntirelyWhenEnvelopeRevisionIsNullAndPayloadHasNoRevision()
    {
        var envelope = new ServerEventEnvelope<PlayerEscapedPayload>
        {
            ProtocolVersion = ProtocolConstants.Version,
            Type = "player.escaped",
            MatchId = "match-123",
            ServerTick = 10,
            Sequence = 2,
            Revision = null,
            Payload = new PlayerEscapedPayload { PlayerId = "p1" }
        };

        string json = _serializer.Serialize(envelope);

        Assert.DoesNotContain("\"revision\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SerializeIncludesEnvelopeRevisionWhenSet()
    {
        var envelope = new ServerEventEnvelope<EmptyPayload>
        {
            ProtocolVersion = ProtocolConstants.Version,
            Type = "match.snapshot",
            MatchId = "match-123",
            ServerTick = 99,
            Sequence = 12,
            Revision = 5,
            Payload = new EmptyPayload()
        };

        string json = _serializer.Serialize(envelope);

        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(5, document.RootElement.GetProperty("revision").GetInt64());
    }

    [Fact]
    public void DeserializeReadsClientCommandEnvelope()
    {
        string commandId = Guid.NewGuid().ToString("D");
        string json = $$"""{ "protocolVersion": 1, "type": "door.interact", "commandId": "{{commandId}}", "payload": { "endpointId": "d1", "action": "open" } }""";

        MessageEnvelope envelope = _serializer.Deserialize(json);

        Assert.Equal(1, envelope.ProtocolVersion);
        Assert.Equal("door.interact", envelope.Type);
        Assert.Equal(commandId, envelope.CommandId);
        Assert.Equal(JsonValueKind.Object, envelope.Payload.ValueKind);
    }

    [Fact]
    public void DeserializePayloadReadsDoorInteractPayload()
    {
        string commandId = Guid.NewGuid().ToString("D");
        string json = $$"""{ "protocolVersion": 1, "type": "door.interact", "commandId": "{{commandId}}", "payload": { "endpointId": "d1", "action": "open" } }""";
        MessageEnvelope envelope = _serializer.Deserialize(json);

        DoorInteractPayload payload = _serializer.DeserializePayload<DoorInteractPayload>(envelope);

        Assert.Equal("d1", payload.EndpointId);
        Assert.Equal("open", payload.Action);
    }

    [Fact]
    public void DeserializePayloadThrowsForNonObjectPayload()
    {
        string json = """{ "protocolVersion": 1, "type": "door.interact", "payload": 5 }""";
        MessageEnvelope envelope = _serializer.Deserialize(json);

        Assert.Throws<JsonException>(() => _serializer.DeserializePayload<DoorInteractPayload>(envelope));
    }

    [Fact]
    public void TryGetCommandIdReturnsTrueForValidUuid()
    {
        string commandId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        string json = $$"""{ "protocolVersion": 1, "type": "door.interact", "commandId": "{{commandId}}", "payload": {} }""";

        bool found = _serializer.TryGetCommandId(json, out string extractedId);

        Assert.True(found);
        Assert.Equal(commandId, extractedId);
    }

    [Theory]
    [InlineData("""{ "protocolVersion": 1, "type": "door.interact", "payload": {} }""")]
    [InlineData("""{ "protocolVersion": 1, "type": "door.interact", "commandId": "not-a-guid", "payload": {} }""")]
    [InlineData("""{ "protocolVersion": 1, "type": "door.interact", "commandId": "", "payload": {} }""")]
    [InlineData("""{ "protocolVersion": 1, "type": "door.interact", "commandId": null, "payload": {} }""")]
    [InlineData("""{ "protocolVersion": 1, "type": "door.interact", "commandId": 123, "payload": {} }""")]
    [InlineData("{ not valid json")]
    public void TryGetCommandIdReturnsFalseForMissingOrMalformedCommandId(string json)
    {
        bool found = _serializer.TryGetCommandId(json, out string extractedId);

        Assert.False(found);
        Assert.Equal(string.Empty, extractedId);
    }

    [Fact]
    public void DeserializeThrowsOnUnknownTopLevelField()
    {
        string commandId = Guid.NewGuid().ToString("D");
        string json = $$"""{ "protocolVersion": 1, "type": "door.interact", "commandId": "{{commandId}}", "payload": { "endpointId": "d1", "action": "open" }, "unexpectedField": true }""";

        Assert.Throws<JsonException>(() => _serializer.Deserialize(json));
    }

    [Fact]
    public void DeserializePayloadThrowsOnUnknownPayloadField()
    {
        string json = """{ "protocolVersion": 1, "type": "door.interact", "payload": { "endpointId": "d1", "action": "open", "extra": 1 } }""";
        MessageEnvelope envelope = _serializer.Deserialize(json);

        Assert.Throws<JsonException>(() => _serializer.DeserializePayload<DoorInteractPayload>(envelope));
    }
}
