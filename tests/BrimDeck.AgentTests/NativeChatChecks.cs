using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BrimDeck.Core.Notices;
using BrimDeck.Notices;

internal static partial class Program
{
    private static void CheckNativeChatSources(string data)
    {
        var owner = typeof(NoticesPlugin).Assembly;
        var vfs = owner.GetType("BrimDeck.Native.DingTalkVfs")!;
        var query = vfs.GetMethod("Query", BindingFlags.Public | BindingFlags.Static)!;
        var plainPath = Path.Combine(data, "chat-fixture-plain.db");
        var encryptedPath = Path.Combine(data, "chat-fixture-encrypted.db");
        nint db;
        if (sqlite3_open_v2(plainPath, out db, 6, 0) != 0) throw new IOException("Could not create the isolated chat fixture.");
        try
        {
            var sql = "PRAGMA page_size=4096; CREATE TABLE fixture(value TEXT); INSERT INTO fixture VALUES ('isolated message');";
            if (sqlite3_exec(db, sql, 0, 0, 0) != 0) throw new IOException("Could not write the isolated chat fixture.");
        }
        finally { sqlite3_close(db); }
        var key = RandomNumberGenerator.GetBytes(16);
        var plain = File.ReadAllBytes(plainPath);
        File.Delete(plainPath);
        try
        {
            using var aes = Aes.Create();
            aes.Key = key;
            File.WriteAllBytes(encryptedPath, aes.EncryptEcb(plain, PaddingMode.None));
            for (int cycle = 0; cycle < 2; cycle++)
            {
                var rows = (IReadOnlyList<string?[]>?)query.Invoke(null, [encryptedPath, key, Array.Empty<byte>(), "SELECT value FROM fixture"]);
                if (rows is not { Count: 1 } || rows[0][0] != "isolated message")
                    throw new InvalidOperationException("The packaged DingTalk VFS did not read its encrypted fixture.");
                var registered = (bool)vfs.GetField("s_registered", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                if (registered) throw new InvalidOperationException("The chat VFS retained callbacks after its query.");
            }
            Console.WriteLine("PASS the notices package reads encrypted DingTalk pages and releases native callbacks after each query");
            if (owner.GetType("BrimDeck.Core.Notices.DingTalkStore") is null ||
                owner.GetType("BrimDeck.Core.Notices.WeChatGateScan") is null ||
                owner.GetType("BrimDeck.Native.WeChatReader") is null)
                throw new InvalidOperationException("Chat source code is missing from the package.");
            Console.WriteLine("PASS chat database and accessibility adapters belong to the notices package");
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint state, nint error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(nint db);
}
