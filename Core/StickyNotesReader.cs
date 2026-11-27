using System.IO;

namespace StickyCheck;

/// <summary>
/// 只读读取 Windows 便签（Microsoft.StickyNotes）数据库。
/// 便签应用运行时会独占 WAL，所以先把 plum.sqlite + -wal + -shm 复制到自己的缓存目录，
/// 再在副本上做只读查询；全程不写用户的便签数据。
/// </summary>
public sealed class StickyNotesReader
{
    /// <summary>调试用：STICKYCHECK_LOCALSTATE 指向另一份便签数据目录（例如复制出来的库）。</summary>
    private static readonly string LocalState = ResolveLocalState();

    private static string ResolveLocalState()
    {
        string? custom = Environment.GetEnvironmentVariable("STICKYCHECK_LOCALSTATE");
        if (!string.IsNullOrWhiteSpace(custom)) return custom;
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages", "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe", "LocalState");
    }

    private static readonly string[] DbFiles = { "plum.sqlite", "plum.sqlite-wal", "plum.sqlite-shm" };

    private readonly string _cacheDir = Path.Combine(StateStore.Dir, "cache");
    private string _cacheDb => Path.Combine(_cacheDir, "plum.sqlite");

    public string LocalStateDir => LocalState;
    public bool Installed => Directory.Exists(LocalState) && File.Exists(Path.Combine(LocalState, "plum.sqlite"));

    /// <summary>源库指纹：文件长度 + 最后写入时间，用来判断要不要重新读。</summary>
    public string Stamp()
    {
        var parts = new List<string>();
        foreach (var f in DbFiles)
        {
            var fi = new FileInfo(Path.Combine(LocalState, f));
            parts.Add(fi.Exists ? $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : "-");
        }
        return string.Join("|", parts);
    }

    public Snapshot Read(IReadOnlyDictionary<string, long> doneMap)
    {
        if (!Installed)
        {
            return new Snapshot
            {
                Ok = false,
                Error = "没有找到 Windows 便签的数据目录。请先打开「便签」应用并使用过一次。",
            };
        }

        try
        {
            CopyLiveFiles();
        }
        catch (Exception ex)
        {
            StateStore.Log("copy db", ex);
            return new Snapshot { Ok = false, Error = "读取便签数据库失败：" + ex.Message };
        }

        try
        {
            var rows = Sql.Query(_cacheDb,
                "SELECT Id, IFNULL(Text,''), IFNULL(Theme,'Yellow'), IFNULL(UpdatedAt,0) " +
                "FROM Note WHERE IFNULL(DeletedAt,0)=0 ORDER BY UpdatedAt DESC");

            var notes = new List<NoteCardModel>();
            foreach (var r in rows)
            {
                if (r.Length < 4) continue;
                string id = r[0];
                if (string.IsNullOrWhiteSpace(id)) continue;
                long updated = long.TryParse(r[3], out long u) ? u : 0;
                var note = NotesParser.Parse(id, r[2], r[1], updated, doneMap);
                if (note.Todos.Count == 0 && note.Rows.Count == 0) continue;
                notes.Add(note);
            }

            // 有未完成待办的便签排前面，其余按更新时间
            notes.Sort((a, b) =>
            {
                int ai = a.Todos.Count(t => !t.Done), bi = b.Todos.Count(t => !t.Done);
                if ((ai > 0) != (bi > 0)) return ai > 0 ? -1 : 1;
                return b.UpdatedAt.CompareTo(a.UpdatedAt);
            });

            return new Snapshot { Ok = true, Notes = notes };
        }
        catch (Exception ex)
        {
            StateStore.Log("query db", ex);
            return new Snapshot { Ok = false, Error = "解析便签数据库失败：" + ex.Message };
        }
    }

    private void CopyLiveFiles()
    {
        Directory.CreateDirectory(_cacheDir);
        Exception? last = null;

        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                foreach (var name in DbFiles)
                {
                    string src = Path.Combine(LocalState, name);
                    string dst = Path.Combine(_cacheDir, name);
                    if (!File.Exists(src))
                    {
                        if (File.Exists(dst)) File.Delete(dst);
                        continue;
                    }
                    CopyShared(src, dst);
                }
                return;
            }
            catch (IOException ex)
            {
                last = ex;
                Thread.Sleep(60);
            }
        }

        if (last != null) throw last;
    }

    private static void CopyShared(string src, string dst)
    {
        string tmp = dst + ".tmp";
        using (var input = new FileStream(src, FileMode.Open, FileAccess.Read,
                                          FileShare.ReadWrite | FileShare.Delete))
        using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            input.CopyTo(output);
        }
        File.Move(tmp, dst, overwrite: true);
    }
}
