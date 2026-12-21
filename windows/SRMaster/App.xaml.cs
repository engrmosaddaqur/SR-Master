using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace SRMaster;

public partial class App : Application
{
    private const string MutexName = @"Local\SRMaster_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\SRMaster_Activate_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _exitListenerEvent;
    private Thread? _activateListenerThread;
    private MainWindow? _mainWindow;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // Bring the already-running System Tray instance to the foreground
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                existing.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        // Keep app alive in the Windows System Tray until explicitly exited
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        bool startInTray = e.Args.Any(a =>
            string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "/tray", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));

        _mainWindow = new MainWindow(startInTray);
        MainWindow = _mainWindow;

        if (!startInTray)
        {
            _mainWindow.Show();
        }
        else
        {
            _mainWindow.EnsureHandleInitializedForTray();
        }

        StartActivateListener();

        SessionEnding += (_, _) =>
        {
            _mainWindow?.ForceExitApp();
        };
    }

    private void StartActivateListener()
    {
        try
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            _exitListenerEvent = new ManualResetEvent(false);
            var handles = new WaitHandle[] { _activateEvent, _exitListenerEvent };

            _activateListenerThread = new Thread(() =>
            {
                while (true)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 1) break; // exiting
                    if (_mainWindow == null || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                        continue;
                    Dispatcher.BeginInvoke(() => _mainWindow?.RestoreFromTray());
                }
            })
            {
                IsBackground = true,
                Name = "SRMaster.TrayActivateListener"
            };
            _activateListenerThread.Start();
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _exitListenerEvent?.Set(); } catch { }
        try { _activateListenerThread?.Join(300); } catch { }
        _exitListenerEvent?.Dispose();
        _activateEvent?.Dispose();
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SRMaster");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTime.Now:O}] {e.Exception}\n\n");
        }
        catch { }

        MessageBox.Show(
            $"SR Master encountered an unexpected error:\n\n{e.Exception.Message}",
            "SR Master",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
