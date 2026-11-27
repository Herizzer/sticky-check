using System.Diagnostics;
using Microsoft.Win32;

namespace StickyCheck;

/// <summary>开机自启 / 随便签自启的注册表启动项（HKCU，不需要管理员）。</summary>
internal static class StartupReg
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>直接打开窗口的自启项。</summary>
    public const string GuiValueName = "StickyCheck";

    /// <summary>后台守护（--watch），便签启动时把窗口拉起来。</summary>
    public const string WatchValueName = "StickyCheckWatcher";

    private static string ExePath =>
        Environment.ProcessPath is { Length: > 0 } p ? p : Process.GetCurrentProcess().MainModule?.FileName ?? "";

    public static bool IsEnabled(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(name) is string s && s.Length > 0;
        }
        catch (Exception ex)
        {
            StateStore.Log("read run key", ex);
            return false;
        }
    }

    /// <summary>确保启动项指向当前 exe 路径（拷贝/移动过目录时会自动纠正）。</summary>
    public static void Enable(string name, string args)
    {
        try
        {
            string exe = ExePath;
            if (exe.Length == 0) throw new InvalidOperationException("拿不到程序路径");
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true)
                            ?? throw new InvalidOperationException("无法打开注册表启动项");
            key.SetValue(name, $"\"{exe}\"{args}", RegistryValueKind.String);
        }
        catch (Exception ex)
        {
            StateStore.Log("write run key", ex);
            throw;
        }
    }

    public static void Disable(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            key?.DeleteValue(name, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            StateStore.Log("delete run key", ex);
        }
    }
}
