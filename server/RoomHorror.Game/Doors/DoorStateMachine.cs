using System.Numerics;
using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Doors;

/// <summary>Identifies a requested door interaction.</summary>
public enum DoorInteraction
{
    /// <summary>Open a closed door or cancel an in-progress or blocked close.</summary>
    Open,

    /// <summary>Start closing a fully open door.</summary>
    Close
}

/// <summary>
/// Represents a server-authoritative upright character capsule. Position is the bottom center of the capsule.
/// </summary>
public sealed record BlockingBody
{
    /// <summary>Initializes a new blocking capsule.</summary>
    /// <param name="sectionId">The section containing the capsule.</param>
    /// <param name="position">The capsule bottom-center position in section-local coordinates.</param>
    /// <param name="radius">The positive capsule radius.</param>
    /// <param name="height">The positive capsule height.</param>
    public BlockingBody(string sectionId, Vector3 position, float radius, float height)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        if (!float.IsFinite(radius) || radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        if (!float.IsFinite(height) || height <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
        {
            throw new ArgumentException("Capsule coordinates must be finite.", nameof(position));
        }

        SectionId = sectionId;
        Position = position;
        Radius = radius;
        Height = height;
    }

    /// <summary>Gets the section containing the capsule.</summary>
    public string SectionId { get; }

    /// <summary>Gets the capsule bottom-center position.</summary>
    public Vector3 Position { get; }

    /// <summary>Gets the capsule radius.</summary>
    public float Radius { get; }

    /// <summary>Gets the capsule height.</summary>
    public float Height { get; }
}

/// <summary>
/// Implements the authoritative, server-timed door finite state machine and exactly-once anomalous unlink commits.
/// The two endpoints of a link are two sides of one physical door: they always share a state, a timer and blockers.
/// </summary>
public sealed class DoorStateMachine
{
    private readonly WorldGraph _world;
    private readonly WorldGenerator _generator;
    private readonly Func<IEnumerable<BlockingBody>> _blockingBodies;

    // Time spent in the current state, for every link whose door is not Closed.
    private readonly Dictionary<string, TimeSpan> _phaseElapsed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _changedEndpointIds = new(StringComparer.Ordinal);

    /// <summary>Initializes a new door state machine.</summary>
    /// <param name="world">The authoritative session graph.</param>
    /// <param name="generator">The lazy door resolver, or <see langword="null"/> for default settings.</param>
    /// <param name="blockingBodies">A provider of current authoritative character capsules.</param>
    /// <param name="animationDuration">The server-side opening/closing animation duration; defaults to 0.5 seconds.</param>
    public DoorStateMachine(
        WorldGraph world,
        WorldGenerator? generator = null,
        Func<IEnumerable<BlockingBody>>? blockingBodies = null,
        TimeSpan? animationDuration = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        _world = world;
        _generator = generator ?? new WorldGenerator();
        _blockingBodies = blockingBodies ?? (() => Array.Empty<BlockingBody>());
        AnimationDuration = animationDuration ?? TimeSpan.FromSeconds(0.5d);
        if (AnimationDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(animationDuration), "Animation duration must be positive.");
        }
    }

    /// <summary>Gets the fixed delay between reaching Open and starting automatic close.</summary>
    public static TimeSpan AutoCloseDelay { get; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets the server-side opening and closing animation duration.</summary>
    public TimeSpan AnimationDuration { get; }

    /// <summary>Gets the local doorway width used by capsule overlap tests.</summary>
    public const float DoorwayWidth = 1f;

    /// <summary>Gets the local doorway height used by capsule overlap tests.</summary>
    public const float DoorwayHeight = 2.2f;

    /// <summary>Gets the half-depth tolerance around the doorway plane.</summary>
    public const float DoorwayDepthTolerance = 0.15f;

    /// <summary>Applies an open or close interaction to a door, from either side.</summary>
    /// <param name="endpointId">The endpoint identifier.</param>
    /// <param name="interaction">The requested interaction.</param>
    /// <returns><see langword="true"/> when the request caused a state transition; otherwise <see langword="false"/>.</returns>
    public bool Interact(string endpointId, DoorInteraction interaction)
    {
        DoorEndpoint endpoint = GetEndpoint(endpointId);
        switch (interaction)
        {
            case DoorInteraction.Open when endpoint.State == DoorState.Closed:
                Transition(_generator.ResolveDoor(_world, endpoint), DoorState.Opening);
                return true;

            case DoorInteraction.Open when endpoint.State is DoorState.Closing or DoorState.Blocked:
                // Deliberately do not resolve here: reopening keeps the current link.
                Transition(GetLink(endpoint), DoorState.Opening);
                return true;

            case DoorInteraction.Close when endpoint.State == DoorState.Open:
                StartClosing(GetLink(endpoint), GetBodies());
                return true;

            case DoorInteraction.Open:
            case DoorInteraction.Close:
                return false;

            default:
                throw new ArgumentOutOfRangeException(nameof(interaction));
        }
    }

    /// <summary>
    /// Starts closing every open door of a floor. Held and obstructed doors stay open until they are released.
    /// </summary>
    /// <param name="floor">The one-based floor number.</param>
    /// <returns>The number of doors which were open.</returns>
    public int CloseFloor(int floor)
    {
        BlockingBody[] bodies = GetBodies();
        DoorLink[] links = _phaseElapsed.Keys
            .Order(StringComparer.Ordinal)
            .Select(linkId => _world.Links[linkId])
            .Where(link => GetState(link) is DoorState.Open or DoorState.Opening &&
                _world.Sections[_world.Endpoints[link.EndpointAId].SectionId].FloorNumber == floor)
            .ToArray();
        foreach (DoorLink link in links)
        {
            StartClosing(link, bodies);
        }

        return links.Length;
    }

    /// <summary>Updates the continuous hold state for one side of a door.</summary>
    /// <param name="endpointId">The endpoint identifier.</param>
    /// <param name="isHeld">Whether the door is currently held.</param>
    /// <returns><see langword="true"/> when the hold value changed; otherwise <see langword="false"/>.</returns>
    public bool SetHold(string endpointId, bool isHeld)
    {
        DoorEndpoint endpoint = GetEndpoint(endpointId);
        if (endpoint.IsHeld == isHeld)
        {
            return false;
        }

        endpoint.IsHeld = isHeld;
        if (endpoint.LinkId is not null)
        {
            RefreshBlocking(GetLink(endpoint), GetBodies());
        }

        return true;
    }

    /// <summary>Advances server timers using a <see cref="TimeSpan"/> tick delta.</summary>
    /// <param name="deltaTime">The non-negative server tick duration.</param>
    public void Update(TimeSpan deltaTime)
    {
        if (deltaTime < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        }

        if (_phaseElapsed.Count == 0)
        {
            return;
        }

        BlockingBody[] bodies = GetBodies();
        foreach (string linkId in _phaseElapsed.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            DoorLink link = _world.Links[linkId];
            DoorState state = GetState(link);
            if (RefreshBlocking(link, bodies))
            {
                continue;
            }

            TimeSpan elapsed = _phaseElapsed[linkId] + deltaTime;
            _phaseElapsed[linkId] = elapsed;
            switch (state)
            {
                case DoorState.Opening when elapsed >= AnimationDuration:
                    Transition(link, DoorState.Open);
                    break;

                case DoorState.Open when elapsed >= AutoCloseDelay:
                    StartClosing(link, bodies);
                    break;

                case DoorState.Closing when elapsed >= AnimationDuration:
                    CompleteClosing(link);
                    break;
            }
        }
    }

    /// <summary>Advances server timers using a duration expressed in seconds.</summary>
    /// <param name="deltaSeconds">The finite, non-negative server tick duration in seconds.</param>
    public void Update(double deltaSeconds)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        }

        Update(TimeSpan.FromSeconds(deltaSeconds));
    }

    /// <summary>
    /// Completes the current server animation phase. A duplicate completion on Closed retries the idempotent close commit.
    /// </summary>
    /// <param name="endpointId">The endpoint identifier.</param>
    /// <returns><see langword="true"/> when a transition or anomalous reassignment occurred.</returns>
    public bool OnAnimationCompleted(string endpointId)
    {
        DoorEndpoint endpoint = GetEndpoint(endpointId);
        switch (endpoint.State)
        {
            case DoorState.Opening:
                Transition(GetLink(endpoint), DoorState.Open);
                return true;

            case DoorState.Closing:
                DoorLink link = GetLink(endpoint);
                if (!RefreshBlocking(link, GetBodies()))
                {
                    CompleteClosing(link);
                }

                return true;

            case DoorState.Closed:
                return CommitClosed(endpointId);

            default:
                return false;
        }
    }

    /// <summary>
    /// Detaches a closed anomalous door. Removing the link makes every repeated commit a no-op.
    /// </summary>
    /// <param name="endpointId">The closed endpoint identifier.</param>
    /// <returns><see langword="true"/> only for the call which removes the anomalous link.</returns>
    public bool CommitClosed(string endpointId)
    {
        DoorEndpoint endpoint = GetEndpoint(endpointId);
        if (endpoint.State != DoorState.Closed || endpoint.LinkId is null)
        {
            return false;
        }

        DoorLink link = GetLink(endpoint);
        if (link.Kind != LinkKind.AnomalousEntry)
        {
            return false;
        }

        link.Revision++;
        _world.Links.Remove(link.Id);
        Detach(_world.Endpoints[link.EndpointAId]);
        Detach(_world.Endpoints[link.EndpointBId]);
        return true;
    }

    /// <summary>Returns and clears the endpoints whose published state changed since the previous call.</summary>
    /// <returns>The changed endpoints in a deterministic order.</returns>
    public IReadOnlyList<DoorEndpoint> DrainChanges()
    {
        if (_changedEndpointIds.Count == 0)
        {
            return Array.Empty<DoorEndpoint>();
        }

        DoorEndpoint[] changes = _changedEndpointIds
            .Order(StringComparer.Ordinal)
            .Select(id => _world.Endpoints[id])
            .ToArray();
        _changedEndpointIds.Clear();
        return changes;
    }

    /// <summary>Tests whether a capsule overlaps an endpoint's vertical doorway plane.</summary>
    /// <param name="body">The authoritative character capsule.</param>
    /// <param name="endpoint">The door endpoint to test.</param>
    /// <returns><see langword="true"/> when the capsule blocks the doorway.</returns>
    public bool IsBodyBlockingDoorway(BlockingBody body, DoorEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (body.SectionId != endpoint.SectionId)
        {
            return false;
        }

        Vector3 delta = body.Position - endpoint.LocalTransform.LocalPosition;
        if (delta.Y + body.Height < 0f || delta.Y > DoorwayHeight)
        {
            return false;
        }

        float normalDistance = MathF.Abs(Vector3.Dot(delta, SectionGeometry.InwardNormal(endpoint)));
        float lateralDistance = MathF.Abs(Vector3.Dot(delta, SectionGeometry.LeafAxis(endpoint)));
        return normalDistance <= body.Radius + DoorwayDepthTolerance &&
            lateralDistance <= (DoorwayWidth / 2f) + body.Radius;
    }

    private void StartClosing(DoorLink link, BlockingBody[] bodies) =>
        Transition(link, IsObstructed(link, bodies) ? DoorState.Blocked : DoorState.Closing);

    /// <summary>Moves a door between Closing and Blocked when its obstruction appears or disappears.</summary>
    private bool RefreshBlocking(DoorLink link, BlockingBody[] bodies)
    {
        DoorState state = GetState(link);
        if (state is not (DoorState.Closing or DoorState.Blocked))
        {
            return false;
        }

        DoorState expected = IsObstructed(link, bodies) ? DoorState.Blocked : DoorState.Closing;
        if (state == expected)
        {
            return false;
        }

        Transition(link, expected);
        return true;
    }

    private void CompleteClosing(DoorLink link)
    {
        Transition(link, DoorState.Closed);
        CommitClosed(link.EndpointAId);
    }

    private void Transition(DoorLink link, DoorState newState)
    {
        SetState(_world.Endpoints[link.EndpointAId], newState);
        SetState(_world.Endpoints[link.EndpointBId], newState);
        if (newState == DoorState.Closed)
        {
            _phaseElapsed.Remove(link.Id);
        }
        else
        {
            _phaseElapsed[link.Id] = TimeSpan.Zero;
        }
    }

    private void SetState(DoorEndpoint endpoint, DoorState newState)
    {
        endpoint.State = newState;
        endpoint.Revision++;
        _changedEndpointIds.Add(endpoint.Id);
    }

    private void Detach(DoorEndpoint endpoint)
    {
        endpoint.LinkId = null;
        endpoint.ResolutionVersion++;
        endpoint.Revision++;
        _changedEndpointIds.Add(endpoint.Id);
    }

    private DoorState GetState(DoorLink link) => _world.Endpoints[link.EndpointAId].State;

    private DoorLink GetLink(DoorEndpoint endpoint) => _world.Links[endpoint.LinkId
        ?? throw new InvalidOperationException($"Door '{endpoint.Id}' is {endpoint.State} without a link.")];

    private DoorEndpoint GetEndpoint(string endpointId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        return _world.Endpoints[endpointId];
    }

    private BlockingBody[] GetBodies()
    {
        IEnumerable<BlockingBody> bodies = _blockingBodies() ?? throw new InvalidOperationException("The body provider returned null.");
        return bodies.ToArray();
    }

    private bool IsObstructed(DoorLink link, BlockingBody[] bodies)
    {
        DoorEndpoint a = _world.Endpoints[link.EndpointAId];
        DoorEndpoint b = _world.Endpoints[link.EndpointBId];
        return a.IsHeld || b.IsHeld ||
            bodies.Any(body => IsBodyBlockingDoorway(body, a) || IsBodyBlockingDoorway(body, b));
    }
}
