using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Skua.Core.Interfaces.ViewModels;
using Skua.Manager.Avalonia.ViewModels;
using Skua.Shared.Avalonia.Services;

namespace Skua.Manager.Avalonia.Services;

public class DialogService : AvaloniaDialogService
{
    protected override bool? ShowViewModel(object viewModel, string title)
    {
        return viewModel switch
        {
            SelectGroupDialogViewModel selectGroup => ShowSelectGroupDialog(selectGroup, title),
            SelectAccountDialogViewModel selectAccount => ShowSelectAccountDialog(selectAccount, title),
            _ => base.ShowViewModel(viewModel, title)
        };
    }

    private static bool? ShowSelectGroupDialog(SelectGroupDialogViewModel vm, string title)
    {
        Window dialog = CreateBaseDialog(title);
        ComboBox groups = new()
        {
            ItemsSource = vm.Groups,
            SelectedItem = vm.SelectedGroup,
            ItemTemplate = new FuncDataTemplate<GroupItemViewModel>((g, _) =>
                new TextBlock { Text = g?.Name ?? string.Empty }, true)
        };

        bool? result = null;
        Button ok = new() { Content = "OK", MinWidth = 84 };
        Button cancel = new() { Content = "Cancel", MinWidth = 84, IsCancel = true };
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            vm.SelectedGroup = groups.SelectedItem as GroupItemViewModel;
            result = vm.SelectedGroup != null;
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
                new TextBlock { Text = "Select group" },
                groups,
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

    private static bool? ShowSelectAccountDialog(SelectAccountDialogViewModel vm, string title)
    {
        Window dialog = CreateBaseDialog(title);
        TextBox searchBox = new()
        {
            Watermark = "Search accounts...",
            Text = vm.SearchText
        };
        searchBox.TextChanged += (_, _) =>
        {
            vm.SearchText = searchBox.Text ?? string.Empty;
        };

        ListBox accounts = new()
        {
            MaxHeight = 260,
            ItemsSource = vm.FilteredAccounts,
            SelectedItem = vm.SelectedAccount,
            ItemTemplate = new FuncDataTemplate<IAccountItemViewModel>((a, _) =>
            {
                return new TextBlock { Text = a?.DisplayOrUsername ?? string.Empty };
            }, true)
        };
        accounts.SelectionChanged += (_, _) =>
        {
            vm.SelectedAccount = accounts.SelectedItem as IAccountItemViewModel;
        };

        bool? result = null;
        Button ok = new() { Content = "OK", MinWidth = 84 };
        Button cancel = new() { Content = "Cancel", MinWidth = 84, IsCancel = true };
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            result = vm.SelectedAccount != null;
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
                new TextBlock { Text = "Select replacement account" },
                searchBox,
                accounts,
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
}
