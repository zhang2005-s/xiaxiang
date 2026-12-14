using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace AiChatClient;

/// <summary>
/// 应用入口。这里只管一件事：同一时间只允许跑一个实例。
///
/// 两个进程同时写同一个 SQLite，轻则锁等待，重则互相覆盖，
/// 所以第二次启动会把已有窗口叫到前面，然后自己退出。
/// </summary>
public partial class App : Application
{
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        const string mutexName = @"Local\Xiaxiang.SingleInstance";

        _instanceMutex = new Mutex(initiallyOwned: true, mutexName, out var isFirstInstance);

        if (!isFirstInstance)
        {
            BringExistingWindowToFront();
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 不是持有者（正常流程不会走到这里）
        }

        _instanceMutex?.Dispose();
        _instanceMutex = null;

        base.OnExit(e);
    }

    /// <summary>把已经开着的那一个窗口叫到前面来。</summary>
    private static void BringExistingWindowToFront()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("Xiaxiang"))
            {
                if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero)
                {
                    continue;
                }

                ShowWindow(process.MainWindowHandle, SwRestore);
                SetForegroundWindow(process.MainWindowHandle);
                return;
            }
        }
        catch
        {
            // 找不到就算了，用户自己切过去
        }
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}