using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Wire compatibility for prices.json in v1 backups. Works with a retained data file even
// when the usage package has been uninstalled. Catalogs, costing and refresh live in that package.
public static class ManualPriceBackup
{
    public const string FileName = "manual-model-prices.json";
    public static string Normalize(string model)
    {
        var value = model.Trim().ToLowerInvariant();
        return value.StartsWith("claude-", StringComparison.Ordinal) || value.StartsWith("anthropic/claude-", StringComparison.Ordinal)
            ? Regex.Replace(value, @"(?<=\d)\.(?=\d)", "-") : value;
    }
    public static bool ValidPrices(TokenPrices? prices) => prices is not null &&
        prices.Input is >= 0 and <= 1000 && prices.Output is >= 0 and <= 1000 &&
        (prices.CacheRead is null or >= 0 and <= 1000) && (prices.CacheWrite is null or >= 0 and <= 1000) &&
        (prices.CacheWriteHour is null or >= 0 and <= 1000);
    public static bool ValidModel(ModelPrice? model) => model is not null && !string.IsNullOrWhiteSpace(model.Model) &&
        ValidPrices(model.Prices) && model.Tiers is not null && model.Tiers.All(t => t is not null && t.MinimumPromptTokens >= 0 && ValidPrices(t.Prices)) &&
        (model.OffPeakPrices is null || ValidPrices(model.OffPeakPrices));


    public static Dictionary<string, ModelPrice> Read(string directory)
    {
        var file = Path.Combine(directory, FileName);
        if (!File.Exists(file)) return new(StringComparer.OrdinalIgnoreCase);
        var models = JsonSerializer.Deserialize<List<ModelPrice>>(File.ReadAllText(file));
        if (models is null || models.Any(m => !ValidModel(m)) || models.Select(m => Normalize(m.Model)).Distinct().Count() != models.Count)
            throw new InvalidDataException();
        return models.ToDictionary(m => Normalize(m.Model), StringComparer.OrdinalIgnoreCase);
    }

    public static int Merge(string directory, Dictionary<string, ModelPrice> current, IEnumerable<ModelPrice> models)
    {
        var merged = 0;
        foreach (var model in models)
        {
            if (!ValidModel(model) || !Regex.IsMatch(model.Model.Trim(), @"^[A-Za-z0-9][A-Za-z0-9._:/+\-]{0,199}$")) continue;
            current[Normalize(model.Model)] = new(model.Model.Trim(), model.Prices, []);
            merged++;
        }
        if (merged == 0) return 0;
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, FileName), temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(current.Values.ToArray(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, file, true);
        return merged;
    }
}
