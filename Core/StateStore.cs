using System.IO;
using System.Text.Json;

namespace StickyCheck;

public sealed class CategoryDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class AppState
{
    // 勾选记录：便签 id + 原文 -> 完成时间
    public Dictionary<string, long> Done { get; set; } = new();

    public bool HasPosition { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public bool Pinned { get; set; } = true;

    // 标签（便签卡片）顺序、置顶（可多个）、分类归属
    public List<string> Order { get; set; } = new();
    public List<string> PinnedNotes { get; set; } = new();
    public Dictionary<string, string> NoteCategory { get; set; } = new();
    public List<CategoryDef> Categories { get; set; } = new();

    // 界面状态
    public string SelectedCategory { get; set; } = "";
    public string View { get; set; } = "todo";

    // 启动行为
    public bool FollowSticky { get; set; } = true;
    public bool StartAtLogon { get; set; }
}

public static class StateStore
{
    /// <summary>调试/便携模式：设了 STICKYCHECK_STATE_DIR 就把它当作数据目录。</summary>
    public static bool Portable { get; } =
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STICKYCHECK_STATE_DIR"));

    public static string Dir { get; } = Portable
        ? Environment.GetEnvironmentVariable("STICKYCHECK_STATE_DIR")!
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickyCheck");

    public static string StatePath { get; } = Path.Combine(Dir, "state.json");
    public static string LogPath { get; } = Path.Combine(Dir, "error.log");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static AppState Load()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                var s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(StatePath), JsonOpts);
                if (s != null)
                {
                    s.Order ??= new List<string>();
                    s.PinnedNotes ??= new List<string>();
                    s.NoteCategory ??= new Dictionary<string, string>();
                    s.Categories ??= new List<CategoryDef>();
                    s.Done ??= new Dictionary<string, long>();
                    return s;
                }
            }
        }
        catch (Exception ex) { Log("load state", ex); }
        return new AppState();
    }

    public static void Save(AppState state)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string tmp = StatePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonOpts));
            File.Move(tmp, StatePath, overwrite: true);
        }
        catch (Exception ex) { Log("save state", ex); }
    }

    public static void Log(string what, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {what}: {ex}\n");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>轻量调试日志：设置 STICKYCHECK_DEBUG=1 时写入 debug.log。</summary>
    public static bool DebugEnabled { get; } =
        Environment.GetEnvironmentVariable("STICKYCHECK_DEBUG") == "1";

    public static void Debug(string message)
    {
        if (!DebugEnabled) return;
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, "debug.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
        }
        catch { /* 忽略 */ }
    }
}
