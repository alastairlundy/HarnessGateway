using HarnessShifter.Launcher.Core.Launch;

namespace HarnessShifter.Launcher.Core.Adapters.Abstractions;

public interface IHarnessAdapter
{
    HarnessMetadata Metadata { get; }

    Task<AvailabilityResult> IsAvailableAsync(CancellationToken cancellationToken = default);

    Task<LaunchPlan> PlanLaunchAsync(ResolvedLaunch request, CancellationToken cancellationToken = default);
}