using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.ViewModels;
using Skua.Core.Models;
using Skua.Shared.Avalonia.Controls.Shell;
using Skua.Shared.Avalonia.ViewModels.Options;
using Skua.Shared.Avalonia.ViewModels.Dialogs;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Linq;
using System.Threading;
using CustomDialogViewModel = Skua.Shared.Avalonia.ViewModels.Dialogs.CustomDialogViewModel;

namespace Skua.Shared.Avalonia.Services;

public class AvaloniaDialogService : IDialogService
{
    public bool? ShowDialog<TViewModel>(TViewModel viewModel) where TViewModel : class
        => ShowDialog(viewModel, (viewModel as DialogViewModelBase)?.Title ?? viewModel.GetType().Name);

    public bool? ShowDialog<TViewModel>(TViewModel viewModel, string title) where TViewModel : class
        => OnUiThread(() => ShowViewModel(viewModel, title));

    public bool? ShowDialog<TViewModel>(TViewModel viewModel, Action<TViewModel> callback) where TViewModel : class
    {
        bool? result = ShowDialog(viewModel);
        callback?.Invoke(viewModel);
        return result;
    }

    public void ShowDialog(IOptionContainer optionContainer, Action<IOptionContainerViewModel> callback)
    {
        OnUiThread(() =>
        {
            OptionContainerViewModel vm = new(optionContainer);
            if (ShowForm(vm.Title, vm.Options.Select(CreateOptionEditor)))
                callback?.Invoke(vm);
            return true;
        });
    }

    public void ShowMessageBox(string message, string caption)
    {
        _ = OnUiThread(() => ShowButtonsDialog(caption, message, ["OK"]));
    }

    public bool? ShowMessageBox(string message, string caption, bool yesAndNo)
    {
        string[] buttons = yesAndNo ? ["No", "Yes"] : ["OK"];
        string clicked = OnUiThread(() => ShowButtonsDialog(caption, message, buttons));
        return clicked == "Yes" || clicked == "OK";
    }

    public DialogResult ShowMessageBox(string message, string caption, params string[] buttons)
    {
        string[] actualButtons = buttons.Length == 0 ? ["OK"] : buttons;
        string clicked = OnUiThread(() => ShowButtonsDialog(caption, message, actualButtons));
        int index = Array.IndexOf(actualButtons, clicked);
        return index < 0 ? DialogResult.Cancelled : new DialogResult(clicked, index);
    }

    public IInputDialogViewModel CreateInputDialog(string title, string dialogHint)
    {
        return new InputDialogViewModel(title, dialogHint);
    }

    /// <summary>
    /// Scripts ask from their own thread.
    /// </summary>
    private static T OnUiThread<T>(Func<T> show)
        => Dispatcher.UIThread.CheckAccess() ? show() : Dispatcher.UIThread.Invoke(show);

    protected virtual bool? ShowViewModel(object viewModel, string title)
    {
        return viewModel switch
        {
            InputDialogViewModel input => ShowInputDialog(input, title),
            MessageBoxDialogViewModel messageBox => ShowMessageBox(messageBox.Message, messageBox.Title, messageBox.YesAndNo),
            CustomDialogViewModel custom => ShowCustomDialog(custom, title),
            _ => ShowFallbackDialog(viewModel, title)
        };
    }

    /// <summary>
    /// Shows rows of editors with OK and Cancel buttons.
    /// </summary>
    protected static bool ShowForm(string title, IEnumerable<Control> rows)
    {
        Window dialog = CreateBaseDialog(title);
        bool result = false;
        Button ok = new() { Content = "OK", MinWidth = 84, IsDefault = true };
        Button cancel = new() { Content = "Cancel", MinWidth = 84, IsCancel = true };
        ok.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();

        StackPanel editors = new() { Spacing = 8, Margin = new Thickness(0, 0, 14, 0) };
        editors.Children.AddRange(rows);
        dialog.Content = WrapWithShell(title, new StackPanel
        {
            Margin = new Thickness(14),
            Spacing = 10,
            Children =
            {
                new ScrollViewer { MaxHeight = 480, Content = editors },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok }
                }
            }
        });
        Show(dialog);
        return result;
    }

    /// <summary>
    /// Edits the named <see cref="bool"/>, <see cref="int"/> and <see cref="string"/> properties of an object.
    /// Nothing is changed when it's canceled.
    /// </summary>
    protected static bool ShowPropertyForm(string title, object target, params (string Property, string Label)[] properties)
    {
        List<Action> apply = [];
        List<Control> rows = [];
        foreach ((string name, string label) in properties)
        {
            PropertyInfo property = target.GetType().GetProperty(name)!;
            rows.Add(CreateEditor(label, string.Empty, property.PropertyType, property.GetValue(target)!, value => apply.Add(() => property.SetValue(target, value))));
        }
        if (!ShowForm(title, rows))
            return false;
        apply.ForEach(set => set());
        return true;
    }

    private static Control CreateOptionEditor(IOptionContainerItemViewModel item)
    {
        OptionContainerItemViewModel option = (OptionContainerItemViewModel)item;
        string label = string.IsNullOrEmpty(option.Option.DisplayName) ? option.Option.Name : option.Option.DisplayName;
        if (option.EnumValues is null)
            return CreateEditor(label, option.Option.Description, option.Type, option.Value, value => option.Value = value);

        ComboBox choices = new()
        {
            ItemsSource = option.EnumValues,
            SelectedItem = option.SelectedValue,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        choices.SelectionChanged += (_, _) => option.SelectedValue = choices.SelectedItem as string;
        return WithLabel(label, option.Option.Description, choices);
    }

    private static Control CreateEditor(string label, string description, Type type, object value, Action<object> set)
    {
        if (type == typeof(bool))
        {
            CheckBox box = new() { Content = label, IsChecked = value is true };
            if (description.Length > 0)
                ToolTip.SetTip(box, description);
            box.IsCheckedChanged += (_, _) => set(box.IsChecked == true);
            return box;
        }

        string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        TextBox input = new() { Text = text };
        input.TextChanged += (_, _) =>
        {
            // Text that isn't a value of this type, like a lone "-", keeps the last one that was.
            try
            {
                set(Convert.ChangeType(input.Text ?? string.Empty, type, CultureInfo.InvariantCulture));
                DataValidationErrors.ClearErrors(input);
            }
            catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException)
            {
                DataValidationErrors.SetError(input, new FormatException("Not a valid value. The last valid one is used."));
            }
        };
        return WithLabel(label, description, input);
    }

    private static StackPanel WithLabel(string label, string description, Control editor)
    {
        StackPanel row = new() { Spacing = 4, Children = { new TextBlock { Text = label }, editor } };
        if (description.Length > 0)
            ToolTip.SetTip(row, description);
        return row;
    }

    private static bool? ShowInputDialog(InputDialogViewModel vm, string title)
    {
        Window dialog = CreateBaseDialog(title);
        TextBox input = new() { Text = vm.DialogTextInput, Watermark = vm.TextBoxHint };
        if (vm.NumberOnly)
            input.TextChanged += (_, _) => input.Text = new string((input.Text ?? string.Empty).Where(char.IsDigit).ToArray());

        bool? result = null;
        Button ok = new() { Content = "OK", MinWidth = 84 };
        Button cancel = new() { Content = "Cancel", MinWidth = 84, IsCancel = true };
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            vm.DialogTextInput = input.Text ?? string.Empty;
            result = true;
            dialog.Close();
        };
        cancel.Click += (_, _) =>
        {
            result = false;
            dialog.Close();
        };

        StackPanel content = new()
        {
            Margin = new Thickness(14),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = vm.DialogHint },
                input,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok }
                }
            }
        };
        dialog.Content = WrapWithShell(title, content);
        Show(dialog);
        return result;
    }

    private static bool? ShowCustomDialog(CustomDialogViewModel vm, string title)
    {
        string clicked = ShowButtonsDialog(title, vm.Message, vm.Buttons.ToArray());
        int index = vm.Buttons.IndexOf(clicked);
        vm.Result = index < 0 ? DialogResult.Cancelled : new DialogResult(clicked, index);
        return index >= 0;
    }

    private static bool? ShowFallbackDialog<TViewModel>(TViewModel vm, string title) where TViewModel : class
    {
        Window dialog = CreateBaseDialog(title);
        bool? result = null;
        Button ok = new() { Content = "OK", MinWidth = 84 };
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        StackPanel content = new()
        {
            Margin = new Thickness(14),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = $"Dialog view not ported yet: {vm.GetType().Name}" },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { ok }
                }
            }
        };
        dialog.Content = WrapWithShell(title, content);
        Show(dialog);
        return result;
    }

    private static string ShowButtonsDialog(string title, string message, string[] buttons)
    {
        Window dialog = CreateBaseDialog(title);
        string clicked = string.Empty;
        int index = 0;
        StackPanel row = new()
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 8
        };
        foreach (string buttonText in buttons)
        {
            Button button = new() { Content = buttonText, HorizontalAlignment = HorizontalAlignment.Stretch };
            if (index == 0)
                button.IsDefault = true;
            button.Click += (_, _) =>
            {
                clicked = buttonText;
                dialog.Close();
            };
            row.Children.Add(button);
            index++;
        }

        StackPanel content = new()
        {
            Margin = new Thickness(14),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                row
            }
        };
        dialog.Content = WrapWithShell(title, content);

        Show(dialog);
        return clicked;
    }

    protected static Window CreateBaseDialog(string title) =>
        new()
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowActivated = true,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SystemDecorations = SystemDecorations.None,
            ExtendClientAreaToDecorationsHint = true,
            ExtendClientAreaChromeHints = global::Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome,
            ExtendClientAreaTitleBarHeightHint = 32
        };

    protected static Control WrapWithShell(string title, Control content)
    {
        Grid root = new();
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        WindowTitleBar titleBar = new()
        {
            TitleText = title
        };

        Grid.SetRow(titleBar, 0);
        Grid.SetRow(content, 1);
        root.Children.Add(titleBar);
        root.Children.Add(content);
        return root;
    }

    protected static void Show(Window dialog)
    {
        Window? owner = GetOwner();
        if (owner != null)
        {
            ShowModalAndBlock(dialog, owner);
            return;
        }

        ShowAndBlock(dialog);
    }

    private static Window? GetOwner()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        Window? activeVisible = desktop.Windows.FirstOrDefault(w => w.IsVisible && w.IsActive);
        if (activeVisible != null)
            return activeVisible;

        Window? visible = desktop.Windows.LastOrDefault(w => w.IsVisible);
        if (visible != null)
            return visible;

        return desktop.MainWindow?.IsVisible == true ? desktop.MainWindow : null;
    }

    private static void ShowModalAndBlock(Window dialog, Window owner)
    {
        using CancellationTokenSource closedCts = new();
        void OnClosed(object? _, EventArgs __) => closedCts.Cancel();
        void OnOpened(object? _, EventArgs __) => FocusDefaultDialogAction(dialog);

        dialog.Closed += OnClosed;
        dialog.Opened += OnOpened;
        _ = dialog.ShowDialog(owner);

        try
        {
            Dispatcher.UIThread.MainLoop(closedCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Expected when the dialog closes and cancels the nested loop.
        }
        finally
        {
            dialog.Closed -= OnClosed;
            dialog.Opened -= OnOpened;
        }
    }

    private static void ShowAndBlock(Window dialog)
    {
        using CancellationTokenSource closedCts = new();
        void OnClosed(object? _, EventArgs __) => closedCts.Cancel();
        void OnOpened(object? _, EventArgs __) => FocusDefaultDialogAction(dialog);

        dialog.Closed += OnClosed;
        dialog.Opened += OnOpened;
        dialog.Show();

        try
        {
            Dispatcher.UIThread.MainLoop(closedCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Expected when the dialog closes and cancels the nested loop.
        }
        finally
        {
            dialog.Closed -= OnClosed;
            dialog.Opened -= OnOpened;
        }
    }

    private static void FocusDefaultDialogAction(Window dialog)
    {
        dialog.Activate();
        dialog.Focus();
        dialog.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.IsDefault)?
            .Focus();
    }
}
