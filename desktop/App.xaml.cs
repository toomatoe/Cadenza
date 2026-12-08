using System.Reflection;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Services.Diagnostics;
using Cadenza.Desktop.Views;
using Microsoft.UI.Xaml;
using XamlUnhandledExceptionEventArgs = Microsoft.UI.Xaml.UnhandledExceptionEventArgs;

namespace Cadenza.Desktop;

/// <summary>WinUI application entry point; the SDK generates <c>Main</c>.</summary>
public partial class App : Application
{
    private static readonly TimeSpan _flushTimeout = TimeSpan.FromSeconds(2);
    private static readonly string _dataFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cadenza");
    private static Exception? _lastReported;
    private Window? _window;

    public App()
    {
        // Hooked before InitializeComponent so a failure while loading App.xaml is still reported.
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        UnhandledException += OnUnhandledException;
        Log.Info($"Cadenza {Version} starting");
        InitializeComponent();
    }

    public static string Version { get; } = ReadVersion();

    /// <summary><c>%LOCALAPPDATA%\Cadenza</c>, which holds the logs and crashes folders.</summary>
    public static string DataFolder => _dataFolder;

    /// <summary>Local diagnostics log in <c>%LOCALAPPDATA%\Cadenza\logs</c>. Creating it touches no files.</summary>
    public static IAppLog Log { get; } = new FileLog(Path.Combine(_dataFolder, "logs"));

    /// <summary>Crash reports in <c>%LOCALAPPDATA%\Cadenza\crashes</c>; check <see cref="ICrashReporter.FindUnseen"/> on launch.</summary>
    public static ICrashReporter Crashes { get; } = new CrashReporter(Path.Combine(_dataFolder, "crashes"), Version);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Closed += OnWindowClosed;
        _window.Activate();
    }

    private static string ReadVersion()
    {
        var assembly = typeof(App).Assembly;

        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
    }

    private static void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Log.Info("Cadenza closing");
        Log.Flush(_flushTimeout);
    }

    // e.Handled stays false: the app is in an unknown state, so it is allowed to terminate.
    private static void OnUnhandledException(object sender, XamlUnhandledExceptionEventArgs e) =>
        ReportCrash(e.Exception, "Application.UnhandledException");

    private static void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception error)
            ReportCrash(error, "AppDomain.UnhandledException");
        else
            ReportCrash(new InvalidOperationException($"Non-exception object thrown: {e.ExceptionObject}"), "AppDomain.UnhandledException");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log.Error("Unobserved task exception", e.Exception);
        e.SetObserved();
    }

    private static void ReportCrash(Exception error, string source)
    {
        // The XAML and AppDomain handlers can both see the same exception; report it once.
        if (ReferenceEquals(Interlocked.Exchange(ref _lastReported, error), error))
            return;

        Crashes.Write(error, source);
        Log.Error($"Unhandled exception ({source})", error);
        Log.Flush(_flushTimeout);
    }
}
