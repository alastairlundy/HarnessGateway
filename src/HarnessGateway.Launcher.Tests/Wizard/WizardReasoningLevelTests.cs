using HarnessGateway.Launcher.Core.Adapters.Abstractions;
using HarnessGateway.Launcher.Core.Providers.Models;
using HarnessGateway.Launcher.Core.Settings;
using HarnessGateway.Launcher.Tests.Fakes;
using HarnessGateway.Launcher.Wizard;
using HarnessGateway.Launcher.Wizard.Models;
using ModelsDotDevSharp;
using ModelsDotDevSharp.Abstractions;

namespace HarnessGateway.Launcher.Tests.Wizard;

/// <summary>
/// The wizard's last step asks for a reasoning level only when the launch can
/// actually carry one, offers what the shared catalog lookup says the picked
/// model supports, and keeps the answer on the result alone.
/// </summary>
public class WizardReasoningLevelTests
{
    private const string ModelId = "claude-sonnet-4-5";
    private const string LevelPrompt = "Reasoning level:";
    private const string FreeTextPrompt = "Reasoning level (optional):";
    private const string NoLevel = "[none]";
    private const string ManualLevel = "[manual]";

    private static string CreateTempDir()
    {
        string dir = Path.Combine(
            Path.GetTempPath(), $"HarnessGateway-wizard-level-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static AICatalog CatalogWithEffort(string modelId, params string[] values)
    {
        AICatalog catalog = new();
        catalog.Providers["anthropic"] = new AIProviderInfo
        {
            Id = "anthropic",
            Name = "anthropic",
            Models =
            [
                new AIModelInfo
                {
                    Id = modelId,
                    ReasoningOptions =
                    [
                        new AIModelReasoningOption
                        {
                            Type = AIModelReasoningOptionType.Effort,
                            Values = values,
                        },
                    ],
                },
            ],
        };
        return catalog;
    }

    private static AICatalog CatalogWithoutEffort(string modelId)
    {
        AICatalog catalog = new();
        catalog.Providers["anthropic"] = new AIProviderInfo
        {
            Id = "anthropic",
            Name = "anthropic",
            Models =
            [
                new AIModelInfo
                {
                    Id = modelId,
                    ReasoningOptions =
                    [
                        new AIModelReasoningOption { Type = AIModelReasoningOptionType.Toggle },
                    ],
                },
            ],
        };
        return catalog;
    }

    private static async Task<ReasoningOptionsLookup> SeedLookupAsync(string dir, AICatalog catalog)
    {
        CatalogCacheResult seeded = await QualificationDeps.Cache(dir, catalog).GetCatalogAsync();
        await Assert.That(seeded.Catalog).IsNotNull();
        return QualificationDeps.Lookup(dir);
    }

    private static LauncherSettings SettingsWithSavedKey() =>
        WizardTestHelper.CreateDefaultSettings(apiKey: "hgkey:default");

    [Test]
    public async Task Level_prompt_follows_the_model_step_and_defaults_to_none()
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            ReasoningOptionsLookup lookup = await SeedLookupAsync(
                cacheDir, CatalogWithEffort(ModelId, "low", "medium", "high"));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                "ClaudeCode", requiresModel: true, commandName: "claude-code");
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice("ClaudeCode");
            console.EnqueueText(ModelId);
            // No answer enqueued for the level: the first choice, "[none]", is
            // the default a bare Enter selects.

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsNull();

            List<PromptLogEntry> prompts = [.. console.Prompts];
            int modelIndex = prompts.FindIndex(
                p => p.Title == "Enter model name (required):");
            int levelIndex = prompts.FindIndex(p => p.Title == LevelPrompt);
            await Assert.That(modelIndex).IsGreaterThan(-1);
            await Assert.That(levelIndex).IsEqualTo(modelIndex + 1);

            IReadOnlyList<ConsoleChoice> choices = console.Prompts[levelIndex].Choices;
            await Assert.That(choices.Count).IsEqualTo(5);
            await Assert.That(choices[0].Name).IsEqualTo(NoLevel);
            await Assert.That(choices[0].Annotation).IsEqualTo("do not set a reasoning level");
            await Assert.That(choices[1].Name).IsEqualTo("low");
            await Assert.That(choices[2].Name).IsEqualTo("medium");
            await Assert.That(choices[3].Name).IsEqualTo("high");
            await Assert.That(choices[4].Name).IsEqualTo(ManualLevel);
            await Assert.That(choices[4].Annotation)
                .IsEqualTo("enter a level the catalog does not list");
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    [Arguments("claude-code")]
    [Arguments("codex")]
    [Arguments("copilot")]
    [Arguments("pi")]
    public async Task Level_prompt_is_offered_when_the_harness_declares_a_mechanism(string commandName)
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            ReasoningOptionsLookup lookup = await SeedLookupAsync(
                cacheDir, CatalogWithEffort(ModelId, "low", "high"));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                commandName, requiresModel: true, commandName: commandName);
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice(commandName);
            console.EnqueueText(ModelId);

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.AgentCommandName).IsEqualTo(commandName);
            await Assert.That(
                console.Prompts.Count(p => p.Title == LevelPrompt)).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    [Arguments("kilo")]
    [Arguments("opencode")]
    public async Task Level_prompt_is_skipped_when_the_harness_has_no_mechanism(string commandName)
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            ReasoningOptionsLookup lookup = await SeedLookupAsync(
                cacheDir, CatalogWithEffort(ModelId, "low", "high"));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                commandName, requiresModel: true, commandName: commandName);
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice(commandName);
            console.EnqueueText(ModelId);

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsNull();
            await Assert.That(console.Prompts.Any(p =>
                p.Title == LevelPrompt || p.Title == FreeTextPrompt)).IsFalse();
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    public async Task Picked_catalog_level_is_carried_on_the_result_without_writing_settings()
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            ReasoningOptionsLookup lookup = await SeedLookupAsync(
                cacheDir, CatalogWithEffort(ModelId, "low", "medium", "high"));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                "ClaudeCode", requiresModel: true, commandName: "claude-code");
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice("ClaudeCode");
            console.EnqueueChoice("default");
            console.EnqueueText(ModelId);
            console.EnqueueChoice("high");

            string before = Convert.ToBase64String(File.ReadAllBytes(store.SettingsFilePath));
            WizardResult? result = await pipeline.RunAsync();
            string after = Convert.ToBase64String(File.ReadAllBytes(store.SettingsFilePath));

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsEqualTo("high");
            await Assert.That(after).IsEqualTo(before);
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    public async Task Cold_cache_fetches_the_catalog_and_offers_its_effort_values()
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            // No snapshot on disk. The authoritative read fetches and saves
            // the catalog, so the level step offers its effort values and a
            // later launch can read the same snapshot.
            ReasoningOptionsLookup lookup = new(
                QualificationDeps.Cache(cacheDir, CatalogWithEffort(ModelId, "low")));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                "ClaudeCode", requiresModel: true, commandName: "claude-code");
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice("ClaudeCode");
            console.EnqueueChoice("default");
            console.EnqueueText(ModelId);
            console.EnqueueChoice("low");

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsEqualTo("low");
            List<PromptLogEntry> prompts = [.. console.Prompts];
            int levelIndex = prompts.FindIndex(p => p.Title == LevelPrompt);
            await Assert.That(levelIndex).IsGreaterThan(-1);
            await Assert.That(console.Prompts[levelIndex].Choices.Select(c => c.Name))
                .IsEquivalentTo([NoLevel, "low", ManualLevel]);
            await Assert.That(
                console.Prompts.Any(p => p.Title == FreeTextPrompt)).IsFalse();
            await Assert.That(
                File.Exists(Path.Combine(cacheDir, "models-dev-catalog.json"))).IsTrue();
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    public async Task Model_without_catalog_effort_data_offers_free_text()
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            ReasoningOptionsLookup lookup = await SeedLookupAsync(
                cacheDir, CatalogWithoutEffort(ModelId));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                "ClaudeCode", requiresModel: true, commandName: "claude-code");
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice("ClaudeCode");
            console.EnqueueText(ModelId);
            console.EnqueueText("verbatim-level");

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsEqualTo("verbatim-level");
            await Assert.That(
                console.Prompts.Count(p => p.Title == FreeTextPrompt)).IsEqualTo(1);
            await Assert.That(
                console.Prompts.Any(p => p.Title == LevelPrompt)).IsFalse();
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    public async Task Manual_entry_reaches_a_pinned_level_the_catalog_does_not_list()
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            // The catalog lists effort values but not Claude Code's pinned
            // ultracode. The manual entry is the way to reach it; the
            // launch-time validator still decides whether it is allowed.
            ReasoningOptionsLookup lookup = await SeedLookupAsync(
                cacheDir, CatalogWithEffort(ModelId, "low", "high"));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                "ClaudeCode", requiresModel: true, commandName: "claude-code");
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice("ClaudeCode");
            console.EnqueueChoice("default");
            console.EnqueueText(ModelId);
            console.EnqueueChoice(ManualLevel);
            console.EnqueueText("ultracode");

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsEqualTo("ultracode");
            List<PromptLogEntry> prompts = [.. console.Prompts];
            int levelIndex = prompts.FindIndex(p => p.Title == LevelPrompt);
            await Assert.That(levelIndex).IsGreaterThan(-1);
            await Assert.That(prompts[levelIndex + 1].Title).IsEqualTo(FreeTextPrompt);
            await Assert.That(
                prompts.Count(p => p.Title == FreeTextPrompt)).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    [Test]
    public async Task Failed_catalog_fetch_is_reported_before_the_level_prompt()
    {
        string cacheDir = CreateTempDir();
        (string tempDir, SettingsStore store, FakeSecureKeyStore keyStore) =
            WizardTestHelper.CreateTestEnvironment(SettingsWithSavedKey());
        keyStore.Seed("hgkey:default", "saved-key");
        try
        {
            // No snapshot and a repository that throws: the authoritative read
            // degrades to no data, and the wizard must say why before it asks
            // for free text.
            ReasoningOptionsLookup lookup = new(
                new CatalogCache(
                    new FailingCatalogRepository(),
                    TimeProvider.System,
                    Path.Combine(cacheDir, "models-dev-catalog.json")));
            TestConsole console = new TestConsole();
            IHarnessAdapter adapter = WizardTestHelper.CreateTestAdapter(
                "ClaudeCode", requiresModel: true, commandName: "claude-code");
            WizardPipeline pipeline = new WizardPipeline(
                console, [adapter], store, keyStore, reasoningOptionsLookup: lookup);

            console.EnqueueChoice("ClaudeCode");
            console.EnqueueText(ModelId);
            console.EnqueueText("typed-level");

            WizardResult? result = await pipeline.RunAsync();

            await Assert.That(result).IsNotNull();
            await Assert.That(result.ReasoningLevel).IsEqualTo("typed-level");
            await Assert.That(
                console.ErrorMessages.Any(m => m.Contains(CatalogCache.DegradedWarning))).IsTrue();
            await Assert.That(
                console.Prompts.Any(p => p.Title == FreeTextPrompt)).IsTrue();
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(cacheDir, true);
        }
    }

    private sealed class FailingCatalogRepository : ICatalogRepository
    {
        public Task<AICatalog> GetCatalogAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("the catalog fetch failed");
    }
}
