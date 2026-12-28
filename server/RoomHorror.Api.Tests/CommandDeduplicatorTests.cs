using RoomHorror.Api.CommandIdempotency;
using Xunit;

namespace RoomHorror.Api.Tests;

public sealed class CommandDeduplicatorTests
{
    private const string PlayerId = "player-1";

    [Fact]
    public void UnknownCommandIsAMiss()
    {
        var deduplicator = new CommandDeduplicator();
        string commandId = Guid.NewGuid().ToString("D");

        bool found = deduplicator.TryGetOutcome(PlayerId, commandId, out CommandOutcome outcome);

        Assert.False(found);
        Assert.Equal(CommandOutcomeKind.Ignored, outcome.Kind);
        Assert.Null(outcome.ErrorCode);
        Assert.Null(outcome.ErrorMessage);
    }

    [Fact]
    public void OutcomesAreScopedPerPlayer()
    {
        var deduplicator = new CommandDeduplicator();
        string commandId = Guid.NewGuid().ToString("D");
        deduplicator.Remember(PlayerId, commandId, CommandOutcome.Applied());

        Assert.True(deduplicator.TryGetOutcome(PlayerId, commandId, out _));
        Assert.False(deduplicator.TryGetOutcome("player-2", commandId, out _));
    }

    [Fact]
    public void RememberedCommandReturnsSameStoredOutcomeWithoutDoubleApply()
    {
        var deduplicator = new CommandDeduplicator();
        string commandId = Guid.NewGuid().ToString("D");
        CommandOutcome applied = CommandOutcome.Applied();

        deduplicator.Remember(PlayerId, commandId, applied);

        Assert.True(deduplicator.TryGetOutcome(PlayerId, commandId, out CommandOutcome stored));
        Assert.Same(applied, stored);
        Assert.Equal(CommandOutcomeKind.Applied, stored.Kind);

        // A duplicate command delivery must not overwrite the original outcome.
        deduplicator.Remember(PlayerId, commandId, CommandOutcome.Rejected("duplicate", "Already applied."));

        Assert.True(deduplicator.TryGetOutcome(PlayerId, commandId, out CommandOutcome afterDuplicate));
        Assert.Same(applied, afterDuplicate);
        Assert.Equal(CommandOutcomeKind.Applied, afterDuplicate.Kind);
    }

    [Fact]
    public void RejectedOutcomePreservesErrorDetails()
    {
        var deduplicator = new CommandDeduplicator();
        string commandId = Guid.NewGuid().ToString("D");
        CommandOutcome rejected = CommandOutcome.Rejected("door_locked", "The door is locked.");

        deduplicator.Remember(PlayerId, commandId, rejected);

        Assert.True(deduplicator.TryGetOutcome(PlayerId, commandId, out CommandOutcome stored));
        Assert.Equal(CommandOutcomeKind.Rejected, stored.Kind);
        Assert.Equal("door_locked", stored.ErrorCode);
        Assert.Equal("The door is locked.", stored.ErrorMessage);
    }

    [Fact]
    public void VolatileOutcomeIsImmediatelyAvailableWithinRetentionWindow()
    {
        var deduplicator = new CommandDeduplicator();
        string commandId = Guid.NewGuid().ToString("D");
        CommandOutcome ignored = CommandOutcome.Ignored();

        deduplicator.Remember(PlayerId, commandId, ignored, retainForMatch: false);

        Assert.True(deduplicator.TryGetOutcome(PlayerId, commandId, out CommandOutcome stored));
        Assert.Same(ignored, stored);
    }

    [Fact]
    public void RetainForMatchKeepsOutcomeAvailableBeyondVolatileCapacityEviction()
    {
        var deduplicator = new CommandDeduplicator();
        const string matchCommandId = "match-command";
        const int volatileCapacity = 8192;
        CommandOutcome matchOutcome = CommandOutcome.Applied();

        deduplicator.Remember(PlayerId, matchCommandId, matchOutcome, retainForMatch: true);
        for (int i = 0; i <= volatileCapacity; i++)
        {
            deduplicator.Remember(PlayerId, $"volatile-{i}", CommandOutcome.Applied(), retainForMatch: false);
        }

        // The oldest volatile entry is evicted past the 8192-entry volatile window...
        Assert.False(deduplicator.TryGetOutcome(PlayerId, "volatile-0", out _));
        Assert.True(deduplicator.TryGetOutcome(PlayerId, "volatile-1", out _));
        Assert.True(deduplicator.TryGetOutcome(PlayerId, $"volatile-{volatileCapacity}", out _));

        // ...while the match-scoped outcome is retained.
        Assert.True(deduplicator.TryGetOutcome(PlayerId, matchCommandId, out CommandOutcome storedMatchOutcome));
        Assert.Same(matchOutcome, storedMatchOutcome);
    }

    [Fact]
    public void VolatileEntriesDoNotEvictEachOtherBelowCapacity()
    {
        var deduplicator = new CommandDeduplicator();
        const int volatileCapacity = 8192;

        for (int i = 0; i < volatileCapacity; i++)
        {
            deduplicator.Remember(PlayerId, $"volatile-{i}", CommandOutcome.Applied(), retainForMatch: false);
        }

        Assert.True(deduplicator.TryGetOutcome(PlayerId, "volatile-0", out _));
        Assert.True(deduplicator.TryGetOutcome(PlayerId, $"volatile-{volatileCapacity - 1}", out _));
    }

    [Fact]
    public void RememberThrowsForNullOutcome()
    {
        var deduplicator = new CommandDeduplicator();

        Assert.Throws<ArgumentNullException>(() =>
            deduplicator.Remember(PlayerId, Guid.NewGuid().ToString("D"), null!));
    }
}
