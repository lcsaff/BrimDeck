using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BrimDeck.Core;
using BrimDeck.Usage;

internal static class NativeTraeChecks
{
    internal static void Run(string directory)
    {
        string plainPath = System.IO.Path.Combine(directory, "plain.db"), encryptedPath = plainPath + ".cipher";
        if (sqlite3_open_v2(plainPath, out nint db, 6, 0) != 0) throw new InvalidOperationException("Cannot create SQLite fixture.");
        try
        {
            int reserve = 80;
            if (sqlite3_file_control(db, "main", 38, ref reserve) != 0 ||
                sqlite3_exec(db, "PRAGMA page_size=4096; VACUUM; CREATE TABLE fixture(value TEXT); INSERT INTO fixture VALUES ('native trae fixture');", 0, 0, 0) != 0)
                throw new InvalidOperationException("Cannot prepare SQLCipher-compatible fixture.");
        }
        finally { sqlite3_close(db); }
        var bytes = System.IO.File.ReadAllBytes(plainPath);
        Check(bytes[20] == 80, "the native fixture reserves SQLCipher page metadata");
        try
        {
            var encrypt = typeof(TraeUsage).GetMethod("EncryptBytes", BindingFlags.Static | BindingFlags.NonPublic)!;
            System.IO.File.WriteAllBytes(encryptedPath, (byte[])encrypt.Invoke(null, [bytes, null])!);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); System.IO.File.Delete(plainPath); }
        var assembly = typeof(UsagePlugin).Assembly;
        var adapterType = assembly.GetType("BrimDeck.Native.DesktopSources", true)!;
        var adapter = Activator.CreateInstance(adapterType, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null, [null, null, null], null)!;
        var query = adapterType.GetMethod("QueryTraeDatabase")!;
        var vfsType = assembly.GetType("BrimDeck.Native.TraeSqliteFiles", true)!;
        string name = (string)vfsType.GetField("VfsName", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        IReadOnlyList<string?[]>? Read(string sql) => (IReadOnlyList<string?[]>?)query.Invoke(adapter, [encryptedPath, sql]);
        Check(Read("SELECT value FROM fixture") is [{ Length: 1 } row] && row[0] == "native trae fixture",
            "the packaged Trae adapter queries encrypted pages through SQLite");
        Check(sqlite3_vfs_find(name) == 0, "successful queries unregister plugin callbacks before returning");
        Check(Read("SELECT missing FROM fixture") is null && sqlite3_vfs_find(name) == 0,
            "failed queries also unregister plugin callbacks");
        Check(Read("SELECT value FROM fixture WHERE 1=1") is [{ Length: 1 } again] && again[0] == "native trae fixture" && sqlite3_vfs_find(name) == 0,
            "the plugin can register and release another native query after failure");
        var cached = Read("SELECT value FROM fixture");
        Check(cached is [{ Length: 1 }] && sqlite3_vfs_find(name) == 0, "cached Trae results require no retained native VFS");
    }
    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_file_control(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int op, ref int value);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint state, nint error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(nint db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern nint sqlite3_vfs_find([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
}
