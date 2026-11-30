using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Tests.TestSupport;

internal sealed class InlineUiThread : IUiThread
{
    public int PostCount { get; private set; }

    public bool CheckAccess() => true;

    public void Post(Action action, UiPriority priority = UiPriority.Normal)
    {
        PostCount++;
        action();
    }

    public void Invoke(Action action) => action();

    public T Invoke<T>(Func<T> func) => func();

    public Task InvokeAsync(Action action, UiPriority priority = UiPriority.Normal)
    {
        action();
        return Task.CompletedTask;
    }

    public Task<T> InvokeAsync<T>(Func<T> func, UiPriority priority = UiPriority.Normal) => Task.FromResult(func());
}

internal sealed class RecordingDialogService : IDialogService
{
    public List<(string Message, string Title)> Messages { get; } = new();

    public bool ThrowOnMessage { get; set; }

    public Task ShowMessageAsync(string message, string title, DialogIcon icon = DialogIcon.None)
    {
        if (ThrowOnMessage)
        {
            throw new InvalidOperationException("dialog failed");
        }

        Messages.Add((message, title));
        return Task.CompletedTask;
    }

    public bool ConfirmResult { get; set; } = true;

    public List<string> Confirmations { get; } = new();

    public Task<bool> ConfirmAsync(string message, string title, DialogIcon icon = DialogIcon.Question, string? imagePath = null)
    {
        Confirmations.Add(message);
        return Task.FromResult(ConfirmResult);
    }

    public Task<bool?> ChooseAsync(string message, string title, string firstChoice, string secondChoice, DialogIcon icon = DialogIcon.Question) =>
        Task.FromResult<bool?>(null);
}

internal sealed class StubFilePicker : IFilePickerService
{
    public string? Result { get; set; }

    public string? SaveResult { get; set; }

    public string? LastTitle { get; private set; }

    public IReadOnlyList<FileTypeFilter>? LastFilters { get; private set; }

    public string? LastInitialDirectory { get; private set; }

    public string? LastDefaultExtension { get; private set; }

    public Task<string?> OpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null)
    {
        Record(title, filters, initialDirectory);
        return Task.FromResult(Result);
    }

    public Task<string?> SaveFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null, string? suggestedFileName = null, string? defaultExtension = null)
    {
        Record(title, filters, initialDirectory);
        LastDefaultExtension = defaultExtension;
        return Task.FromResult(SaveResult);
    }

    public Task<string?> PickFolderAsync(string title, string? initialDirectory = null)
    {
        Record(title, null, initialDirectory);
        return Task.FromResult(Result);
    }

    public Task<IReadOnlyList<string>> PickFoldersAsync(string title, string? initialDirectory = null) =>
        Task.FromResult<IReadOnlyList<string>>(Result == null ? Array.Empty<string>() : new[] { Result });

    private void Record(string title, IReadOnlyList<FileTypeFilter>? filters, string? initialDirectory)
    {
        LastTitle = title;
        LastFilters = filters;
        LastInitialDirectory = initialDirectory;
    }
}

internal sealed class RecordingWindowService(IWindowService inner) : IWindowService
{
    public List<object> Shown { get; } = [];

    public Task<bool?> ShowDialogAsync<TViewModel>(TViewModel viewModel)
        where TViewModel : class
    {
        Shown.Add(viewModel);
        return inner.ShowDialogAsync(viewModel);
    }

    public IDisposable Show<TViewModel>(TViewModel viewModel, Action? onClosed = null, bool modal = false)
        where TViewModel : class
    {
        Shown.Add(viewModel);
        return inner.Show(viewModel, onClosed, modal);
    }
}

internal sealed class StubOffscreenRenderer : SkyRender.Offscreen.IOffscreenRenderer
{
    public Task<byte[]> RenderToPngAsync(SkyRender.Offscreen.OffscreenRenderRequest request) => throw new NotSupportedException();

    public Task<byte[]> RenderToBgra32Async(SkyRender.Offscreen.OffscreenRenderRequest request) => throw new NotSupportedException();

    public void InvalidateCaches()
    {
    }

    public Task PrewarmAsync(SkyRender.Offscreen.OffscreenRenderRequest request) => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class RecordingClipboard : IClipboardService
{
    public Task SetTextAsync(string text) => Task.CompletedTask;
}
