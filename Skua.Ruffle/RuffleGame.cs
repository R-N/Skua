using Skua.Core.Models.Servers;
using System.ComponentModel;
using System.Diagnostics;

namespace Skua.Ruffle;

/// <summary>
/// Runs the game in Ruffle, in its own window of a Chromium-based browser.
/// </summary>
public sealed class RuffleGame : IDisposable
{
    private const int _firstPort = 17580;

    private static readonly string[] _browsers =
        ["chromium", "google-chrome-stable", "google-chrome", "chromium-browser", "brave", "microsoft-edge-stable"];

    private readonly RuffleFlash _flash;
    private readonly object _lock = new();
    private GameServer? _server;
    private Process? _browser;
    private int _port;
    private bool _disposed;

    /// <summary>
    /// Raised on a background thread.
    /// </summary>
    public event Action? WindowClosed;

    public RuffleGame(RuffleFlash flash)
    {
        _flash = flash;
    }

    /// <summary>
    /// Makes scripts written for the Windows client compile here. Has to be called before the first one does.
    /// </summary>
    public static void PrepareScripts()
    {
        // Script compilation references the loaded assemblies, and only the used ones load by themselves.
        string framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (string file in Directory.EnumerateFiles(framework, "System*.dll")
            .Concat(Directory.EnumerateFiles(framework, "Microsoft.Win32*.dll"))
            .Append(Path.Combine(framework, "Microsoft.CSharp.dll")))
            System.Reflection.Assembly.Load(Path.GetFileNameWithoutExtension(file));

        // Also exists in System.Reflection since .NET 8, which would make its use in CoreBots.cs ambiguous.
        Core.Compiler.GlobalUsings = "global using MethodInvoker = System.Windows.Forms.MethodInvoker;";
    }

    /// <summary>
    /// Starts serving the game page on the first free port, so that several clients can run at the same time.
    /// </summary>
    public async Task StartAsync(IReadOnlyCollection<Server> servers, string backgroundConfig)
    {
        for (int port = _firstPort; ; port++)
        {
            GameServer server = new(port, _flash, servers, backgroundConfig);
            try
            {
                await server.StartAsync();
                (_server, _port) = (server, port);
                return;
            }
            catch (IOException) when (port < _firstPort + 100)
            {
                await server.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// Opens the game window if it isn't open.
    /// </summary>
    /// <returns><see langword="false"/> if no browser was found.</returns>
    public bool OpenWindow()
    {
        if (_server is null)
            throw new InvalidOperationException("The game server isn't running.");

        lock (_lock)
        {
            if (_disposed || _browser is { HasExited: false })
                return true;

            string? custom = Environment.GetEnvironmentVariable("SKUA_BROWSER");
            foreach (string name in string.IsNullOrEmpty(custom) ? _browsers : [custom])
            {
                try
                {
                    _browser = StartBrowser(name);
                    return true;
                }
                catch (Win32Exception)
                {
                    // Not installed, try the next one.
                }
            }
            return false;
        }
    }

    private Process StartBrowser(string name)
    {
        // The game saves logins and settings per address, so every port has its own profile.
        string profile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "skua", "native", $"browser-{_port}");
        ProcessStartInfo start = new(name)
        {
            ArgumentList =
            {
                $"--app={_server!.PageUrl}",
                $"--user-data-dir={profile}",
                "--window-size=976,620",
                "--no-first-run",
                "--no-default-browser-check",
                "--autoplay-policy=no-user-gesture-required",
                // No passwords are saved in this profile. Without this, a locked wallet holds up the game.
                "--password-store=basic",
                // Scripts keep running while the window is covered or out of focus.
                "--disable-background-timer-throttling",
                "--disable-backgrounding-occluded-windows",
                "--disable-renderer-backgrounding"
            },
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        Process browser = new() { StartInfo = start, EnableRaisingEvents = true };
        browser.Exited += (_, _) => WindowClosed?.Invoke();
        browser.Start();
        // Nobody reads the browser's messages, but its pipes still need emptying.
        browser.BeginOutputReadLine();
        browser.BeginErrorReadLine();
        return browser;
    }

    public void Dispose()
    {
        WindowClosed = null;
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_browser is { HasExited: false })
                _browser.Kill(entireProcessTree: true);
            _browser?.Dispose();
        }
        if (_server is GameServer server)
            Task.Run(async () => await server.DisposeAsync()).Wait(TimeSpan.FromSeconds(4));
    }
}
