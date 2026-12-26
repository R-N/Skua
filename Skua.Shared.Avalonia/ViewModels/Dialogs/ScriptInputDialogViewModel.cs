using SharedDialog = Skua.Shared.Avalonia.ViewModels.Dialogs.InputDialogViewModel;

// Community scripts create this dialog by the name it had before the view models left Skua.Core.
namespace Skua.Core.ViewModels;

public class InputDialogViewModel : SharedDialog
{
    public InputDialogViewModel(string title, string dialogHint = "", string textBoxHint = "Quantity", bool numericInputOnly = true)
        : base(title, dialogHint, textBoxHint, numericInputOnly)
    {
    }

    public InputDialogViewModel(string title, bool numericInputOnly)
        : base(title, numericInputOnly)
    {
    }

    public InputDialogViewModel(string title, string dialogHint, bool numericInputOnly)
        : base(title, dialogHint, numericInputOnly)
    {
    }
}
