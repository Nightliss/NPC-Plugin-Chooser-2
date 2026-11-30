using FluentAssertions;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class CsvReportTests
{
    private sealed class FixedPathPicker(string? path) : IFilePickerService
    {
        public string? DefaultExtension { get; private set; }

        public Task<string?> OpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null) =>
            Task.FromResult<string?>(null);

        public Task<string?> SaveFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null,
            string? suggestedFileName = null, string? defaultExtension = null)
        {
            DefaultExtension = defaultExtension;
            return Task.FromResult(path);
        }

        public Task<string?> PickFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);

        public Task<IReadOnlyList<string>> PickFoldersAsync(string title, string? initialDirectory = null) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class RecordingDialogs : IDialogService
    {
        public List<string> Messages { get; } = [];

        public Task ShowMessageAsync(string message, string title, DialogIcon icon = DialogIcon.None)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string message, string title, DialogIcon icon = DialogIcon.Question, string? imagePath = null) =>
            Task.FromResult(false);

        public Task<bool?> ChooseAsync(string message, string title, string firstChoice, string secondChoice,
            DialogIcon icon = DialogIcon.Question) => Task.FromResult<bool?>(null);
    }

    [Fact]
    public async Task SaveWritesBomAndEscapedRows()
    {
        using var dir = new TempDir();
        string path = dir.Combine("report.csv");
        var picker = new FixedPathPicker(path);

        await CsvReport.SaveAsync(picker, new RecordingDialogs(), "Save", "report.csv", ["A", "B"],
            [["plain", "has,comma"], ["say \"hi\"", null], ["line\nbreak", "x"]]);

        byte[] bytes = await File.ReadAllBytesAsync(path);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Should().Be(
            "A,B" + Environment.NewLine +
            "plain,\"has,comma\"" + Environment.NewLine +
            "\"say \"\"hi\"\"\"," + Environment.NewLine +
            "\"line\nbreak\",x" + Environment.NewLine);
        picker.DefaultExtension.Should().Be("csv");
    }

    [Fact]
    public async Task UnwritablePathShowsErrorAndDoesNotThrow()
    {
        using var dir = new TempDir();
        var dialogs = new RecordingDialogs();

        await CsvReport.SaveAsync(new FixedPathPicker(dir.Path), dialogs, "Save", "r.csv", ["A"], [["x"]]);

        dialogs.Messages.Should().ContainSingle().Which.Should().Contain(dir.Path);
    }

    [Fact]
    public async Task CancelledPickerWritesNothing()
    {
        var dialogs = new RecordingDialogs();

        await CsvReport.SaveAsync(new FixedPathPicker(null), dialogs, "Save", "r.csv", ["A"], [["x"]]);

        dialogs.Messages.Should().BeEmpty();
    }
}
