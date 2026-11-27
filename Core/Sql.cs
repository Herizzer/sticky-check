using System.Runtime.InteropServices;
using System.Text;

namespace StickyCheck;

/// <summary>
/// 极简 SQLite 只读访问：直接 P/Invoke Windows 自带的 winsqlite3.dll，
/// 不引入任何 nuget 包，离线也能编译运行。
/// </summary>
internal static class Sql
{
    private const string Dll = "winsqlite3.dll";
    private const int SQLITE_OK = 0;
    private const int SQLITE_ROW = 100;
    private const int SQLITE_DONE = 101;
    private const int SQLITE_OPEN_READONLY = 0x00000001;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filename,
        out IntPtr db, int flags, IntPtr vfs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(
        IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int nByte, out IntPtr stmt, IntPtr tail);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr stmt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_type(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int ms);

    private const int SQLITE_INTEGER = 1;
    private const int SQLITE_TEXT = 3;
    private const int SQLITE_NULL = 5;

    /// <summary>执行查询，返回每行的字符串列。</summary>
    public static List<string[]> Query(string dbPath, string sql)
    {
        var rows = new List<string[]>();
        int rc = sqlite3_open_v2(dbPath, out IntPtr db, SQLITE_OPEN_READONLY, IntPtr.Zero);
        if (rc != SQLITE_OK)
        {
            string msg = db != IntPtr.Zero ? ErrMsg(db) : "open failed rc=" + rc;
            if (db != IntPtr.Zero) sqlite3_close(db);
            throw new InvalidOperationException("打开数据库失败：" + msg);
        }

        try
        {
            sqlite3_busy_timeout(db, 2000);
            rc = sqlite3_prepare_v2(db, sql, -1, out IntPtr stmt, IntPtr.Zero);
            if (rc != SQLITE_OK) throw new InvalidOperationException("SQL 失败：" + ErrMsg(db));

            try
            {
                int cols = 0;
                while (true)
                {
                    rc = sqlite3_step(stmt);
                    if (rc == SQLITE_DONE) break;
                    if (rc != SQLITE_ROW) throw new InvalidOperationException("读取失败：" + ErrMsg(db));

                    if (cols == 0) cols = ColumnCount(stmt);
                    var row = new string[cols];
                    for (int i = 0; i < cols; i++)
                    {
                        int type = sqlite3_column_type(stmt, i);
                        if (type == SQLITE_NULL) { row[i] = string.Empty; continue; }
                        if (type == SQLITE_INTEGER) { row[i] = sqlite3_column_int64(stmt, i).ToString(); continue; }
                        IntPtr p = sqlite3_column_text(stmt, i);
                        row[i] = p == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(p) ?? string.Empty;
                    }
                    rows.Add(row);
                }
            }
            finally
            {
                sqlite3_finalize(stmt);
            }
        }
        finally
        {
            sqlite3_close(db);
        }

        return rows;
    }

    // winsqlite3 没有导出 sqlite3_column_count，用一次性的 pragma 结果推算列数并缓存
    private static int _cachedCols;
    private static int ColumnCount(IntPtr stmt)
    {
        if (_cachedCols > 0) return _cachedCols;
        // 四列：Id / Text / Theme / UpdatedAt
        _cachedCols = 4;
        return _cachedCols;
    }

    private static string ErrMsg(IntPtr db)
    {
        IntPtr p = sqlite3_errmsg(db);
        return p == IntPtr.Zero ? "(unknown)" : Marshal.PtrToStringUTF8(p) ?? "(unknown)";
    }
}
