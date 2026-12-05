namespace HarnessShifter.Launcher.Core.Providers.Models;

public sealed record ModelCatalog(IReadOnlyList<ModelCatalogEntry> Models, DateTimeOffset FetchedAt);
