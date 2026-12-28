using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomHorror.Api.Protocol;

public sealed class EnvelopeSerializer
{
    private readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() }
    };

    public JsonSerializerOptions Options => _options;

    public string Serialize<TPayload>(ServerEventEnvelope<TPayload> envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.Serialize(envelope, _options);
    }

    public MessageEnvelope Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<MessageEnvelope>(json, _options)
            ?? throw new JsonException("The message envelope is empty.");
    }

    public TPayload DeserializePayload<TPayload>(MessageEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Payload.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("The command payload must be a JSON object.");
        }

        return envelope.Payload.Deserialize<TPayload>(_options)
            ?? throw new JsonException("The command payload is empty.");
    }

    public bool TryGetCommandId(string json, out string commandId)
    {
        commandId = string.Empty;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("commandId", out JsonElement idElement) ||
                idElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            string? candidate = idElement.GetString();
            if (!Guid.TryParse(candidate, out _))
            {
                return false;
            }

            commandId = candidate!;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
