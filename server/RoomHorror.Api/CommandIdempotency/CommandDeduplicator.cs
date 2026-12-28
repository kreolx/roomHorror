namespace RoomHorror.Api.CommandIdempotency;

public enum CommandOutcomeKind
{
    Applied,
    Ignored,
    Rejected
}

public sealed record CommandOutcome(
    CommandOutcomeKind Kind,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static CommandOutcome Applied() => new(CommandOutcomeKind.Applied);

    public static CommandOutcome Ignored() => new(CommandOutcomeKind.Ignored);

    public static CommandOutcome Rejected(string code, string message) =>
        new(CommandOutcomeKind.Rejected, code, message);
}

/// <summary>
/// Stores command IDs in a player/match scope. One-shot outcomes live for the match;
/// high-frequency movement IDs use a bounded five-minute reconnect window.
/// </summary>
public sealed class CommandDeduplicator
{
    private const int MaxVolatileCommandsPerPlayer = 8192;
    private static readonly TimeSpan VolatileRetention = TimeSpan.FromMinutes(5);
    private readonly object _gate = new();
    private readonly Dictionary<string, PlayerCommands> _players = new(StringComparer.Ordinal);

    public bool TryGetOutcome(string playerId, string commandId, out CommandOutcome outcome)
    {
        lock (_gate)
        {
            outcome = CommandOutcome.Ignored();
            if (!_players.TryGetValue(playerId, out PlayerCommands? commands) ||
                !commands.Outcomes.TryGetValue(commandId, out CommandEntry? entry))
            {
                return false;
            }

            if (!entry.RetainForMatch && DateTimeOffset.UtcNow - entry.RecordedAtUtc > VolatileRetention)
            {
                commands.Outcomes.Remove(commandId);
                return false;
            }

            outcome = entry.Outcome;
            return true;
        }
    }

    public void Remember(
        string playerId,
        string commandId,
        CommandOutcome outcome,
        bool retainForMatch = true)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        lock (_gate)
        {
            if (!_players.TryGetValue(playerId, out PlayerCommands? commands))
            {
                commands = new PlayerCommands();
                _players.Add(playerId, commands);
            }

            if (commands.Outcomes.ContainsKey(commandId))
            {
                return;
            }

            commands.Outcomes.Add(commandId, new CommandEntry(commandId, outcome, DateTimeOffset.UtcNow, retainForMatch));
            if (retainForMatch)
            {
                return;
            }

            CommandEntry entry = commands.Outcomes[commandId];
            commands.VolatileEntries.Enqueue(entry);
            commands.VolatileCount++;
            while (commands.VolatileCount > MaxVolatileCommandsPerPlayer && commands.VolatileEntries.Count > 0)
            {
                CommandEntry oldest = commands.VolatileEntries.Dequeue();
                if (commands.Outcomes.TryGetValue(oldest.CommandId, out CommandEntry? current) && ReferenceEquals(current, oldest))
                {
                    commands.Outcomes.Remove(oldest.CommandId);
                }

                commands.VolatileCount--;
            }
        }
    }

    private sealed class PlayerCommands
    {
        public Dictionary<string, CommandEntry> Outcomes { get; } = new(StringComparer.Ordinal);
        public Queue<CommandEntry> VolatileEntries { get; } = new();
        public int VolatileCount { get; set; }
    }

    private sealed record CommandEntry(
        string CommandId,
        CommandOutcome Outcome,
        DateTimeOffset RecordedAtUtc,
        bool RetainForMatch);
}
