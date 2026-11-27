using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace StickyCheck;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 后台守护模式：不建窗口，只盯着便签进程
        if (e.Args.Any(a => string.Equals(a, "--watch", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            new StickyWatcher().Start();
            return;
        }

        // 单实例：再次双击时把已经开着的窗口叫到前面，而不是再开一个
        _singleInstance = new Mutex(true, @"Local\StickyCheck.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            ActivateExistingWindow();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandled;

        var window = new MainWindow(e.Args);
        MainWindow = window;
        window.Show();
    }

    private bool _reported;

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        StateStore.Log("unhandled", e.Exception);
        e.Handled = true;

        // 只提示一次，然后继续跑：贴纸挂掉比少一个功能更烦人
        if (_reported) return;
        _reported = true;
        MessageBox.Show("便签勾勾遇到一个错误，已记录并继续运行：\n\n" + e.Exception.Message +
                        "\n\n日志：\n" + StateStore.LogPath,
                        "便签勾勾", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static void ActivateExistingWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var cls = new StringBuilder(300);
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString().StartsWith("HwndWrapper[StickyCheck") && IsWindowVisible(h))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero) return;
        ShowWindow(found, SwRestore);
        SetForegroundWindow(found);
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr extra);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    private delegate bool EnumProc(IntPtr hwnd, IntPtr extra);
}
