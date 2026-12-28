namespace RoomHorror.Game.Core;

/// <summary>
/// Classifies a bidirectional connection between two door endpoints.
/// </summary>
public enum LinkKind
{
    /// <summary>A stable connection which is never reassigned by anomalous-door closing.</summary>
    Fixed,

    /// <summary>A corridor/apartment entrance connection reassigned after it fully closes.</summary>
    AnomalousEntry,

    /// <summary>A stable connection between two distant endpoints of one corridor.</summary>
    CorridorLoop,

    /// <summary>A placeholder for a destination which has not been resolved yet.</summary>
    Unresolved
}
