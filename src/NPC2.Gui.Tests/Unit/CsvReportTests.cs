using FluentAssertions;
using NPC2.Gui.Services;
using NPC2.Gui.Tests.TestSupport;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class CsvReportTests
{
    [Fact]
    public async Task SaveWritesBomAndEscapedRows()
    {
        using var dir = new TempDir();
        string path = dir.Combine("report.csv");
        var picker = new StubFilePicker { SaveResult = path };

        await CsvReport.SaveAsync(picker, new RecordingDialogService(), "Save", "report.csv", ["A", "B"],
            [["plain", "has,comma"], ["say \"hi\"", null], ["line\nbreak", "x"]]);

        byte[] bytes = await File.ReadAllBytesAsync(path);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Should().Be(
            "A,B" + Environment.NewLine +
            "plain,\"has,comma\"" + Environment.NewLine +
            "\"say \"\"hi\"\"\"," + Environment.NewLine +
            "\"line\nbreak\",x" + Environment.NewLine);
        picker.LastDefaultExtension.Should().Be("csv");
    }

    [Fact]
    public async Task UnwritablePathShowsErrorAndDoesNotThrow()
    {
        using var dir = new TempDir();
        var dialogs = new RecordingDialogService();

        await CsvReport.SaveAsync(new StubFilePicker { SaveResult = dir.Path }, dialogs, "Save", "r.csv", ["A"], [["x"]]);

        dialogs.Messages.Should().ContainSingle().Which.Message.Should().Contain(dir.Path);
    }

    [Fact]
    public async Task CancelledPickerWritesNothing()
    {
        var dialogs = new RecordingDialogService();

        await CsvReport.SaveAsync(new StubFilePicker(), dialogs, "Save", "r.csv", ["A"], [["x"]]);

        dialogs.Messages.Should().BeEmpty();
    }
}
