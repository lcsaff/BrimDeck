using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Usage;

internal static class DesktopAccountChecks
{
    internal static void Run(string root)
    {
        var folder = Path.Combine(root, "desktop-fixtures");
        Directory.CreateDirectory(folder);
        var sources = (IDesktopSources)Activator.CreateInstance(typeof(UsagePlugin).Assembly.GetType("BrimDeck.Usage.UsageAccountSources")!, folder)!;
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var cursor = Path.Combine(folder, "Cursor");
            Directory.CreateDirectory(Path.Combine(cursor, "User", "globalStorage"));
            State(cursor, key);
            var database = Path.Combine(cursor, "User", "globalStorage", "state.vscdb");
            IntPtr db;
            if (sqlite3_open_v2(database, out db, 6, IntPtr.Zero) != 0) throw new IOException("Fixture database failed.");
            try
            {
                var token = "cursor-safe-storage:v1:" + Encrypt(key, "isolated-cursor-fixture");
                if (sqlite3_exec(db, "CREATE TABLE ItemTable (key TEXT,value TEXT); INSERT INTO ItemTable VALUES ('cursorAuth/accessToken','" + token + "');",
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) throw new IOException("Fixture insert failed.");
            }
            finally { sqlite3_close(db); }
            Check(sources.ReadCursorToken(database) == "isolated-cursor-fixture", "Cursor reads its own encrypted desktop token");
            var claude = Path.Combine(folder, "Claude");
            Directory.CreateDirectory(claude);
            State(claude, key);
            var cache = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["acct:fixture|client:org:https://api.anthropic.com:user:profile"] = new
                { token = "isolated-claude-fixture", expiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() }
            });
            File.WriteAllText(Path.Combine(claude, "config.json"), JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["oauth:tokenCacheV2"] = Encrypt(key, cache), ["lastKnownAccountUuid"] = "fixture"
            }));
            var locations = new DataLocations("", "", database, folder, Path.Combine(folder, "local"));
            Check(sources.ReadClaudeDesktop(locations).Credentials.Single().Token == "isolated-claude-fixture",
                "Claude reads its matching desktop account cache");
            var qoder = Path.Combine(folder, "Qoder");
            Directory.CreateDirectory(qoder);
            State(qoder, key);
            File.WriteAllBytes(Path.Combine(qoder, "auth.v1.dat"), Convert.FromBase64String(Encrypt(key, "isolated-qoder-fixture")));
            Check(sources.ReadQoderDesktopSignIn(qoder) == "isolated-qoder-fixture", "Qoder desktop sign-in is owned by the usage package");
            var protectedValue = ProtectedData.Protect(Encoding.UTF8.GetBytes("isolated-codeagent-fixture"), null, DataProtectionScope.CurrentUser);
            Check(sources.UnprotectUserData(Convert.ToBase64String(protectedValue)) == "isolated-codeagent-fixture",
                "CodeAgent user data reads through the package adapter");
            Check(sources.ReadCursorToken(Path.Combine(folder, "missing.db")) is null,
                "a missing desktop account leaves the source disconnected");
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static void State(string folder, byte[] key) => File.WriteAllText(Path.Combine(folder, "Local State"),
        JsonSerializer.Serialize(new { os_crypt = new { encrypted_key = Convert.ToBase64String(
            "DPAPI"u8.ToArray().Concat(ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser)).ToArray()) } }));

    private static string Encrypt(byte[] key, string value)
    {
        var plain = Encoding.UTF8.GetBytes(value);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plain, cipher, tag);
            return Convert.ToBase64String("v10"u8.ToArray().Concat(nonce).Concat(cipher).Concat(tag).ToArray());
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr arg, IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
}
