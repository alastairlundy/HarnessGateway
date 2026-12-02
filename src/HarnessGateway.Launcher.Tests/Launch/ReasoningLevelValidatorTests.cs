using HarnessGateway.Launcher.Core.Launch;

namespace HarnessGateway.Launcher.Tests.Launch;

/// <summary>
/// Every reasoning-level rule in its pinned check order, driven only by
/// hand-built resolved data: no real harness, no catalog read, no flow. The
/// two harness special cases are accepted ahead of the catalog rule, the
/// Codex attribution condition ahead of it too, and everything unprovable
/// warns rather than refuses.
/// </summary>
public class ReasoningLevelValidatorTests
{
    private readonly ReasoningLevelValidator _validator = new();

    private static ReasoningValidationInput Input(
        string level,
        string harness = "pi",
        bool attributedToOpenAI = false,
        IReadOnlyList<string>? catalogEffortValues = null,
        string modelId = "model-x",
        bool attributionDetermined = true) =>
        new(harness, modelId, attributedToOpenAI, catalogEffortValues ?? [], level,
            attributionDetermined);

    [Test]
    public async Task An_empty_level_refuses_before_any_other_rule()
    {
        // Even on the harness with a special case and a catalog that lists
        // the empty value, the explicit-empty check wins.
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "",
            harness: "claude-code",
            attributedToOpenAI: true,
            catalogEffortValues: [""]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Refused>();
        await Assert.That(MessageOf(outcome)).IsNotEmpty();
    }

    [Test]
    public async Task Ultracode_is_accepted_for_Claude_Code_even_when_the_catalog_disagrees()
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "ultracode",
            harness: "claude-code",
            catalogEffortValues: ["low", "medium"]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Accepted>();
    }

    [Test]
    public async Task Ultracode_is_accepted_for_the_Claude_input_alias()
    {
        // The alias is a command token the resolver accepts, so validation
        // must recognize it as Claude Code too.
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "ultracode",
            harness: "claude",
            catalogEffortValues: ["low"]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Accepted>();
    }

    [Test]
    public async Task Ultracode_on_another_harness_is_not_a_known_valid_special_case()
    {
        // With no catalog data there is nothing to contradict it, so it
        // takes the general warning path rather than being accepted.
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "ultracode",
            harness: "codex",
            catalogEffortValues: []));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Warned>();
        await Assert.That(MessageOf(outcome)).IsNotEmpty();
    }

    [Test]
    [Arguments("max")]
    [Arguments("ultra")]
    public async Task Max_and_ultra_are_accepted_for_OpenAI_attributed_Codex_even_when_the_catalog_disagrees(string level)
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            level,
            harness: "codex",
            attributedToOpenAI: true,
            catalogEffortValues: ["low"]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Accepted>();
    }

    [Test]
    [Arguments("max")]
    [Arguments("ultra")]
    public async Task Max_and_ultra_refuse_for_Codex_without_OpenAI_attribution_before_the_catalog_rule(string level)
    {
        // The catalog lists the very level: if the attribution check came
        // after the catalog rule this would be accepted instead of refused.
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            level,
            harness: "codex",
            attributedToOpenAI: false,
            catalogEffortValues: [level]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Refused>();
        await Assert.That(MessageOf(outcome)).IsNotEmpty();
    }

    [Test]
    public async Task Max_warns_when_the_catalog_cannot_determine_attribution()
    {
        // A cold cache or a failed fetch proves nothing about the model. max
        // is a documented effort value, so it takes the general warning path
        // instead of being refused on an unproven negative.
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "max",
            harness: "codex",
            attributionDetermined: false));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Warned>();
        await Assert.That(MessageOf(outcome)).Contains("may not be supported");
    }

    [Test]
    public async Task Ultra_still_refuses_when_the_catalog_cannot_determine_attribution()
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "ultra",
            harness: "codex",
            attributionDetermined: false));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Refused>();
        await Assert.That(MessageOf(outcome)).Contains("could not confirm");
    }

    [Test]
    public async Task Max_still_refuses_when_a_listed_model_is_not_OpenAI_attributed()
    {
        // The catalog listed the model under a non-OpenAI provider: this is a
        // proven negative, not a missing one.
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "max",
            harness: "codex",
            catalogEffortValues: ["low", "high"]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Refused>();
        await Assert.That(MessageOf(outcome)).Contains("not attributed to OpenAI");
    }

    [Test]
    [Arguments("max")]
    [Arguments("ultra")]
    public async Task Max_and_ultra_on_other_harnesses_are_not_known_valid_special_cases(string level)
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            level,
            harness: "claude-code",
            catalogEffortValues: []));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Warned>();
    }

    [Test]
    public async Task A_catalog_effort_value_is_accepted()
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "high",
            catalogEffortValues: ["low", "medium", "high"]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Accepted>();
    }

    [Test]
    public async Task A_level_outside_the_catalog_effort_values_refuses()
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "extreme",
            catalogEffortValues: ["low", "medium"]));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Refused>();
        await Assert.That(MessageOf(outcome)).IsNotEmpty();
    }

    [Test]
    public async Task A_level_with_no_catalog_data_warns_and_proceeds()
    {
        ReasoningValidationOutcome outcome = _validator.Validate(Input(
            "extreme",
            catalogEffortValues: []));

        await Assert.That(outcome).IsTypeOf<ReasoningValidationOutcome.Warned>();
        await Assert.That(MessageOf(outcome)).IsNotEmpty();
    }

    [Test]
    public async Task The_three_outcomes_cover_every_branch_of_the_callers_switch()
    {
        // A caller-style switch over the closed family: each variant has one
        // label and an unexpected one throws rather than being swallowed.
        ReasoningValidationOutcome[] outcomes =
        [
            _validator.Validate(Input("high", catalogEffortValues: ["high"])),
            _validator.Validate(Input("extreme", catalogEffortValues: [])),
            _validator.Validate(Input("")),
        ];

        string[] kinds = outcomes.Select(Describe).ToArray();
        await Assert.That(kinds).IsEquivalentTo(["accepted", "warned", "refused"]);
    }

    private static string Describe(ReasoningValidationOutcome outcome) => outcome switch
    {
        ReasoningValidationOutcome.Accepted => "accepted",
        ReasoningValidationOutcome.Warned => "warned",
        ReasoningValidationOutcome.Refused => "refused",
        _ => throw new InvalidOperationException($"unexpected outcome '{outcome.GetType().Name}'"),
    };

    private static string MessageOf(ReasoningValidationOutcome outcome) => outcome switch
    {
        ReasoningValidationOutcome.Warned warned => warned.Message,
        ReasoningValidationOutcome.Refused refused => refused.Message,
        _ => throw new InvalidOperationException($"unexpected outcome '{outcome.GetType().Name}'"),
    };
}
