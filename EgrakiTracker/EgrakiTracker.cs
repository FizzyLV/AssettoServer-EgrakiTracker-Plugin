using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AssettoServer.Network.Tcp;
using AssettoServer.Server;
using AssettoServer.Shared.Network.Packets.Incoming;
using EgrakiTracker.Packets;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace EgrakiTracker;

public class DriftState
{
    public float Combo = 1f;
    public float AccumulatedScore = 0f; // running total for the current drift run
    public float LowAngleTime = 0f;     // how long angle has stayed below the kill threshold
    public float LowSpeedTime = 0f;     // how long speed has stayed below LowSpeedThresholdKmh
    public float CooldownRemaining = 0f; // time left before a new combo can start, ticks down each update
    public DateTime LastUpdate = DateTime.UtcNow;
    public bool WasDrifting = false;
}

public class EgrakiTracker : BackgroundService
{
    private readonly EntryCarManager _entryCarManager;
    private readonly EgrakiTrackerConfiguration _configuration;
    private readonly EgrakiScoreRepository _scoreRepository;
    private readonly Lazy<TandemTracker> _tandemTracker;
    private readonly HashSet<EntryCar> _trackedCars = new();
    private readonly Dictionary<int, DateTime> _lastLogTime = new();
    private readonly Dictionary<int, DriftState> _states = new();

    private static class EndReason
    {
        public const string Collision = "collision";
        public const string AngleTooLow = "angle too low";
        public const string SpeedTooLow = "speed too low";
    }

    private static string ToPlayerFacingReason(string reason) => reason switch
    {
        EndReason.Collision => "Crashed!",
        EndReason.AngleTooLow => "Straightened out!",
        EndReason.SpeedTooLow => "Slowed down!",
        _ => reason
    };

    private static float KmhToMs(float kmh) => kmh / 3.6f;

    public EgrakiTracker(EntryCarManager entryCarManager,
        EgrakiTrackerConfiguration configuration,
        EgrakiScoreRepository scoreRepository,
        Lazy<TandemTracker> tandemTracker,
        CSPServerScriptProvider scriptProvider)
    {
        _entryCarManager = entryCarManager;
        _configuration = configuration;
        _scoreRepository = scoreRepository;
        _tandemTracker = tandemTracker;
        _entryCarManager.ClientConnected += OnClientConnected;

        foreach (var entryCar in _entryCarManager.EntryCars)
            AttachToCar(entryCar);

        var luaDir = Path.Join(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "lua");

        using (var driftReader = new StreamReader(Path.Join(luaDir, "egraki_drift.lua")))
        {
            var driftScript = driftReader.ReadToEnd();
            scriptProvider.AddScript(driftScript, "egrakidrift.lua", new Dictionary<string, object>
            {
                // any config values the drift HUD Lua side needs to read
            });
        }

        using (var leaderboardReader = new StreamReader(Path.Join(luaDir, "egraki_leaderboard.lua")))
        {
            var leaderboardScript = leaderboardReader.ReadToEnd();
            scriptProvider.AddScript(leaderboardScript, "egraki_leaderboard.lua", new Dictionary<string, object>
            {
                // leaderboard config values
            });
        }
    }

    private void OnClientConnected(ACTcpClient sender, EventArgs args)
    {
        AttachToCar(sender.EntryCar);

        sender.Collision += (client, collisionArgs) =>
        {
            KillCombo(client.EntryCar, EndReason.Collision);
        };
    }

    private void AttachToCar(EntryCar entryCar)
    {
        if (_trackedCars.Add(entryCar))
            entryCar.PositionUpdateReceived += OnPositionUpdateReceived;
    }

    private Vector3 GetForward(in PositionUpdateIn u)
    {
        float yaw = -u.Rotation.X;

        return new Vector3(
            MathF.Sin(yaw),
            0f,
            MathF.Cos(yaw)
        );
    }

    private float GetSpeedMultiplier(float speedMs)
    {
        float minSpeed = KmhToMs(_configuration.MinSpeedKmhStart);
        float optimalLow = KmhToMs(_configuration.OptimalSpeedLow);
        float optimalHigh = KmhToMs(_configuration.OptimalSpeedHigh);
        float sweetSpotCenter = (optimalLow + optimalHigh) / 2f;

        float raw;
        if (speedMs < sweetSpotCenter)
            raw = (speedMs - minSpeed) / (sweetSpotCenter - minSpeed) * _configuration.SpeedMaxMultiplier;
        else
        {
            float falloffRange = (optimalHigh - sweetSpotCenter) + KmhToMs(_configuration.SpeedDecayRate);
            float overshoot = speedMs - sweetSpotCenter;
            float remaining = 1f - Math.Clamp(overshoot / falloffRange, 0f, 1f);
            raw = remaining * _configuration.SpeedMaxMultiplier;
        }

        return Math.Max(0f, raw);
    }

    private float GetAngleMultiplier(float angle)
    {
        float sweetSpotCenter = (_configuration.OptimalAngleLow + _configuration.OptimalAngleHigh) / 2f;

        float raw;
        if (angle < sweetSpotCenter)
            raw = (angle - _configuration.MinDriftAngleStart) / (sweetSpotCenter - _configuration.MinDriftAngleStart) * _configuration.AngleMaxMultiplier;
        else
        {
            float falloffRange = (_configuration.OptimalAngleHigh - sweetSpotCenter) + _configuration.AngleDecayRate;
            float overshoot = angle - sweetSpotCenter;
            float remaining = 1f - Math.Clamp(overshoot / falloffRange, 0f, 1f);
            raw = remaining * _configuration.AngleMaxMultiplier;
        }

        return Math.Max(0f, raw);
    }

    private float CalculateDrift(in PositionUpdateIn u, bool alreadyDrifting, out float angle, out bool isDrifting, out float angleMultiplier, out float speedMultiplier)
    {
        angle = 0f;
        isDrifting = false;
        angleMultiplier = 0f;
        speedMultiplier = 0f;

        float speed = u.Velocity.Length();

        if (speed < 0.01f)
            return 0f;

        var horizontalVel = new Vector3(u.Velocity.X, 0f, u.Velocity.Z);
        float horizontalSpeed = horizontalVel.Length();
        if (horizontalSpeed < 0.01f)
            return 0f; // no horizontal motion — angle is meaningless, avoid normalizing a zero vector

        var velDir = horizontalVel / horizontalSpeed;
        var fwd = GetForward(u); // already a unit vector by construction (sin/cos), no need to re-normalize

        float dot = Math.Clamp(Vector3.Dot(fwd, velDir), -1f, 1f);
        angle = MathF.Acos(dot) * (180f / MathF.PI);

        if (!alreadyDrifting && (angle < _configuration.MinDriftAngleStart || speed < KmhToMs(_configuration.MinSpeedKmhStart)))
            return 0f;

        angleMultiplier = GetAngleMultiplier(angle);
        speedMultiplier = GetSpeedMultiplier(speed);

        if (angleMultiplier <= 0f && speedMultiplier <= 0f)
            return 0f; // no signal at all this tick (e.g. driving dead straight)

        isDrifting = true;

        // Combined 0-to-(AngleMaxMultiplier+SpeedMaxMultiplier) score, still used
        // purely as the "are we actually drifting at all" gate below. The actual
        // points calculation uses angleMultiplier + speedMultiplier + tandemMultiplier
        // directly (see OnPositionUpdateReceived), not this return value.
        return angleMultiplier + speedMultiplier;
    }

    // Persists the run's final score if the car was driven by a real client with
    // a known SteamID. AI cars and cars mid-disconnect (Client null / Guid 0)
    // have nothing meaningful to save against.
    private void SaveRunScore(EntryCar entryCar, int score)
    {
        var client = entryCar.Client;
        if (client == null || client.Guid == 0 || score <= 0)
            return;

        _scoreRepository.SaveTopScore(client.Guid, client.Name ?? entryCar.Model, score);
    }

    private void KillCombo(EntryCar entryCar, string reason)
    {
        var id = entryCar.SessionId;
        var playerName = entryCar.Client?.Name ?? entryCar.Model;

        if (!_states.TryGetValue(id, out var state))
            return;

        if (!state.WasDrifting && state.Combo <= 1f)
            return; // nothing active to kill, avoid spamming logs/packets

        SaveRunScore(entryCar, (int)state.AccumulatedScore);

        entryCar.Client?.SendPacket(new EgrakiDriftPacket
        {
            Score = 0,
            Combo = 1f,
            Speed = entryCar.Status.Velocity.Length(),
            Angle = 0f,
            AngleMultiplier = 0f,
            SpeedMultiplier = 0f,
            TandemMultiplier = 0f
        });

        entryCar.Client?.SendPacket(new EgrakiDriftEndPacket
        {
            Score = (int)state.AccumulatedScore,
            Reason = ToPlayerFacingReason(reason)
        });
        state.Combo = 1f;
        state.WasDrifting = false;
        state.AccumulatedScore = 0f;
        state.LowAngleTime = 0f;
        state.LowSpeedTime = 0f;
        state.CooldownRemaining = _configuration.DriftEndCooldownSeconds;
    }

    private void OnPositionUpdateReceived(EntryCar entryCar, in PositionUpdateIn positionUpdate)
    {
        var playerName = entryCar.Client?.Name ?? entryCar.Model;
        var id = entryCar.SessionId;

        if (!_states.TryGetValue(id, out var state))
        {
            state = new DriftState();
            _states[id] = state;
        }

        var now = DateTime.UtcNow;
        float dt = (float)(now - state.LastUpdate).TotalSeconds;
        state.LastUpdate = now;
        dt = Math.Clamp(dt, 0f, 0.25f); // guard against hitches blowing up accrual/timers

        state.CooldownRemaining = Math.Max(0f, state.CooldownRemaining - dt);

        float speed = positionUpdate.Velocity.Length();

        float angle;
        bool isDrifting;
        float angleMultiplier, speedMultiplier;
        float driftMultiplier = CalculateDrift(positionUpdate, state.WasDrifting, out angle, out isDrifting, out angleMultiplier, out speedMultiplier);

        // Cooldown: freshly ended runs can't be restarted for a bit — stops a stray
        if (isDrifting && !state.WasDrifting && state.CooldownRemaining > 0f)
        {
            isDrifting = false;
            driftMultiplier = 0f;
        }

        // Hard kill: angle has stayed below the threshold for too long, even if
        if (angle < _configuration.LowAngleKillThreshold)
        {
            state.LowAngleTime += dt;
            if (state.LowAngleTime >= _configuration.LowAngleKillDuration)
            {
                KillCombo(entryCar, EndReason.AngleTooLow);
                return;
            }
        }
        else
        {
            state.LowAngleTime = 0f;
        }

        // Hard kill: speed has stayed below LowSpeedThresholdKmh for too long —
        if (speed < KmhToMs(_configuration.LowSpeedThresholdKmh))
        {
            state.LowSpeedTime += dt;
            if (state.LowSpeedTime >= _configuration.LowSpeedKillDuration)
            {
                KillCombo(entryCar, EndReason.SpeedTooLow);
                return;
            }
        }
        else
        {
            state.LowSpeedTime = 0f;
        }

        bool shouldSend = !_lastLogTime.TryGetValue(id, out var last) ||
                        (now - last).TotalMilliseconds >= _configuration.LogThrottleMs;

        if (isDrifting && driftMultiplier > 0f)
        {
            state.WasDrifting = true;
            state.Combo = Math.Clamp(state.Combo + 0.01f, 1f, 10f);

            float tandemMultiplier = _tandemTracker.Value.GetTandemMultiplier(id);

            // Base * (Speed + Angle + Tandem) — these are the only three
            // multipliers that feed scoring. Angle and Speed can never both be
            // 0 while this branch runs (isDrifting/driftMultiplier > 0 guarantees
            // it, via CalculateDrift and the cooldown gate above), so this sum
            // is always positive even when Tandem is 0 (no partner right now).
            float combinedMultiplier = angleMultiplier + speedMultiplier + tandemMultiplier;
            float pointsThisTick = combinedMultiplier * state.Combo * _configuration.ScoreRatePerSecond * dt;

            state.AccumulatedScore += pointsThisTick;

            int finalScore = (int)state.AccumulatedScore;

            if (shouldSend)
            {
                _lastLogTime[id] = now;

                entryCar.Client?.SendPacket(new EgrakiDriftPacket
                {
                    Score = finalScore,
                    Combo = state.Combo,
                    Speed = speed,
                    Angle = angle,
                    AngleMultiplier = angleMultiplier,
                    SpeedMultiplier = speedMultiplier,
                    TandemMultiplier = tandemMultiplier
                });
            }
        }
        // else: not drifting right now but WasDrifting is still true — the run
        // stays alive with its current score/combo frozen (no points accrue)
        // until either drifting resumes or one of the sustained low-angle /
        // low-speed timers above reaches its kill duration and ends the run.
    }

    // Public accessor so TandemTracker can tell whether a car currently counts
    // as "drifting" without duplicating any of the angle/speed logic above.
    public bool IsDrifting(int sessionId)
    {
        return _states.TryGetValue(sessionId, out var state) && state.WasDrifting;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Log.Information("Thanks for using EgrakiTracker for any help please contact fizzy5878 on discord!");
        return Task.CompletedTask;
    }
}