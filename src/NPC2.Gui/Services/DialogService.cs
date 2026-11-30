using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Services;

public sealed class DialogService(IWindowService windows) : IDialogService
{
    public Task ShowMessageAsync(string message, string title, DialogIcon icon = DialogIcon.None) =>
        ShowAsync(new ScrollableMessageBoxViewModel(message, title, icon));

    public async Task<bool> ConfirmAsync(string message, string title, DialogIcon icon = DialogIcon.Question, string? imagePath = null)
    {
        var vm = new ScrollableMessageBoxViewModel(message, title, icon, imagePath, "Yes", "No");
        await ShowAsync(vm);
        return vm.Result == true;
    }

    public async Task<bool?> ChooseAsync(string message, string title, string firstChoice, string secondChoice, DialogIcon icon = DialogIcon.Question)
    {
        var vm = new ScrollableMessageBoxViewModel(message, title, icon, null, firstChoice, secondChoice, showCancel: true);
        await ShowAsync(vm);
        return vm.Result;
    }

    private Task<bool?> ShowAsync(ScrollableMessageBoxViewModel vm) => windows.ShowDialogAsync(vm);
}
