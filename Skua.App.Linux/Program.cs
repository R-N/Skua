using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Skua.App.Linux;
using Skua.Core.AppStartup;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Scripts;
using Skua.Core.Services;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

const string usage = """
    Usage: Skua [--port N] [--no-browser] [--compile SCRIPT...]

      --port N        Local port for the game page (default: 17580). Use a different
                      port for each client you run at the same time.
      --no-browser    Print the page address instead of opening it
      --compile       Only check that the scripts compile, then exit

    Environment:
      SKUA_BROWSER    Chromium-based browser to use
    """;

int port = 17580;
bool openBrowser = true;
List<string>? compileOnly = null;
for (int i = 0; i < args.Length; i++)
{
    if (compileOnly is not null)
        compileOnly.Add(args[i]);
    else if (args[i] == "--port" && i + 1 < args.Length && ushort.TryParse(args[i + 1], out ushort value) && value > 0)
        (port, i) = (value, i + 1);
    else if (args[i] == "--no-browser")
        openBrowser = false;
    else if (args[i] == "--compile")
        compileOnly = new();
    else
    {
        bool help = args[i] is "-h" or "--help";
        (help ? Console.Out : Console.Error).WriteLine(usage);
        return help ? 0 : 2;
    }
}

// .NET gives an empty path for folders that don't exist yet, which would put the files in the current directory.
// This has to come before anything reads ClientFileSources.
Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);

// Script compilation references the loaded assemblies, and only the used ones load by themselves.
string framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
foreach (string file in Directory.EnumerateFiles(framework, "System*.dll")
    .Concat(Directory.EnumerateFiles(framework, "Microsoft.Win32*.dll"))
    .Append(Path.Combine(framework, "Microsoft.CSharp.dll")))
    System.Reflection.Assembly.Load(Path.GetFileNameWithoutExtension(file));

// Also exists in System.Reflection since .NET 8, which would make its use in CoreBots.cs ambiguous.
Skua.Core.Compiler.GlobalUsings = "global using MethodInvoker = System.Windows.Forms.MethodInvoker;";

string dataDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "skua", "native");
Terminal terminal = new();
IServiceCollection collection = new ServiceCollection();
collection.AddCommonServices();
collection.AddScriptableObjects();
collection.AddCompiler();
collection.AddSingleton(terminal);
collection.AddSingleton<RuffleFlash>();
collection.AddSingleton<IFlashUtil>(s => s.GetRequiredService<RuffleFlash>());
collection.AddSingleton<ISettingsService, SettingsService>();
collection.AddSingleton<IDialogService, ConsoleDialogService>();
collection.AddSingleton<IFileDialogService, ConsoleFileDialogService>();
await using ServiceProvider services = collection.BuildServiceProvider();
Ioc.Default.ConfigureServices(services);

services.GetRequiredService<IClientFilesService>().CreateDirectories();
services.GetRequiredService<IClientFilesService>().CreateFiles();
services.GetRequiredService<ISettingsService>().SetApplicationVersion();
ScriptManager manager = (ScriptManager)services.GetRequiredService<IScriptManager>();
// Scripts reach it through IScriptInterface.Instance as soon as they're created.
IScriptInterface bot = services.GetRequiredService<IScriptInterface>();

if (compileOnly is not null)
    return Compile(compileOnly);

object log = new();
WeakReferenceMessenger.Default.Register<AddLogMessage>(log, (_, m) =>
    Console.WriteLine($"{DateTime.Now:HH:mm:ss} [{m.LogType.ToString().ToLower()}] {m.Text}"));
StrongReferenceMessenger.Default.Register<ScriptStoppedMessage, int>(log, (int)MessageChannels.ScriptStatus, (_, _) => Console.WriteLine("Script stopped."));
StrongReferenceMessenger.Default.Register<ScriptErrorMessage, int>(log, (int)MessageChannels.ScriptStatus, (_, m) => Console.WriteLine($"Script error: {m.Exception.GetBaseException()}"));

RuffleFlash flash = services.GetRequiredService<RuffleFlash>();
_ = services.GetRequiredService<BackgroundThemeService>();
flash.FlashCall += (function, _) =>
{
    if (function == "requestLoadGame")
        flash.Call("loadClient");
    else if (function == "loaded")
        Console.WriteLine("Game loaded. Log in there, then type \"start <script>\". Type \"help\" for all commands.");
};
flash.InitializeFlash();

await using GameServer server = new(port, flash, await bot.Servers.GetServers(), Path.Combine(ClientFileSources.SkuaDIR, "background-config.json"));
try
{
    await server.StartAsync();
}
catch (IOException e)
{
    Console.Error.WriteLine($"error: can't use port {port}: {e.Message}");
    return 1;
}

using Process? browser = openBrowser ? OpenBrowser(server.PageUrl, Path.Combine(dataDir, $"browser-{port}")) : null;
if (browser is null)
    Console.WriteLine($"Open {server.PageUrl} in a Chromium-based browser.");

TaskCompletionSource quit = new();
void OnSignal(PosixSignalContext signal)
{
    signal.Cancel = true;
    quit.TrySetResult();
}
using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
using PosixSignalRegistration hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnSignal);
new Thread(() =>
{
    while (terminal.ReadCommand() is string line)
    {
        if (line.Trim() is "quit" or "exit")
        {
            quit.TrySetResult();
            return;
        }
        // Commands can end in a question, whose answer is read here.
        Task.Run(() => RunCommandAsync(line.Trim()));
    }
})
{ IsBackground = true }.Start();

await (browser is null ? quit.Task : Task.WhenAny(quit.Task, browser.WaitForExitAsync()));

if (manager.ScriptRunning)
    await manager.StopScript();
await ((IScriptInterfaceManager)bot).StopTimerAsync();
if (browser is { HasExited: false })
    browser.Kill(entireProcessTree: true);
return 0;

async Task RunCommandAsync(string line)
{
    string[] parts = line.Split(' ', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 0)
        return;
    string argument = parts.Length > 1 ? parts[1] : string.Empty;
    try
    {
        switch (parts[0])
        {
            case "start":
                if (manager.ScriptRunning)
                {
                    Console.WriteLine("A script is already running.");
                    break;
                }
                if (FindScript(argument) is not string script)
                {
                    Console.WriteLine($"No script at \"{argument}\". Paths can be relative to {ClientFileSources.SkuaScriptsDIR}");
                    break;
                }
                manager.SetLoadedScript(script);
                Console.WriteLine($"Starting {script}");
                if (await manager.StartScript() is Exception error)
                    Console.WriteLine($"Script didn't start: {error.Message}");
                break;

            case "stop":
                if (manager.ScriptRunning)
                    await manager.StopScript();
                else
                    Console.WriteLine("No script is running.");
                break;

            case "status":
                Console.WriteLine($"Script: {(manager.ScriptRunning ? manager.LoadedScript : "none")}");
                Console.WriteLine(bot.Player.LoggedIn
                    ? $"Player: {bot.Player.Username}, map {bot.Map.Name}, cell {bot.Player.Cell}, {bot.Player.Health}/{bot.Player.MaxHealth} HP"
                    : "Player: not logged in");
                break;

            case "scripts":
                foreach (string file in Directory.EnumerateFiles(ClientFileSources.SkuaScriptsDIR, "*.cs", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(ClientFileSources.SkuaScriptsDIR, f))
                    .Where(f => f.Contains(argument, StringComparison.OrdinalIgnoreCase))
                    .Order())
                    Console.WriteLine(file);
                break;

            case "update":
                IGetScriptsService scripts = services.GetRequiredService<IGetScriptsService>();
                await scripts.RefreshScriptsAsync(new Progress<string>(Console.WriteLine), default);
                Console.WriteLine($"Downloaded {await scripts.DownloadAllWhereAsync(s => !s.Downloaded || s.Outdated)} scripts.");
                break;

            case "bench":
                Bench();
                break;

            default:
                Console.WriteLine("""
                    start <script>    Run a script
                    stop              Stop the running script
                    status            Show the script and player
                    scripts [text]    List downloaded scripts
                    update            Download new and changed community scripts
                    bench             Measure calls into the game
                    quit              Close Skua
                    """);
                break;
        }
    }
    catch (Exception e)
    {
        Console.WriteLine($"{parts[0]} failed: {e.Message}");
    }
}

void Bench()
{
    const int count = 2000;
    double[] times = new double[count];
    for (int i = 0; i < count; i++)
    {
        long start = Stopwatch.GetTimestamp();
        if (flash.Call("isLoggedIn") is not ("true" or "false"))
        {
            Console.WriteLine("The game doesn't answer.");
            return;
        }
        times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    Array.Sort(times);
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"{count} calls: median {times[count / 2]:0.00} ms, 99% under {times[count * 99 / 100]:0.00} ms, slowest {times[^1]:0.0} ms"));
}

int Compile(List<string> scripts)
{
    int failed = 0;
    foreach (string script in scripts)
    {
        try
        {
            string path = FindScript(script) ?? throw new FileNotFoundException("File not found.");
            _ = manager.Compile(File.ReadAllText(path));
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

static string? FindScript(string path)
{
    if (path.Length == 0)
        return null;
    return new[] { Path.Combine(ClientFileSources.SkuaScriptsDIR, path), Path.GetFullPath(path) }.FirstOrDefault(File.Exists);
}

static Process? OpenBrowser(string url, string profile)
{
    string? custom = Environment.GetEnvironmentVariable("SKUA_BROWSER");
    string[] names = string.IsNullOrEmpty(custom)
        ? new[] { "chromium", "google-chrome-stable", "google-chrome", "chromium-browser", "brave", "microsoft-edge-stable" }
        : new[] { custom };
    foreach (string name in names)
    {
        ProcessStartInfo start = new(name)
        {
            ArgumentList =
            {
                $"--app={url}",
                $"--user-data-dir={profile}",
                "--window-size=976,620",
                "--no-first-run",
                "--no-default-browser-check",
                "--autoplay-policy=no-user-gesture-required",
                // Scripts keep running while the window is covered or out of focus.
                "--disable-background-timer-throttling",
                "--disable-backgrounding-occluded-windows",
                "--disable-renderer-backgrounding"
            },
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        try
        {
            Process browser = Process.Start(start)!;
            // Browser chatter would drown the script log, but its pipes still need emptying.
            browser.BeginOutputReadLine();
            browser.BeginErrorReadLine();
            return browser;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Not installed, try the next one.
        }
    }
    Console.WriteLine("No Chromium-based browser found. Install one or set SKUA_BROWSER.");
    return null;
}
