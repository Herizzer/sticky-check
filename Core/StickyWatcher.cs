using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace StickyCheck;

/// <summary>
/// 后台守护（--watch）：常驻但零窗口，每 2 秒看一眼 Windows 便签进程；
/// 便签一起来而勾勾没在跑，就把勾勾拉起来。
/// 启动项被关掉后自己退出。
/// </summary>
internal sealed class StickyWatcher
{
    private const string GuiMutexName = @"Local\StickyCheck.SingleInstance";
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private bool _starting;
    private bool _wasRunning;
    private bool _firstCheck = true;

    public void Start()
    {
        _timer.Tick += (_, __) => Tick();
        _timer.Start();
        Tick();
    }

    private void Tick()
    {
        try
        {
            // 启动项被关掉后自己退出；刚起来的前 60 秒留点余地，免得注册表还没写完就退出
            if (!StartupReg.IsEnabled(StartupReg.WatchValueName))
            {
                if ((DateTime.UtcNow - _startedAt).TotalSeconds > 60) Stop();
                return;
            }

            bool running = StickyNotesRunning();
            // 只在“便签开始运行”时拉起勾勾（含开机时便签已经在跑的情况），
            // 手动关掉勾勾不会又被弹回来
            bool justStarted = running && (!_wasRunning || _firstCheck);
            _wasRunning = running;
            _firstCheck = false;

            if (!justStarted || _starting) return;
            if (GuiRunning()) return;

            _starting = true;
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length > 0)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                StateStore.Debug("watcher launched gui");
            }
        }
        catch (Exception ex)
        {
            StateStore.Log("watcher", ex);
        }
        finally
        {
            _starting = false;
        }
    }

    private void Stop()
    {
        _timer.Stop();
        System.Windows.Application.Current?.Shutdown();
    }

    private static bool StickyNotesRunning()
    {
        try
        {
            return Process.GetProcessesByName("Microsoft.Notes").Length > 0;
        }
        catch { return false; }
    }

    private static bool GuiRunning()
    {
        try
        {
            using var mutex = Mutex.OpenExisting(GuiMutexName);
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
