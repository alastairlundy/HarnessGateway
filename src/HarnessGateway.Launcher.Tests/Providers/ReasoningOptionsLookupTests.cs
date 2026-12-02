using HarnessGateway.Launcher.Core.Providers.Models;
using HarnessGateway.Launcher.Tests.Fakes;
using ModelsDotDevSharp;

namespace HarnessGateway.Launcher.Tests.Providers;

/// <summary>
/// The shared effort-values query reads the snapshot the catalog cache has
/// on disk. Seeding uses the cache's own fake repository seam, and the
/// lookups use a second repository holding different data, so a value from
/// the seeded catalog proves the read came from the snapshot rather than
/// from a fetch.
/// </summary>
public class ReasoningOptionsLookupTests
{
    private static string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"HarnessGateway-effortlookup-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static AICatalog Catalog(string providerId, params AIModelInfo[] models)
    {
        AICatalog catalog = new();
        catalog.Providers[providerId] = new AIProviderInfo
        {
            Id = providerId,
            Name = providerId,
            Models = models,
        };
        return catalog;
    }

    private static AIModelReasoningOption Effort(params string[] values) =>
        new()
        {
            Type = AIModelReasoningOptionType.Effort,
            Values = values,
        };

    private static async Task SeedAsync(string dir, AICatalog catalog)
    {
        CatalogCacheResult seeded = await QualificationDeps.Cache(dir, catalog).GetCatalogAsync();
        await Assert.That(seeded.Catalog).IsNotNull();
        await Assert.That(File.Exists(Path.Combine(dir, "models-dev-catalog.json"))).IsTrue();
    }

    private static ReasoningOptionsLookup Lookup(string dir, AICatalog? fetchedCatalog = null) =>
        new(QualificationDeps.Cache(dir, fetchedCatalog));

    [Test]
    public async Task Effort_values_come_from_the_cached_snapshot_without_fetching()
    {
        string dir = CreateTempDir();
        try
        {
            AICatalog cached = Catalog("anthropic", new AIModelInfo
            {
                Id = "claude-sonnet-4-5",
                ReasoningOptions =
                [
                    Effort("low", "medium", "high"),
                    new AIModelReasoningOption
                    {
                        Type = AIModelReasoningOptionType.BudgetTokens,
                        Min = 1024,
                        Max = 8192,
                    },
                ],
            });
            await SeedAsync(dir, cached);

            // A fetch would serve this catalog instead, so the seeded values
            // below can only have come from the snapshot on disk.
            AICatalog fetched = Catalog("anthropic", new AIModelInfo
            {
                Id = "claude-sonnet-4-5",
                ReasoningOptions = [Effort("minimal")],
            });
            ModelEffortValues result = await Lookup(dir, fetched)
                .GetAsync("anthropic/claude-sonnet-4-5");

            await Assert.That(result.HasData).IsTrue();
            await Assert.That(result.Values.Count).IsEqualTo(3);
            await Assert.That(result.Values[0]).IsEqualTo("low");
            await Assert.That(result.Values[1]).IsEqualTo("medium");
            await Assert.That(result.Values[2]).IsEqualTo("high");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Model_without_effort_values_reports_no_data()
    {
        string dir = CreateTempDir();
        try
        {
            AICatalog cached = Catalog("openai", new AIModelInfo
            {
                Id = "gpt-4o",
                ReasoningOptions =
                [
                    new AIModelReasoningOption { Type = AIModelReasoningOptionType.Toggle },
                ],
            });
            await SeedAsync(dir, cached);

            ModelEffortValues result = await Lookup(dir).GetAsync("openai/gpt-4o");

            await Assert.That(result.HasData).IsFalse();
            await Assert.That(result.Values.Count).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Unknown_model_reports_no_data()
    {
        string dir = CreateTempDir();
        try
        {
            await SeedAsync(dir, Catalog("anthropic", new AIModelInfo
            {
                Id = "claude-sonnet-4-5",
                ReasoningOptions = [Effort("low", "high")],
            }));

            ModelEffortValues result = await Lookup(dir).GetAsync("openai/ghost-model");

            await Assert.That(result.HasData).IsFalse();
            await Assert.That(result.Values.Count).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Effort_entry_with_no_values_still_reports_data()
    {
        string dir = CreateTempDir();
        try
        {
            await SeedAsync(dir, Catalog("openai", new AIModelInfo
            {
                Id = "gpt-5",
                ReasoningOptions = [Effort()],
            }));

            ModelEffortValues result = await Lookup(dir).GetAsync("openai/gpt-5");

            await Assert.That(result.HasData).IsTrue();
            await Assert.That(result.Values.Count).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Bare_model_id_resolves_through_the_cached_snapshot()
    {
        string dir = CreateTempDir();
        try
        {
            await SeedAsync(dir, Catalog("anthropic", new AIModelInfo
            {
                Id = "claude-sonnet-4-5",
                CanonicalModelId = "anthropic/claude-sonnet-4-5",
                ReasoningOptions = [Effort("medium", "high")],
            }));

            ModelEffortValues result = await Lookup(dir).GetAsync("claude-sonnet-4-5");

            await Assert.That(result.HasData).IsTrue();
            await Assert.That(result.Values.Count).IsEqualTo(2);
            await Assert.That(result.Values[0]).IsEqualTo("medium");
            await Assert.That(result.Values[1]).IsEqualTo("high");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Cold_cache_reports_no_data_without_fetching()
    {
        string dir = CreateTempDir();
        try
        {
            ReasoningOptionsLookup lookup = Lookup(dir, Catalog("anthropic", new AIModelInfo
            {
                Id = "claude-sonnet-4-5",
                ReasoningOptions = [Effort("low")],
            }));

            ModelEffortValues result = await lookup.GetAsync("anthropic/claude-sonnet-4-5");

            await Assert.That(result.HasData).IsFalse();
            await Assert.That(result.Values.Count).IsEqualTo(0);
            await Assert.That(File.Exists(Path.Combine(dir, "models-dev-catalog.json"))).IsFalse();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Authoritative_lookup_fetches_on_a_cold_cache_and_saves_the_snapshot()
    {
        string dir = CreateTempDir();
        try
        {
            AICatalog fetched = Catalog("anthropic", new AIModelInfo
            {
                Id = "claude-sonnet-4-5",
                ReasoningOptions = [Effort("low")],
            });

            ModelEffortValues result = await Lookup(dir, fetched)
                .GetFromAuthoritativeCatalogAsync("anthropic/claude-sonnet-4-5");

            await Assert.That(result.HasData).IsTrue();
            await Assert.That(result.Values.Count).IsEqualTo(1);
            await Assert.That(result.Values[0]).IsEqualTo("low");
            await Assert.That(
                File.Exists(Path.Combine(dir, "models-dev-catalog.json"))).IsTrue();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
