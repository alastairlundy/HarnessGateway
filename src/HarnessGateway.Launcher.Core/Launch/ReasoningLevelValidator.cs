namespace HarnessGateway.Launcher.Core.Launch;

/// <summary>
/// The single owner of every reasoning-level decision. The launch flow
/// resolves the model and reads the catalog once, then hands this validator
/// only resolved data in <see cref="ReasoningValidationInput"/>; there is no
/// catalog or flow dependency here and no per-harness level vocabulary. What
/// it can prove wrong refuses, the two pinned harness special cases are
/// accepted, and everything it cannot prove either way warns and proceeds.
/// </summary>
/// <remarks>
/// The checks are ordered: an explicitly empty level; the Claude Code
/// <c>ultracode</c> exception; the Codex <c>max</c>/<c>ultra</c> exception;
/// the OpenAI-attribution condition on that exception; the catalog's own
/// effort values; and finally the no-data warning. An earlier policy of
/// per-adapter documented vocabularies was superseded: the models.dev
/// catalog is the sole general authority, so an uncataloged model simply
/// arrives here with no effort values and takes the warning path.
/// </remarks>
internal sealed class ReasoningLevelValidator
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
                $"Refusing to launch {input.HarnessCommandName}: the reasoning level is empty. " +
                "Omit the reasoning option or pass a level.");
        }

        // Claude Code's ultracode is known-valid by vendor documentation,
        // even when the catalog's effort list does not enumerate it.
        if (IsLevel(input.Level, Ultracode) && IsClaudeCode(input.HarnessCommandName))
        {
            return new ReasoningValidationOutcome.Accepted();
        }

        // Codex's max/ultra are likewise known-valid - but only on models
        // the catalog attributes to OpenAI. That condition is the next
        // check, so a non-OpenAI model refuses here instead of being
        // accepted by the general special-case rule.
        bool codexSpecialLevel = IsLevel(input.Level, Max) || IsLevel(input.Level, Ultra);
        if (codexSpecialLevel && IsCodex(input.HarnessCommandName))
        {
            return input.AttributedToOpenAI
                ? new ReasoningValidationOutcome.Accepted()
                : new ReasoningValidationOutcome.Refused(
                    $"Refusing to launch {input.HarnessCommandName}: reasoning level '{input.Level}' " +
                    $"is supported only on OpenAI models, and model '{input.ModelId}' is not " +
                    "attributed to OpenAI in the models.dev catalog.");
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

    private static bool IsLevel(string level, string knownLevel) =>
        string.Equals(level, knownLevel, StringComparison.OrdinalIgnoreCase);

    private static bool IsCodex(string harnessCommandName) =>
        string.Equals(harnessCommandName, CodexCommandName, StringComparison.OrdinalIgnoreCase);

    private static bool IsClaudeCode(string harnessCommandName) =>
        string.Equals(harnessCommandName, ClaudeCodeCommandName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harnessCommandName, ClaudeCodeAlias, StringComparison.OrdinalIgnoreCase);
}
