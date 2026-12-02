namespace HarnessGateway.Launcher.Core.Providers.Models;

/// <summary>
/// The authoritative effort-values read: the resolved values plus the
/// cache's <c>DegradedWarning</c> when the fetch failed. The warning is
/// carried rather than printed so the caller reports it in its own voice.
/// </summary>
public sealed record ReasoningOptionsResult(
    ModelEffortValues Values,
    string? DegradedWarning);
