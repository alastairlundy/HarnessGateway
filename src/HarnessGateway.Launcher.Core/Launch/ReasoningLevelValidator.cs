namespace HarnessGateway.Launcher.Core.Launch;

/// <summary>
/// The single owner of every reasoning-level decision. The launch flow
/// resolves the model and reads the catalog once, then hands this validator
/// only resolved data in <see cref="ReasoningValidationInput"/>; there is no
/// catalog or flow dependency here and no per-harness level vocabulary. What
/// it can prove wrong refuses, the pinned harness special cases are accepted,
/// and an unconfirmable level warns and proceeds. Codex <c>ultra</c> is the
/// exception: it stays gated on OpenAI attribution even without catalog data.
/// </summary>
/// <remarks>
/// The checks are ordered: an explicitly empty level; the Claude Code
/// <c>ultracode</c> exception; the Codex <c>max</c>/<c>ultra</c> exception
/// with its OpenAI-attribution condition; the catalog's own effort values;
/// and finally the no-data warning. A <c>max</c> level whose attribution is
/// undetermined skips the Codex exception and reaches that warning instead.
/// An earlier policy of per-adapter documented vocabularies was superseded:
/// the models.dev catalog is the sole general authority, so an uncataloged
/// model simply arrives here with no effort values and takes the warning path.
/// </remarks>
public sealed class ReasoningLevelValidator
{
    private const string ClaudeCodeCommandName = "claude-code";
    private const string ClaudeCodeAlias = "claude";
    private const string CodexCommandName = "codex";
    private const string Ultracode = "ultracode";
    private const string Max = "max";
    private const string Ultra = "ultra";

    /// <summary>
    /// Returns exactly one outcome for <paramref name="input"/>, in the
    /// pinned check order. Level and harness comparisons are
    /// case-insensitive to match the resolver's spelling rules.
    /// </summary>
    public ReasoningValidationOutcome Validate(ReasoningValidationInput input)
    {
        // A user who passes an empty level made a mistake; a caller with no
        // level at all never reaches this validator.
        if (input.Level.Length == 0)
        {
            return new ReasoningValidationOutcome.Refused(
                EmptyLevelMessage(input.HarnessCommandName));
        }

        // Claude Code's ultracode is known-valid by vendor documentation,
        // even when the catalog's effort list does not enumerate it.
        if (IsLevel(input.Level, Ultracode) && IsClaudeCode(input.HarnessCommandName))
        {
            return new ReasoningValidationOutcome.Accepted();
        }

        // Codex's max/ultra are known-valid only on models the catalog
        // attributes to OpenAI. max is a documented effort value that any
        // model can advertise, so when the catalog cannot list the model at
        // all, leave it to the general warn-and-proceed rule. ultra is a
        // Codex client feature with no confirmation in that case, so it keeps
        // the refusal.
        bool codexSpecialLevel = IsLevel(input.Level, Max) || IsLevel(input.Level, Ultra);
        bool unconfirmedMax = !input.AttributionDetermined && IsLevel(input.Level, Max);
        if (codexSpecialLevel && IsCodex(input.HarnessCommandName) && !unconfirmedMax)
        {
            if (input.AttributedToOpenAI)
            {
                return new ReasoningValidationOutcome.Accepted();
            }

            string reason = input.AttributionDetermined
                ? $"model '{input.ModelId}' is not attributed to OpenAI in the models.dev catalog."
                : $"the models.dev catalog could not confirm model '{input.ModelId}'.";
            return new ReasoningValidationOutcome.Refused(
                $"Refusing to launch {input.HarnessCommandName}: reasoning level '{input.Level}' " +
                $"is supported only on OpenAI models, and {reason}");
        }

        // The general authority: when the catalog lists effort values for
        // this model, a level among them is accepted and one outside them
        // is a contradiction we can prove, so it refuses.
        if (input.CatalogEffortValues.Count > 0)
        {
            return input.CatalogEffortValues.Contains(input.Level, StringComparer.OrdinalIgnoreCase)
                ? new ReasoningValidationOutcome.Accepted()
                : new ReasoningValidationOutcome.Refused(
                    $"Refusing to launch {input.HarnessCommandName}: reasoning level '{input.Level}' " +
                    $"is not among the effort values the models.dev catalog lists for model " +
                    $"'{input.ModelId}': {string.Join(", ", input.CatalogEffortValues)}.");
        }

        // No catalog data means nothing was proven either way: say so and
        // let the launch proceed with the level.
        return new ReasoningValidationOutcome.Warned(
            $"Reasoning level '{input.Level}' may not be supported by model '{input.ModelId}' " +
            "on this harness; the models.dev catalog has no effort values for it. Launching anyway.");
    }

    /// <summary>
    /// The one empty-level refusal, shared with the launch flow's check
    /// that runs before the mechanism gate: a harness with no launch-time
    /// mechanism would otherwise warn and launch instead of refusing.
    /// </summary>
    public static string EmptyLevelMessage(string harnessCommandName) =>
        $"Refusing to launch {harnessCommandName}: the reasoning level is empty. " +
        "Omit the reasoning option or pass a level.";

    private static bool IsLevel(string level, string knownLevel) =>
        string.Equals(level, knownLevel, StringComparison.OrdinalIgnoreCase);

    private static bool IsCodex(string harnessCommandName) =>
        string.Equals(harnessCommandName, CodexCommandName, StringComparison.OrdinalIgnoreCase);

    private static bool IsClaudeCode(string harnessCommandName) =>
        string.Equals(harnessCommandName, ClaudeCodeCommandName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harnessCommandName, ClaudeCodeAlias, StringComparison.OrdinalIgnoreCase);
}
