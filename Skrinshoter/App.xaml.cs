using System.Windows;
using System.Windows.Threading;
using SkrinshoterClone.Services;

namespace SkrinshoterClone;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(arg => arg.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            var outputDir = GetOptionValue(e.Args, "--out");
            Dispatcher.InvokeAsync(async () =>
            {
                var code = await SelfTest.RunAsync(outputDir);
                Shutdown(code);
            });
            return;
        }

        if (e.Args.Any(arg => arg.Equals("--frametest", StringComparison.OrdinalIgnoreCase)))
        {
            var outputDir = GetOptionValue(e.Args, "--out");
            Dispatcher.InvokeAsync(() =>
            {
                var code = FrameCodecSelfTest.Run(outputDir);
                Shutdown(code);
            });
            return;
        }

        try
        {
            _mutex = new Mutex(true, "Skrinshoter.SingleInstance", out _ownsMutex);
        }
        catch
        {
            _ownsMutex = true;
        }

        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var settings = new SettingsService();
        var tray = new TrayService();
        var hotkeys = new HotkeyService();
        var capture = new ScreenCaptureService();
        var recording = new RecordingService();

        _controller = new AppController(settings, capture, recording, tray, hotkeys);
        _controller.Initialize();
        AppLog.Write($"Started. Settings: {settings.SettingsPath}");

        // Даём WPF догрузить ресурсы и сразу возвращаем лишнюю память системе.
        MemoryTrimmer.Schedule(TimeSpan.FromSeconds(6));

        HandleCommandLine(e.Args);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Write("Unhandled: " + e.Exception);
        try
        {
            MessageBox.Show("Произошла ошибка:\n" + e.Exception.Message, "Скриншотер",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // ignore
        }

        e.Handled = true;
    }

    private void HandleCommandLine(string[] args)
    {
        if (args.Length == 0 || _controller == null)
            return;

        var command = args[0].ToLowerInvariant();
        if (command is not ("--region" or "--window" or "--full" or "--record" or "--record-full" or "--settings" or "--edit-video" or "--edit-image"))
            return;

        Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(500);
            switch (command)
            {
                case "--region":
                    await _controller.MakeRegionScreenshotAsync();
                    break;
                case "--window":
                    await _controller.MakeWindowScreenshotAsync();
                    break;
                case "--full":
                    await _controller.MakeFullScreenScreenshotAsync();
                    break;
                case "--record":
                    await _controller.ToggleRecordingAsync(fullScreen: false, fromTray: false);
                    break;
                case "--record-full":
                    await _controller.ToggleRecordingAsync(fullScreen: true, fromTray: false);
                    break;
                case "--settings":
                    await _controller.ShowSettingsAsync();
                    break;
                case "--edit-video":
                    _controller.ShowVideoEditor(args.Length > 1 ? args[1] : null);
                    break;
                case "--edit-image":
                    _controller.OpenImageInEditor(args.Length > 1 ? args[1] : null);
                    break;
            }
        });
    }

    private static string? GetOptionValue(string[] args, string option)
    {
        var index = Array.FindIndex(args, arg => arg.Equals(option, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _controller = null;
        ChildProcessJob.Dispose();

        if (_ownsMutex)
        {
            try
            {
                _mutex?.ReleaseMutex();
            }
            catch
            {
                // ignore
            }
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
