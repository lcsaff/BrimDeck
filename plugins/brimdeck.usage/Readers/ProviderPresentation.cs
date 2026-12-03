namespace BrimDeck.Core;

public static class ProviderPresentation
{
    extension(AppEntry entry)
    {
        public string Name => string.IsNullOrWhiteSpace(entry.DisplayName) ? ProviderCatalog.Name(entry.QuotaSource) : entry.DisplayName;
        public string ConfigurationKey => ProviderCatalog.ConfigurationKey(entry);
    }
}
