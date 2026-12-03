using System.IO;
using System.Runtime.InteropServices;

namespace BrimDeck.Native;

internal static class WindowsToastDatabase
{
    private const string SenderQuery = """
        SELECT h.PrimaryId, n.ArrivalTime FROM Notification n
        JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Id = ?1 LIMIT 1
        """;
    private const string PayloadQuery = """
        SELECT n.Payload FROM Notification n
        JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Id = ?1 AND h.PrimaryId = ?2 LIMIT 1
        """;

    // Look up one notice from the Windows notification source. Open the current user's store read-only.
    public static IReadOnlyList<string?[]>? Read(uint id, string? sender)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Notifications", "wpndatabase.db");
        if (!File.Exists(path)) return null;
        nint db = 0, statement = 0;
        try
        {
            const int readOnly = 1, row = 100, done = 101;
            if (sqlite3_open_v2(path, out db, readOnly, 0) != 0) return null;
            sqlite3_busy_timeout(db, 1000);
            if (sqlite3_prepare_v2(db, sender is null ? SenderQuery : PayloadQuery, -1, out statement, 0) != 0 ||
                sqlite3_bind_int64(statement, 1, id) != 0 ||
                sender is not null && sqlite3_bind_text(statement, 2, sender, -1, -1) != 0) return null;
            return sqlite3_step(statement) switch
            {
                row when sender is null => [[Column(0), Column(1)]],
                row => [[Column(0)]],
                done => [],
                _ => null
            };
        }
        finally
        {
            if (statement != 0) sqlite3_finalize(statement);
            if (db != 0) sqlite3_close(db);
        }
        string? Column(int index) => Marshal.PtrToStringUTF8(sqlite3_column_text(statement, index));
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(nint db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_int64(nint statement, int index, long value);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_text(nint statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int length, nint destructor);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(nint statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint sqlite3_column_text(nint statement, int index);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(nint statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(nint db);
}
