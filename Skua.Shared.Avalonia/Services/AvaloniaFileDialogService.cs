using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Skua.Shared.Avalonia.Services;

public class AvaloniaFileDialogService : IFileDialogService
{
    private const string DefaultFilter = "Text Files (*.txt)|*.txt";

    public string? OpenFile() => OpenFile(ClientFileSources.SkuaDIR, string.Empty);

    public string? OpenFile(string filters) => OpenFile(ClientFileSources.SkuaDIR, filters);

    public string? OpenFile(string initialDirectory, string filters)
    {
        return Pick(async provider => (await provider.OpenFilePickerAsync(new()
        {
            AllowMultiple = false,
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory),
            FileTypeFilter = ParseFilters(filters)
        })).FirstOrDefault());
    }

    public string? OpenFolder() => OpenFolder(ClientFileSources.SkuaDIR);

    public string? OpenFolder(string initialDirectory)
    {
        return Pick(async provider => (await provider.OpenFolderPickerAsync(new()
        {
            AllowMultiple = false,
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory)
        })).FirstOrDefault());
    }

    public IEnumerable<string>? OpenText()
    {
        string? path = OpenFile(ClientFileSources.SkuaDIR, DefaultFilter);
        return string.IsNullOrWhiteSpace(path) ? null : File.ReadAllLines(path);
    }

    public string? Save() => Save(ClientFileSources.SkuaDIR, DefaultFilter);

    public string? Save(string filters) => Save(ClientFileSources.SkuaDIR, filters);

    public string? Save(string initialDirectory, string filters)
    {
        return Pick(async provider => await provider.SaveFilePickerAsync(new()
        {
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory),
            FileTypeChoices = ParseFilters(filters)
        }));
    }

    public void SaveText(string contents)
    {
        string? path = Save();
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllText(path, contents);
    }

    public void SaveText(IEnumerable<string> contents)
    {
        string? path = Save();
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllLines(path, contents);
    }

    /// <summary>
    /// Waits for a picker while the window keeps working. Blocking the UI thread would leave the picker waiting for it.
    /// </summary>
    private static string? Pick(Func<IStorageProvider, Task<IStorageItem?>> pick)
    {
        if (!Dispatcher.UIThread.CheckAccess())
            return Dispatcher.UIThread.Invoke(() => Pick(pick));

        if (GetStorageProvider() is not IStorageProvider provider)
            return null;

        Task<IStorageItem?> picking = pick(provider);
        DispatcherFrame frame = new();
        picking.ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false));
        Dispatcher.UIThread.PushFrame(frame);
        return picking.GetAwaiter().GetResult()?.TryGetLocalPath();
    }

    private static IStorageProvider? GetStorageProvider()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;
        return desktop.MainWindow?.StorageProvider;
    }

    private static async Task<IStorageFolder?> ResolveFolderAsync(IStorageProvider provider, string initialDirectory)
    {
        if (string.IsNullOrWhiteSpace(initialDirectory))
            return null;
        return await provider.TryGetFolderFromPathAsync(initialDirectory);
    }

    private static List<FilePickerFileType> ParseFilters(string filters)
    {
        string input = string.IsNullOrWhiteSpace(filters) ? DefaultFilter : filters;
        List<FilePickerFileType> results = [];
        string[] parts = input.Split('|', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            string label = parts[i];
            string[] patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            results.Add(new FilePickerFileType(label) { Patterns = patterns });
        }
        if (results.Count == 0)
            results.Add(new FilePickerFileType("All files") { Patterns = ["*.*"] });
        return results;
    }
}
