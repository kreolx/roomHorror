namespace RoomHorror.Game.Core;

/// <summary>
/// Represents an apartment with exactly three door slots and a finite guaranteed escape route.
/// </summary>
public sealed class ApartmentNode : SectionNode
{
    internal ApartmentNode(
        string id,
        int floorNumber,
        IEnumerable<string> doorEndpointIds,
        int escapeDepth,
        int escapeSlotIndex,
        int branchSlotIndex,
        int entranceSlotIndex,
        string? parentApartmentId)
        : base(id, floorNumber, SectionType.Apartment, doorEndpointIds)
    {
        if (DoorEndpointIds.Count != 3)
        {
            throw new ArgumentException("An apartment requires exactly three door slots.", nameof(doorEndpointIds));
        }

        if (escapeDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(escapeDepth));
        }

        if (!IsValidSlot(entranceSlotIndex) || !IsValidSlot(escapeSlotIndex) || !IsValidSlot(branchSlotIndex) ||
            entranceSlotIndex == escapeSlotIndex || entranceSlotIndex == branchSlotIndex || escapeSlotIndex == branchSlotIndex)
        {
            throw new ArgumentException("Apartment door roles must occupy three distinct slots.");
        }

        EscapeDepth = escapeDepth;
        EscapeSlotIndex = escapeSlotIndex;
        BranchSlotIndex = branchSlotIndex;
        EntranceSlotIndex = entranceSlotIndex;
        ParentApartmentId = parentApartmentId;
    }

    /// <summary>Gets the remaining number of EscapeRoute steps before a stable corridor exit is forced.</summary>
    public int EscapeDepth { get; }

    /// <summary>Gets the index of the mandatory EscapeRoute slot.</summary>
    public int EscapeSlotIndex { get; }

    /// <summary>Gets the index of the optional BranchOrLoop slot.</summary>
    public int BranchSlotIndex { get; }

    /// <summary>Gets the index of the apartment entrance slot.</summary>
    public int EntranceSlotIndex { get; }

    /// <summary>Gets the apartment from which this branch was generated, if any.</summary>
    public string? ParentApartmentId { get; }

    private static bool IsValidSlot(int slotIndex) => slotIndex is >= 0 and < 3;
}
