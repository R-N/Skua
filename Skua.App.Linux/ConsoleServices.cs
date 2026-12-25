using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.ViewModels;

namespace Skua.App.Linux;

/// <summary>
/// Reads the terminal. Questions from scripts take the next line, everything else is a command.
/// </summary>
public sealed class Terminal
{
    private readonly object _asking = new();
    private volatile TaskCompletionSource<string?>? _question;
    private volatile bool _closed;

    public string? ReadCommand()
    {
        while (true)
        {
            string? line = Console.ReadLine();
            if (line is null)
                _closed = true;
            TaskCompletionSource<string?>? question = _question;
            if (question is not null && question.TrySetResult(line) && line is not null)
                continue;
            return line;
        }
    }

    /// <returns>The answer, or <see langword="null"/> if there is nobody to ask.</returns>
    public string? Ask(string question)
    {
        lock (_asking)
        {
            Console.WriteLine(question);
            TaskCompletionSource<string?> answer = new();
            _question = answer;
            if (_closed)
                answer.TrySetResult(null);
            string? result = answer.Task.GetAwaiter().GetResult();
            _question = null;
            return result?.Trim();
        }
    }
}

public sealed class ConsoleDialogService : IDialogService
{
    private readonly Terminal _terminal;

    public ConsoleDialogService(Terminal terminal)
    {
        _terminal = terminal;
    }

    public bool? ShowDialog<TViewModel>(TViewModel viewModel) where TViewModel : class
    {
        return ShowDialog(viewModel, _ => { });
    }

    public bool? ShowDialog<TViewModel>(TViewModel viewModel, string title) where TViewModel : class
    {
        return ShowDialog(viewModel, _ => { });
    }

    public bool? ShowDialog<TViewModel>(TViewModel viewModel, Action<TViewModel> callback) where TViewModel : class
    {
        if (viewModel is not OptionContainerViewModel options)
        {
            Console.WriteLine($"[dialog] {typeof(TViewModel).Name} has no terminal version, skipped.");
            return null;
        }

        // The callback saves the values, so the file exists for editing afterwards.
        callback(viewModel);
        Console.WriteLine($"[options] Using these values. To change them, stop the script and edit {options.Container.OptionsFile}");
        foreach (OptionContainerItemViewModel option in options.Options)
            Console.WriteLine($"  {option.Option.Name} = {option.SelectedValue ?? option.Value}");
        return true;
    }

    public void ShowMessageBox(string message, string caption)
    {
        Console.WriteLine($"[{caption}] {message}");
    }

    public bool? ShowMessageBox(string message, string caption, bool yesAndNo)
    {
        if (!yesAndNo)
        {
            ShowMessageBox(message, caption);
            return true;
        }
        return _terminal.Ask($"[{caption}] {message}\n(y/n)")?.StartsWith("y", StringComparison.OrdinalIgnoreCase) ?? false;
    }

    public DialogResult ShowMessageBox(string message, string caption, params string[] buttons)
    {
        string choices = string.Join("  ", buttons.Select((b, i) => $"{i + 1}) {b}"));
        string? answer = _terminal.Ask($"[{caption}] {message}\n{choices}");
        return int.TryParse(answer, out int choice) && choice >= 1 && choice <= buttons.Length
            ? new DialogResult(buttons[choice - 1], choice - 1)
            : DialogResult.Cancelled;
    }
}

public sealed class ConsoleFileDialogService : IFileDialogService
{
    private readonly Terminal _terminal;

    public ConsoleFileDialogService(Terminal terminal)
    {
        _terminal = terminal;
    }

    private string? AskPath(string question)
    {
        string? path = _terminal.Ask($"[file] {question} (empty to cancel)");
        return string.IsNullOrEmpty(path) ? null : path;
    }

    public string? OpenFile() => AskPath("Path of the file to open?");

    public string? OpenFile(string filters) => OpenFile();

    public string? OpenFile(string initialDirectory, string filters) => OpenFile();

    public string? OpenFolder() => AskPath("Path of the folder to open?");

    public string? OpenFolder(string initialDirectory) => OpenFolder();

    public IEnumerable<string>? OpenText() => OpenFile() is string path ? File.ReadLines(path) : null;

    public string? Save() => AskPath("Path to save to?");

    public string? Save(string filters) => Save();

    public string? Save(string initialDirectory, string filters) => Save();

    public void SaveText(string contents)
    {
        if (Save() is string path)
            File.WriteAllText(path, contents);
    }

    public void SaveText(IEnumerable<string> contents)
    {
        if (Save() is string path)
            File.WriteAllLines(path, contents);
    }
}

public sealed class JsonSettingsService : ISettingsService
{
    private readonly string _path;
    private readonly JObject _values;

    public JsonSettingsService(string path)
    {
        _path = path;
        _values = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
        _values["ApplicationVersion"] = typeof(JsonSettingsService).Assembly.GetName().Version!.ToString();
    }

    public T? Get<T>(string key)
    {
        lock (_values)
            return _values.TryGetValue(key, out JToken? value) ? value.ToObject<T>() : default;
    }

    public T Get<T>(string key, T defaultValue)
    {
        lock (_values)
            return _values.TryGetValue(key, out JToken? value) ? value.ToObject<T>() ?? defaultValue : defaultValue;
    }

    public void Set<T>(string key, T value)
    {
        lock (_values)
        {
            _values[key] = value is null ? JValue.CreateNull() : JToken.FromObject(value);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, _values.ToString(Formatting.Indented));
        }
    }
}
