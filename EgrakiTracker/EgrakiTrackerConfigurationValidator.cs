using FluentValidation;

namespace EgrakiTracker;

public class EgrakiTrackerConfigurationValidator : AbstractValidator<EgrakiTrackerConfiguration>
{
    public EgrakiTrackerConfigurationValidator()
    {
        RuleFor(cfg => cfg.MinSpeedKmhStart).GreaterThan(0);
        RuleFor(cfg => cfg.OptimalSpeedLow).GreaterThan(cfg => cfg.MinSpeedKmhStart);
        RuleFor(cfg => cfg.OptimalSpeedHigh).GreaterThan(cfg => cfg.OptimalSpeedLow);
        RuleFor(cfg => cfg.SpeedDecayRate).GreaterThan(0);
        RuleFor(cfg => cfg.SpeedMaxMultiplier).GreaterThan(0);
        RuleFor(cfg => cfg.MinDriftAngleStart).GreaterThan(0);
        RuleFor(cfg => cfg.OptimalAngleLow).GreaterThan(0);
        RuleFor(cfg => cfg.OptimalAngleHigh).GreaterThan(cfg => cfg.OptimalAngleLow);
        RuleFor(cfg => cfg.AngleDecayRate).GreaterThan(0);
        RuleFor(cfg => cfg.AngleMaxMultiplier).GreaterThan(0);
        RuleFor(cfg => cfg.LogThrottleMs).GreaterThanOrEqualTo(0);
        RuleFor(cfg => cfg.ScoreRatePerSecond).GreaterThan(0);
        RuleFor(cfg => cfg.LowSpeedThresholdKmh).GreaterThan(0);
        RuleFor(cfg => cfg.LowSpeedKillDuration).GreaterThan(0);
        RuleFor(cfg => cfg.LowAngleKillThreshold).GreaterThan(0);
        RuleFor(cfg => cfg.LowAngleKillDuration).GreaterThan(0);
        RuleFor(cfg => cfg.DriftEndCooldownSeconds).GreaterThanOrEqualTo(0);

        RuleFor(cfg => cfg.TandemMaxDistance).GreaterThan(0);
        RuleFor(cfg => cfg.TandemMaxSideOffset).GreaterThan(0);
        RuleFor(cfg => cfg.TandemStaleSeconds).GreaterThan(0);
        RuleFor(cfg => cfg.TandemMultiplierPerPartner).GreaterThanOrEqualTo(0);
        // 0 is a legitimate "tandem contributes nothing" value, unlike
        // SpeedMaxMultiplier/AngleMaxMultiplier which must stay positive.
        RuleFor(cfg => cfg.TandemMaxMultiplier).GreaterThanOrEqualTo(0);
    }
}