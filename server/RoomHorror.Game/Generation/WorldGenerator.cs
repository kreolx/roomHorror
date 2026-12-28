using System.Globalization;
using System.Numerics;
using System.Text;
using RoomHorror.Game.Core;
using ElevatorModel = RoomHorror.Game.Core.Elevator;

namespace RoomHorror.Game.Generation;

/// <summary>Configures deterministic lazy world generation.</summary>
public sealed record WorldGenerationConfig
{
    /// <summary>Gets the number of side-door slots in a corridor.</summary>
    public int CorridorDoorCount { get; init; } = 20;

    /// <summary>Gets the number of side-door slots on each corridor side.</summary>
    public int CorridorDoorsPerSide { get; init; } = 10;

    /// <summary>Gets the inclusive minimum initial apartment escape depth.</summary>
    public int MinEscapeDepth { get; init; } = 2;

    /// <summary>Gets the inclusive maximum initial apartment escape depth.</summary>
    public int MaxEscapeDepth { get; init; } = 6;

    /// <summary>Gets the baseline corridor probability reserved for balance tuning. M0 uses bounded escape depths.</summary>
    public double BaseCorridorChance { get; init; } = 0.05d;

    /// <summary>Gets the probability that an optional branch loops to an existing compatible apartment.</summary>
    public double LoopChance { get; init; } = 0.25d;

    /// <summary>Gets the active-server-section streaming budget; it does not cap the compact graph.</summary>
    public int MaxActiveServerSections { get; init; } = 64;

    /// <summary>Gets the generation algorithm version persisted with a match.</summary>
    public int GenerationVersion { get; init; } = 1;
}

/// <summary>Signals that the generator cannot preserve the finite stable-path-to-corridor invariant.</summary>
public sealed class GenerationInvariantViolation : InvalidOperationException
{
    /// <summary>Initializes a new invariant violation.</summary>
    /// <param name="message">A description of the violated generation invariant.</param>
    public GenerationInvariantViolation(string message) : base(message) { }
}

/// <summary>
/// Lazily creates corridors, apartments, stable escape routes, anomalous entries, and optional loops.
/// All choices are derived from the session seed with FNV-1a 64-bit hashing.
/// </summary>
public sealed class WorldGenerator
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>Initializes a new generator.</summary>
    /// <param name="config">The generation settings, or <see langword="null"/> to use defaults.</param>
    public WorldGenerator(WorldGenerationConfig? config = null)
    {
        Config = config ?? new WorldGenerationConfig();
        ValidateConfig(Config);
    }

    /// <summary>Gets the validated generation settings.</summary>
    public WorldGenerationConfig Config { get; }

    /// <summary>Lazily creates a floor corridor, including its elevator and stable same-corridor loop.</summary>
    /// <param name="session">The session world to populate.</param>
    /// <param name="floorNumber">The one-based floor number.</param>
    /// <returns>The existing or newly created corridor.</returns>
    public CorridorNode EnsureFloor(WorldGraph session, int floorNumber)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (floorNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(floorNumber), "Floor numbers start at one.");
        }

        if (session.Floors.TryGetValue(floorNumber, out CorridorNode? existing))
        {
            return existing;
        }

        string corridorId = string.Create(CultureInfo.InvariantCulture, $"corridor:{floorNumber}");
        string elevatorId = string.Create(CultureInfo.InvariantCulture, $"corridor:{floorNumber}:elevator");
        var elevator = new ElevatorModel(elevatorId, floorNumber, floorNumber < session.StartFloor, floorNumber > 1);
        var endpointIds = new List<string>(Config.CorridorDoorCount);
        var endpoints = new List<DoorEndpoint>(Config.CorridorDoorCount);

        for (int index = 0; index < Config.CorridorDoorCount; index++)
        {
            string endpointId = string.Create(CultureInfo.InvariantCulture, $"corridor:{floorNumber}:side:{index}");
            bool rightSide = index >= Config.CorridorDoorsPerSide;
            int indexOnSide = rightSide ? index - Config.CorridorDoorsPerSide : index;
            float x = rightSide ? 2f : -2f;
            float z = (indexOnSide - ((Config.CorridorDoorsPerSide - 1) / 2f)) * 3f;
            Quaternion rotation = rightSide ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) : Quaternion.Identity;
            var endpoint = new DoorEndpoint(
                endpointId,
                corridorId,
                new WorldPosition(corridorId, new Vector3(x, 0f, z), rotation));
            endpointIds.Add(endpointId);
            endpoints.Add(endpoint);
        }

        var corridor = new CorridorNode(corridorId, floorNumber, endpointIds, elevator, floorNumber == 1);
        session.Floors.Add(floorNumber, corridor);
        session.Sections.Add(corridor.Id, corridor);
        foreach (DoorEndpoint endpoint in endpoints)
        {
            session.Endpoints.Add(endpoint.Id, endpoint);
        }

        int loopSlot = RandomInt(session, 0, endpoints.Count - 1, "corridor-loop", corridorId);
        int oppositeSideStart = loopSlot < Config.CorridorDoorsPerSide ? Config.CorridorDoorsPerSide : 0;
        int distantSlot = oppositeSideStart + RandomInt(
            session, 0, Config.CorridorDoorsPerSide - 1, "corridor-loop-target", corridorId,
            loopSlot.ToString(CultureInfo.InvariantCulture));
        DoorEndpoint loopA = endpoints[loopSlot];
        DoorEndpoint loopB = endpoints[distantSlot];
        loopA.Purpose = DoorPurpose.CorridorLoop;
        loopB.Purpose = DoorPurpose.CorridorLoop;
        CreateLink(session, loopA, loopB, LinkKind.CorridorLoop, "corridor-loop");
        return corridor;
    }

    /// <summary>Creates (or returns an identically sourced) three-slot apartment.</summary>
    /// <param name="session">The session world to populate.</param>
    /// <param name="floorNumber">The one-based floor number.</param>
    /// <param name="sourceSeed">Stable source material, normally an endpoint identifier and resolution version.</param>
    /// <param name="escapeDepth">The finite number of EscapeRoute steps before an exit is forced.</param>
    /// <returns>The generated apartment.</returns>
    public ApartmentNode CreateApartment(WorldGraph session, int floorNumber, string sourceSeed, int escapeDepth)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceSeed);
        return CreateApartmentCore(session, floorNumber, sourceSeed, escapeDepth, null);
    }

    /// <summary>Resolves an unconnected endpoint according to its generation purpose.</summary>
    /// <param name="session">The session world containing the endpoint.</param>
    /// <param name="endpoint">The endpoint to resolve.</param>
    /// <returns>The existing or newly created bidirectional link.</returns>
    public DoorLink ResolveDoor(WorldGraph session, DoorEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!session.Endpoints.TryGetValue(endpoint.Id, out DoorEndpoint? stored) || !ReferenceEquals(stored, endpoint))
        {
            throw new ArgumentException("The endpoint must belong to the supplied session graph.", nameof(endpoint));
        }

        if (endpoint.LinkId is not null)
        {
            return session.Links[endpoint.LinkId];
        }

        return endpoint.Purpose switch
        {
            DoorPurpose.CorridorLoop => throw new GenerationInvariantViolation(
                $"Corridor loop endpoint '{endpoint.Id}' is unresolved; its fixed target is missing."),
            DoorPurpose.AnomalousEntry => ResolveAnomalousEntry(session, endpoint),
            DoorPurpose.EscapeRoute => ResolveEscapeRoute(session, endpoint),
            DoorPurpose.BranchOrLoop => ResolveBranchOrLoop(session, endpoint),
            DoorPurpose.Fixed => throw new GenerationInvariantViolation($"Fixed endpoint '{endpoint.Id}' has no stable target."),
            _ => throw new GenerationInvariantViolation($"Unknown door purpose '{endpoint.Purpose}'."),
        };
    }

    private DoorLink ResolveAnomalousEntry(WorldGraph session, DoorEndpoint endpoint)
    {
        SectionNode sourceSection = session.Sections[endpoint.SectionId];
        CorridorNode corridor = EnsureFloor(session, sourceSection.FloorNumber);
        string source = ResolutionSource(endpoint);
        int depth = RandomInt(session, Config.MinEscapeDepth, Config.MaxEscapeDepth, "escape-depth", source);
        string? parentId = sourceSection is ApartmentNode sourceApartment ? sourceApartment.Id : null;
        ApartmentNode apartment = CreateApartmentCore(session, corridor.FloorNumber, source, depth, parentId);
        DoorEndpoint entrance = GetEndpoint(session, apartment, apartment.EntranceSlotIndex);
        return CreateLink(session, endpoint, entrance, LinkKind.AnomalousEntry, "anomalous-entry");
    }

    private DoorLink ResolveEscapeRoute(WorldGraph session, DoorEndpoint endpoint)
    {
        if (session.Sections[endpoint.SectionId] is not ApartmentNode apartment)
        {
            throw new GenerationInvariantViolation($"EscapeRoute endpoint '{endpoint.Id}' is not in an apartment.");
        }

        if (apartment.EscapeDepth <= 0)
        {
            return CreateStableExit(session, apartment, endpoint);
        }

        ApartmentNode child = CreateApartmentCore(
            session, apartment.FloorNumber, ResolutionSource(endpoint), apartment.EscapeDepth - 1, apartment.Id);
        DoorEndpoint childEntrance = GetEndpoint(session, child, child.EntranceSlotIndex);
        return CreateLink(session, endpoint, childEntrance, LinkKind.Fixed, "escape-route");
    }

    private DoorLink ResolveBranchOrLoop(WorldGraph session, DoorEndpoint endpoint)
    {
        if (session.Sections[endpoint.SectionId] is not ApartmentNode apartment)
        {
            throw new GenerationInvariantViolation($"BranchOrLoop endpoint '{endpoint.Id}' is not in an apartment.");
        }

        string source = ResolutionSource(endpoint);
        if (RandomUnit(session, "branch-loop-roll", source) < Config.LoopChance)
        {
            DoorEndpoint? target = FindCompatibleLoopTarget(session, apartment, source);
            if (target is not null)
            {
                return CreateLink(session, endpoint, target, LinkKind.Fixed, "apartment-loop");
            }
        }

        ApartmentNode child = CreateApartmentCore(
            session, apartment.FloorNumber, source, apartment.EscapeDepth, apartment.Id);
        DoorEndpoint childEntrance = GetEndpoint(session, child, child.EntranceSlotIndex);
        return CreateLink(session, endpoint, childEntrance, LinkKind.Fixed, "branch");
    }

    private DoorLink CreateStableExit(WorldGraph session, ApartmentNode apartment, DoorEndpoint endpoint)
    {
        CorridorNode corridor = EnsureFloor(session, apartment.FloorNumber);
        DoorEndpoint? freeCorridorSlot = corridor.DoorEndpointIds
            .Select(id => session.Endpoints[id])
            .FirstOrDefault(candidate => candidate.LinkId is null && candidate.Purpose == DoorPurpose.AnomalousEntry);
        if (freeCorridorSlot is not null)
        {
            freeCorridorSlot.Purpose = DoorPurpose.Fixed;
            freeCorridorSlot.Revision++;
            return CreateLink(session, endpoint, freeCorridorSlot, LinkKind.Fixed, "stable-corridor-exit");
        }

        ApartmentNode? bestApartment = null;
        DoorEndpoint? bestEndpoint = null;
        int bestDistance = int.MaxValue;
        foreach (ApartmentNode candidate in session.Sections.Values.OfType<ApartmentNode>()
                     .Where(candidate => candidate.FloorNumber == apartment.FloorNumber)
                     .OrderBy(candidate => candidate.Id, StringComparer.Ordinal))
        {
            if (candidate.Id == apartment.Id || IsDescendantOf(session, candidate, apartment.Id))
            {
                continue;
            }

            DoorEndpoint? target = GetAvailableNonEscapeEndpoint(session, candidate);
            if (target is not null && TryGetProvenStableDistance(session, candidate, out int distance) && distance < bestDistance)
            {
                bestApartment = candidate;
                bestEndpoint = target;
                bestDistance = distance;
            }
        }

        if (bestApartment is null || bestEndpoint is null)
        {
            throw new GenerationInvariantViolation(
                $"Cannot create a stable exit for apartment '{apartment.Id}': corridor slots are full and no " +
                "non-descendant apartment with a proven stable corridor path and a free compatible endpoint exists.");
        }

        return CreateLink(session, endpoint, bestEndpoint, LinkKind.Fixed, "stable-apartment-exit");
    }

    private DoorEndpoint? FindCompatibleLoopTarget(WorldGraph session, ApartmentNode sourceApartment, string source)
    {
        return session.Sections.Values.OfType<ApartmentNode>()
            .Where(candidate => candidate.FloorNumber == sourceApartment.FloorNumber && candidate.Id != sourceApartment.Id)
            .Select(candidate => GetAvailableNonEscapeEndpoint(session, candidate))
            .Where(candidate => candidate is not null).Select(candidate => candidate!)
            .OrderBy(candidate => HashParts(session, "loop-choice", source, candidate.Id))
            .ThenBy(candidate => candidate.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    private static DoorEndpoint? GetAvailableNonEscapeEndpoint(WorldGraph session, ApartmentNode apartment)
    {
        return apartment.DoorEndpointIds.Select((id, index) => (Endpoint: session.Endpoints[id], Index: index))
            .Where(slot => slot.Endpoint.LinkId is null &&
                (slot.Endpoint.Purpose == DoorPurpose.BranchOrLoop || slot.Endpoint.Purpose == DoorPurpose.AnomalousEntry))
            .OrderBy(slot => slot.Endpoint.Purpose == DoorPurpose.BranchOrLoop ? 0 : 1)
            .ThenBy(slot => slot.Index).Select(slot => slot.Endpoint).FirstOrDefault();
    }

    private static bool TryGetProvenStableDistance(WorldGraph session, ApartmentNode start, out int distance)
    {
        distance = 0;
        ApartmentNode current = start;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(current.Id))
        {
            DoorEndpoint escape = GetEndpoint(session, current, current.EscapeSlotIndex);
            if (escape.LinkId is null || !session.Links.TryGetValue(escape.LinkId, out DoorLink? link) || link.Kind != LinkKind.Fixed)
            {
                return false;
            }

            DoorEndpoint other = session.GetOtherEndpoint(link, escape.Id);
            distance++;
            SectionNode nextSection = session.Sections[other.SectionId];
            if (nextSection is CorridorNode)
            {
                return true;
            }

            if (nextSection is not ApartmentNode nextApartment)
            {
                return false;
            }

            current = nextApartment;
        }

        return false;
    }

    private static bool IsDescendantOf(WorldGraph session, ApartmentNode candidate, string ancestorId)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? parentId = candidate.ParentApartmentId;
        while (parentId is not null)
        {
            if (parentId == ancestorId || !visited.Add(parentId) ||
                !session.Sections.TryGetValue(parentId, out SectionNode? parentSection) ||
                parentSection is not ApartmentNode parent)
            {
                // Unknown or cyclic ancestry is conservatively treated as a descendant.
                return true;
            }

            parentId = parent.ParentApartmentId;
        }

        return false;
    }

    private ApartmentNode CreateApartmentCore(
        WorldGraph session, int floorNumber, string sourceSeed, int escapeDepth, string? parentApartmentId)
    {
        if (floorNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(floorNumber));
        }

        if (escapeDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(escapeDepth));
        }

        EnsureFloor(session, floorNumber);
        string hash = HashParts(session, "apartment-id", floorNumber.ToString(CultureInfo.InvariantCulture), sourceSeed)
            .ToString("x16", CultureInfo.InvariantCulture);
        string apartmentId = string.Create(CultureInfo.InvariantCulture, $"apartment:{floorNumber}:{hash}");
        if (session.Sections.TryGetValue(apartmentId, out SectionNode? existing))
        {
            if (existing is ApartmentNode existingApartment && existingApartment.EscapeDepth == escapeDepth)
            {
                return existingApartment;
            }

            throw new GenerationInvariantViolation($"Apartment identifier collision or depth mismatch at '{apartmentId}'.");
        }

        int escapeSlot = RandomInt(session, 1, 2, "apartment-escape-slot", apartmentId, sourceSeed);
        int branchSlot = escapeSlot == 1 ? 2 : 1;
        const int entranceSlot = 0;
        var endpointIds = new List<string>(3);
        var endpoints = new List<DoorEndpoint>(3);
        for (int index = 0; index < 3; index++)
        {
            string endpointId = string.Create(CultureInfo.InvariantCulture, $"{apartmentId}:door:{index}");
            DoorPurpose purpose = index == entranceSlot ? DoorPurpose.AnomalousEntry
                : index == escapeSlot ? DoorPurpose.EscapeRoute : DoorPurpose.BranchOrLoop;
            Vector3 position = index switch
            {
                0 => new Vector3(-2.5f, 0f, 0f),
                1 => new Vector3(0f, 0f, 2.5f),
                _ => new Vector3(2.5f, 0f, 0f),
            };
            Quaternion rotation = index switch
            {
                1 => Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f),
                2 => Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI),
                _ => Quaternion.Identity,
            };
            var endpoint = new DoorEndpoint(endpointId, apartmentId, new WorldPosition(apartmentId, position, rotation), purpose);
            endpointIds.Add(endpointId);
            endpoints.Add(endpoint);
        }

        var apartment = new ApartmentNode(
            apartmentId, floorNumber, endpointIds, escapeDepth, escapeSlot, branchSlot, entranceSlot, parentApartmentId);
        session.Sections.Add(apartment.Id, apartment);
        foreach (DoorEndpoint endpoint in endpoints)
        {
            session.Endpoints.Add(endpoint.Id, endpoint);
        }

        return apartment;
    }

    private static DoorEndpoint GetEndpoint(WorldGraph session, ApartmentNode apartment, int slotIndex) =>
        session.Endpoints[apartment.DoorEndpointIds[slotIndex]];

    private static string ResolutionSource(DoorEndpoint endpoint) =>
        string.Create(CultureInfo.InvariantCulture, $"{endpoint.Id}#{endpoint.ResolutionVersion}");

    private DoorLink CreateLink(
        WorldGraph session, DoorEndpoint endpointA, DoorEndpoint endpointB, LinkKind kind, string purpose)
    {
        if (endpointA.LinkId is not null || endpointB.LinkId is not null)
        {
            throw new GenerationInvariantViolation(
                $"Cannot replace an existing door link while creating '{purpose}' from '{endpointA.Id}' to '{endpointB.Id}'.");
        }

        string linkHash = HashParts(session, "link-id", purpose, endpointA.Id,
                endpointA.ResolutionVersion.ToString(CultureInfo.InvariantCulture), endpointB.Id,
                endpointB.ResolutionVersion.ToString(CultureInfo.InvariantCulture), kind.ToString())
            .ToString("x16", CultureInfo.InvariantCulture);
        string linkId = $"link:{linkHash}";
        var link = new DoorLink(linkId, endpointA.Id, endpointB.Id, kind) { Revision = 1 };
        session.Links.Add(link.Id, link);
        endpointA.LinkId = link.Id;
        endpointA.Revision++;
        endpointB.LinkId = link.Id;
        endpointB.Revision++;
        return link;
    }

    private int RandomInt(WorldGraph session, int minimum, int maximum, params string[] parts)
    {
        if (maximum < minimum)
        {
            throw new ArgumentOutOfRangeException(nameof(maximum));
        }

        ulong range = (ulong)((long)maximum - minimum + 1L);
        ulong value = HashParts(session, parts) % range;
        return checked((int)(minimum + (long)value));
    }

    private double RandomUnit(WorldGraph session, params string[] parts) =>
        (HashParts(session, parts) >> 11) * (1d / (1UL << 53));

    private ulong HashParts(WorldGraph session, params string[] parts)
    {
        ulong hash = AddUtf8(FnvOffsetBasis, session.Seed.ToString(CultureInfo.InvariantCulture));
        hash = AddByte(hash, 0x1f);
        hash = AddUtf8(hash, Config.GenerationVersion.ToString(CultureInfo.InvariantCulture));
        foreach (string part in parts)
        {
            hash = AddByte(hash, 0x1f);
            hash = AddUtf8(hash, part);
        }

        return hash;
    }

    private static ulong AddUtf8(ulong hash, string value)
    {
        foreach (byte valueByte in Encoding.UTF8.GetBytes(value))
        {
            hash = AddByte(hash, valueByte);
        }

        return hash;
    }

    private static ulong AddByte(ulong hash, byte value)
    {
        unchecked
        {
            return (hash ^ value) * FnvPrime;
        }
    }

    private static void ValidateConfig(WorldGenerationConfig config)
    {
        if (config.CorridorDoorCount < 2 || config.CorridorDoorCount % 2 != 0 ||
            config.CorridorDoorsPerSide < 1 || config.CorridorDoorCount != config.CorridorDoorsPerSide * 2)
        {
            throw new ArgumentException("CorridorDoorCount must equal twice a positive CorridorDoorsPerSide and be at least two.", nameof(config));
        }

        if (config.MinEscapeDepth < 0 || config.MaxEscapeDepth < config.MinEscapeDepth)
        {
            throw new ArgumentException("Escape depths must satisfy 0 <= MinEscapeDepth <= MaxEscapeDepth.", nameof(config));
        }

        if (!IsProbability(config.BaseCorridorChance) || !IsProbability(config.LoopChance))
        {
            throw new ArgumentException("Generation probabilities must be finite values in [0, 1].", nameof(config));
        }

        if (config.MaxActiveServerSections < 1 || config.GenerationVersion < 1)
        {
            throw new ArgumentException("Section budget and GenerationVersion must be positive.", nameof(config));
        }
    }

    private static bool IsProbability(double value) => double.IsFinite(value) && value is >= 0d and <= 1d;
}
