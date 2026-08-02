using AssettoServer.Server.Configuration;
using JetBrains.Annotations;
using YamlDotNet.Serialization;

namespace EgrakiTracker;

[UsedImplicitly(ImplicitUseKindFlags.Assign, ImplicitUseTargetFlags.WithMembers)]
public class EgrakiTrackerConfiguration : IValidateConfiguration<EgrakiTrackerConfigurationValidator>
{
    [YamlMember(Description = "km/h  to START a drift. Only checked when beginning a brand-new drift.")]
    public float MinSpeedKmhStart { get; init; } = 5f;

    [YamlMember(Description = "km/h — sweet spot start, speed score climbs toward this")]
    public float OptimalSpeedLow { get; init; } = 30f;

    [YamlMember(Description = "km/h — sweet spot end, speed score starts falling off past this")]
    public float OptimalSpeedHigh { get; init; } = 60f;

    [YamlMember(Description = "km/h — controls how gently speed score falls off past the sweet spot")]
    public float SpeedDecayRate { get; init; } = 40f;

    [YamlMember(Description = "Max speed multiplier.")]
    public float SpeedMaxMultiplier { get; init; } = 10f;

    [YamlMember(Description = "deg floor to START a drift")]
    public float MinDriftAngleStart { get; init; } = 10f;

    [YamlMember(Description = "deg — sweet spot start")]
    public float OptimalAngleLow { get; init; } = 20f;

    [YamlMember(Description = "deg — sweet spot end")]
    public float OptimalAngleHigh { get; init; } = 40f;

    [YamlMember(Description = "deg — controls how gently score falls off past the sweet spot")]
    public float AngleDecayRate { get; init; } = 40f;

    [YamlMember(Description = "Max speed multiplier.")]
    public float AngleMaxMultiplier { get; init; } = 10f;

    [YamlMember(Description = "minimum time between log/packet (milliseconds)")]
    public int LogThrottleMs { get; init; } = 20;

    [YamlMember(Description = "Base score gotten for a drift without multiplier.")]
    public float ScoreRatePerSecond { get; init; } = 60f;

    [YamlMember(Description = "km/h — sustained speed below this...")]
    public float LowSpeedThresholdKmh { get; init; } = 3f;

    [YamlMember(Description = "...for this many seconds kills the combo.")]
    public float LowSpeedKillDuration { get; init; } = 3f;

    [YamlMember(Description = "deg — sustained low angle below this...")]
    public float LowAngleKillThreshold { get; init; } = 8f;

    [YamlMember(Description = "...for this many seconds kills the combo")]
    public float LowAngleKillDuration { get; init; } = 3f;

    [YamlMember(Description = "seconds — after a combo ends, how long before a new one can start")]
    public float DriftEndCooldownSeconds { get; init; } = 1.5f;

    [YamlMember(Description = "meters — max distance between two drifting cars to count as tandem")]
    public float TandemMaxDistance { get; init; } = 8f;

    [YamlMember(Description = "meters — max sideways offset (off your line) for a car to still count as tandem.")]
    public float TandemMaxSideOffset { get; init; } = 3f;

    [YamlMember(Description = "seconds — ignore a partner car's position if it hasn't updated in this long")]
    public float TandemStaleSeconds { get; init; } = 1f;

    [YamlMember(Description = "multiplier awarded per car in your tandem train (including yourself) — a 5-car train gives everyone in it 5x this value")]
    public float TandemMultiplierPerPartner { get; init; } = 1f;

    [YamlMember(Description = "Max tandem multiplier.")]
    public float TandemMaxMultiplier { get; init; } = 10f;

    [YamlMember(Description = "TESTING ONLY — if true, a nearby car doesn't need to be drifting to count as a tandem partner.")]
    public bool TandemAllowNonDriftingPartners { get; init; } = false;
}