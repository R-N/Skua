using Avalonia;
using System;

#if !IS_WINDOWS
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using Skua.Core.Interfaces;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
#endif

namespace Skua.App.Avalonia;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        #if IS_WINDOWS
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        #else
        // .NET gives an empty path for folders that don't exist yet, which would put the files in the current directory.
        // This has to come before anything reads ClientFileSources.
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);

        if (args.Length > 0 && args[0] == "--compile")
        {
            BuildAvaloniaApp().SetupWithoutStarting();
            return CompileScripts(args[1..]);
        }

        Environment.CurrentDirectory = AppContext.BaseDirectory;
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        #endif
    }

    #if !IS_WINDOWS
    private static void OnSignal(PosixSignalContext signal)
    {
        signal.Cancel = true;
        Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown());
    }

    /// <summary>
    /// Only checks that scripts compile.
    /// </summary>
    private static int CompileScripts(string[] scripts)
    {
        // Scripts reach it through IScriptInterface.Instance as soon as they're created.
        Ioc.Default.GetRequiredService<IScriptInterface>();
        IScriptManager manager = Ioc.Default.GetRequiredService<IScriptManager>();
        int failed = 0;
        foreach (string script in scripts)
        {
            try
            {
                manager.Compile(File.ReadAllText(script));
                Console.WriteLine($"ok      {script}");
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"FAILED  {script}: {e.Message.Trim()}");
            }
        }
        return failed == 0 ? 0 : 1;
    }
    #endif

    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<App>()
            .UsePlatformDetect();
#if DEBUG
        builder = builder.WithDeveloperTools();
#endif
        return builder.LogToTrace();
    }
}
