using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AssettoServer.Network.Tcp;
using AssettoServer.Server;
using AssettoServer.Shared.Network.Packets.Incoming;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace EgrakiTracker;

/// <summary>
/// Cheap snapshot of where a car was last seen. Kept separate from DriftState
/// in EgrakiTracker.cs on purpose — this only answers "where is everyone right
/// now", not "how well are they driving".
/// </summary>
public class CarSnapshot
{
    public Vector3 Position;
    public Vector3 Forward;
    public DateTime LastUpdate = DateTime.UtcNow;
}

/// <summary>
/// Per-car tandem result. LeaderId/FollowerId are the nearest qualifying cars
/// ahead of / behind this car, resolved fresh every tick.
/// </summary>
public class TandemState
{
    public float TandemMultiplier = 0f;
    public int? LeaderId = null;
    public int? FollowerId = null;
}

// This class does NOT send any packets itself — EgrakiTracker reads
// GetTandemMultiplier(sessionId) and folds it into the existing
// EgrakiDriftPacket it already sends every tick, rather than this class
// sending its own separate packet.
public class TandemTracker : BackgroundService
{
    private readonly EntryCarManager _entryCarManager;
    private readonly EgrakiTrackerConfiguration _configuration;
    private readonly EgrakiTracker _driftTracker;

    private readonly HashSet<EntryCar> _trackedCars = new();
    private readonly Dictionary<int, CarSnapshot> _positions = new();
    private readonly Dictionary<int, TandemState> _tandemStates = new();

    public TandemTracker(EntryCarManager entryCarManager, EgrakiTrackerConfiguration configuration, EgrakiTracker driftTracker)
    {
        _entryCarManager = entryCarManager;
        _configuration = configuration;
        _driftTracker = driftTracker;

        _entryCarManager.ClientConnected += OnClientConnected;
        _entryCarManager.ClientDisconnected += OnClientDisconnected;

        foreach (var entryCar in _entryCarManager.EntryCars)
            AttachToCar(entryCar);

    }

    private void OnClientConnected(ACTcpClient sender, EventArgs args)
    {
        AttachToCar(sender.EntryCar);
    }

    // Clear everything when a client leaves
    private void OnClientDisconnected(ACTcpClient sender, EventArgs args)
    {
        var id = sender.EntryCar.SessionId;
        _positions.Remove(id);
        _tandemStates.Remove(id);
    }

    private void AttachToCar(EntryCar entryCar)
    {
        if (_trackedCars.Add(entryCar))
            entryCar.PositionUpdateReceived += OnPositionUpdateReceived;
    }

    private Vector3 GetForward(in PositionUpdateIn u)
    {
        float yaw = -u.Rotation.X;
        return new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
    }

    private void ClearTandemState(int id)
    {
        if (!_tandemStates.TryGetValue(id, out var state)) return;
        state.TandemMultiplier = 0f;
        state.LeaderId = null;
        state.FollowerId = null;
    }

    // Walks the whole train this car is part of and counts how many cars are in
    // it (including itself). Uses each car's already-resolved LeaderId/FollowerId
    // from this tick (or the last tick, for cars further down the chain that
    // haven't updated yet — a frame of staleness here doesn't matter). This is
    // what makes "too much distance in the middle" correctly split one long
    // train into two independent ones: the link just won't exist between them,
    // so the walk stops there on its own.
    private int GetChainSize(int startId)
    {
        var visited = new HashSet<int> { startId };

        // Walk forward through leaders (the car ahead, and the car ahead of that, ...)
        int current = startId;
        while (_tandemStates.TryGetValue(current, out var s) && s.LeaderId.HasValue)
        {
            if (!visited.Add(s.LeaderId.Value)) break; // cycle guard, shouldn't happen but be safe
            current = s.LeaderId.Value;
        }

        // Walk backward through followers (the car behind, and the car behind that, ...)
        current = startId;
        while (_tandemStates.TryGetValue(current, out var s) && s.FollowerId.HasValue)
        {
            if (!visited.Add(s.FollowerId.Value)) break;
            current = s.FollowerId.Value;
        }

        return visited.Count;
    }

    private void OnPositionUpdateReceived(EntryCar entryCar, in PositionUpdateIn positionUpdate)
    {
        var id = entryCar.SessionId;

        if (!_positions.TryGetValue(id, out var snapshot))
        {
            snapshot = new CarSnapshot();
            _positions[id] = snapshot;
        }

        snapshot.Position = positionUpdate.Position;
        snapshot.Forward = Vector3.Normalize(GetForward(positionUpdate));
        snapshot.LastUpdate = DateTime.UtcNow;

        // Cheap early-out: tandem needs at least one other tracked car. No config
        // needed for this — it's just "don't bother scanning an empty/single-entry
        // dictionary".
        if (_positions.Count < 2)
        {
            ClearTandemState(id);
            return;
        }

        // Only cars that are actually drifting (per EgrakiTracker's own state)
        // can be part of a tandem — two cars just driving near each other
        // shouldn't score anything.
        if (!_driftTracker.IsDrifting(id))
        {
            ClearTandemState(id);
            return;
        }

        if (!_tandemStates.TryGetValue(id, out var state))
        {
            state = new TandemState();
            _tandemStates[id] = state;
        }

        int? leaderId = null;
        float leaderDistance = float.MaxValue;

        int? followerId = null;
        float followerDistance = float.MaxValue;

        var now = DateTime.UtcNow;

        foreach (var (otherId, otherSnapshot) in _positions)
        {
            if (otherId == id) continue;

            // Normally a partner car has to be drifting too. TandemAllowNonDriftingPartners
            // is a testing-only escape hatch — set true in config to test proximity/chain
            // detection solo against a stationary or AI car without needing a second person
            // actively drifting. Leave it false for real matches.
            if (!_configuration.TandemAllowNonDriftingPartners && !_driftTracker.IsDrifting(otherId))
                continue;

            // Stale entries (car hasn't sent an update recently, e.g. mid-teleport
            // or about to disconnect) shouldn't count as a live tandem partner.
            if ((now - otherSnapshot.LastUpdate).TotalSeconds > _configuration.TandemStaleSeconds)
                continue;

            var relative = otherSnapshot.Position - snapshot.Position;
            float distance = relative.Length();
            if (distance > _configuration.TandemMaxDistance)
                continue;

            var relativeDir = relative / distance;
            float forwardDot = Vector3.Dot(snapshot.Forward, relativeDir);

            // Lateral offset = how far off to the side the other car is once we
            // remove the component along our own forward direction. Stops cars
            // that are technically "close" but on a totally different line (e.g.
            // opposite lane, different section of track) from counting.
            var lateral = relative - snapshot.Forward * Vector3.Dot(relative, snapshot.Forward);
            if (lateral.Length() > _configuration.TandemMaxSideOffset)
                continue;

            // Positive dot = ahead of us = they're our leader. Negative/zero =
            // behind us = they're our follower. This is evaluated independently
            // for every car every tick, which is what naturally builds multi-car
            // trains without any of them needing to know about the full chain:
            // in a Leader -> You -> Follower line, "Leader" sees You as their
            // follower, "You" see both a leader and a follower, and "Follower"
            // sees You as their leader. Each car only ever tracks its own two
            // immediate neighbors, which is what keeps this cheap even with a
            // long row of cars.
            if (forwardDot > 0f && distance < leaderDistance)
            {
                leaderDistance = distance;
                leaderId = otherId;
            }
            else if (forwardDot <= 0f && distance < followerDistance)
            {
                followerDistance = distance;
                followerId = otherId;
            }
        }

        state.LeaderId = leaderId;
        state.FollowerId = followerId;

        // Everyone in the same train gets the same multiplier, based on the
        // *whole* train's size — not just your own immediate neighbors. A 5-car
        // train gives every one of those 5 cars the same multiplier; a 2-car
        // train elsewhere on track (split off by distance) gets its own, smaller
        // multiplier. TandemMaxMultiplier is just a sanity ceiling so a typo in
        // config can't produce an absurd score — not a "this is where you're
        // meant to land" design target.
        bool hasAnyPartner = leaderId.HasValue || followerId.HasValue;
        int chainSize = hasAnyPartner ? GetChainSize(id) : 0;
        state.TandemMultiplier = chainSize > 0
            ? Math.Min(chainSize * _configuration.TandemMultiplierPerPartner, _configuration.TandemMaxMultiplier)
            : 0f;
    }

    /// EgrakiTracker calls this every tick to fold the tandem bonus into the
    /// score it's already computing, and into the TandemMultiplier field on the
    /// EgrakiDriftPacket it already sends. TandemTracker itself never touches
    /// scoring or networking.
    /// </summary>
    public float GetTandemMultiplier(int sessionId)
    {
        return _tandemStates.TryGetValue(sessionId, out var state) ? state.TandemMultiplier : 0f;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return Task.CompletedTask;
    }
}