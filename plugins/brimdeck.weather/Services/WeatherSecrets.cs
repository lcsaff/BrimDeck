namespace BrimDeck.Core;

// 和风 API Key 与其它提供方密钥共用 DPAPI 存储：固定的 Guid 区别于每个配置行的随机实例 ID。
// 密钥不随 settings.json 或配置档案流转；「是否已配置」也由这里回答（HasKey），设置里不再另存一份布尔值。
public static class WeatherSecrets
{
    public static readonly Guid KeyId = new("6f1c9b0e-8a2d-4f57-b3a6-0d5e4a71cf92");
    private static IProviderSecrets? _store;
    // 密钥是 DPAPI 密文，每次读都要解密；「有没有 Key」会被反复问到（每个取数域一次、每次保存设置一次），
    // 这里缓存一次结果，Write 时立即作废，因此设置页里改动永远是最新的。
    private static bool? _present;
    public static void Use(IProviderSecrets store) { _store = store; _present = null; }
    public static string Key => _store?.Read(KeyId) ?? "";
    public static bool HasKey
    {
        get
        {
            if (_present is { } known) return known;
            bool present;
            // 读不出来（文件损坏、DPAPI 换了账户）时不缓存，交给调用方按「不知道」处理。
            try { present = Key.Length > 0; } catch { return false; }
            _present = present;
            return present;
        }
    }
    public static void Write(string key) { _store?.Write(KeyId, key.Trim()); _present = null; }
}
