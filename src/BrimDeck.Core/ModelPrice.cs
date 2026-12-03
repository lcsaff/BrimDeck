namespace BrimDeck.Core;

// Prices are USD per token, as the remote catalog returns them and as the built-in prices are kept (BuiltIn).
public sealed record TokenPrices(decimal Input, decimal Output, decimal? CacheRead, decimal? CacheWrite, decimal? CacheWriteHour);
public sealed record PriceTier(long MinimumPromptTokens, TokenPrices Prices);
public sealed record ModelPrice(string Model, TokenPrices Prices, IReadOnlyList<PriceTier> Tiers)
{
    // DeepSeek's own prices depend on the hour of the request (Pricing.IsPeak); this is the price outside peak hours.
    public TokenPrices? OffPeakPrices { get; init; }
}
