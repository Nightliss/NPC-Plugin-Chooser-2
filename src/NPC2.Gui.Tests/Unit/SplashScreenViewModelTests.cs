using System.Reactive.Concurrency;
using FluentAssertions;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class SplashScreenViewModelTests
{
    private sealed class ThrowingDialogService : IDialogService
    {
        public Task ShowMessageAsync(string message, string title, DialogIcon icon = DialogIcon.None) =>
            throw new InvalidOperationException("dialog failed");

        public Task<bool> ConfirmAsync(string message, string title, DialogIcon icon = DialogIcon.Question, string? imagePath = null) =>
            Task.FromResult(false);

        public Task<bool?> ChooseAsync(string message, string title, string firstChoice, string secondChoice, DialogIcon icon = DialogIcon.Question) =>
            Task.FromResult<bool?>(null);
    }

    private static SplashScreenViewModel Make(InlineUiThread ui, IDialogService dialogs, HistoricalScheduler clock) =>
        new("1.0", ui, dialogs, clock);

    [Fact]
    public async Task CloseRaisesRequestCloseOnce()
    {
        var clock = new HistoricalScheduler();
        SplashScreenViewModel splash = Make(new InlineUiThread(), new RecordingDialogService(), clock);
        int closes = 0;
        splash.RequestClose += () => closes++;

        await splash.CloseSplashScreenAsync();
        await splash.CloseSplashScreenAsync();

        closes.Should().Be(1);
    }

    [Fact]
    public async Task DoubleCloseShowsQueuedWarningsOnce()
    {
        var dialogs = new RecordingDialogService();
        SplashScreenViewModel splash = Make(new InlineUiThread(), dialogs, new HistoricalScheduler());
        splash.ReportWarning(new GenericWarning("first"));

        await splash.CloseSplashScreenAsync();
        await splash.CloseSplashScreenAsync();

        dialogs.Messages.Should().ContainSingle().Which.Title.Should().Be("Initialization Warning");
    }

    [Fact]
    public async Task WarningsAreShownInQueueOrder()
    {
        var dialogs = new RecordingDialogService();
        SplashScreenViewModel splash = Make(new InlineUiThread(), dialogs, new HistoricalScheduler());
        splash.ReportWarning(new GenericWarning("first"));
        splash.ReportWarning(new GenericWarning("second"));

        await splash.CloseSplashScreenAsync();

        string message = dialogs.Messages.Should().ContainSingle().Subject.Message;
        message.IndexOf("first", StringComparison.Ordinal).Should().BeLessThan(message.IndexOf("second", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RequestCloseIsRaisedOnceEvenWhenDialogThrows()
    {
        SplashScreenViewModel splash = Make(new InlineUiThread(), new ThrowingDialogService(), new HistoricalScheduler());
        splash.ReportWarning(new GenericWarning("boom"));
        int closes = 0;
        splash.RequestClose += () => closes++;

        Func<Task> act = splash.CloseSplashScreenAsync;
        await act.Should().ThrowAsync<InvalidOperationException>();
        await splash.CloseSplashScreenAsync();

        closes.Should().Be(1);
    }

    [Fact]
    public void ProgressBurstCollapsesToOnePostPerWindow()
    {
        var clock = new HistoricalScheduler();
        var ui = new InlineUiThread();
        SplashScreenViewModel splash = Make(ui, new RecordingDialogService(), clock);
        splash.UpdateStep("s", 10);
        int before = ui.PostCount;

        for (int i = 0; i < 5; i++)
        {
            splash.IncrementProgress("item " + i);
        }

        clock.AdvanceBy(TimeSpan.FromMilliseconds(150));

        (ui.PostCount - before).Should().Be(1);
        splash.OperationText.Should().Be("item 4");
        splash.ProgressValue.Should().Be(50);
        splash.Dispose();
    }

    [Fact]
    public void TimerTicksUntilDisposed()
    {
        var clock = new HistoricalScheduler();
        var ui = new InlineUiThread();
        SplashScreenViewModel splash = Make(ui, new RecordingDialogService(), clock);

        clock.AdvanceBy(TimeSpan.FromSeconds(3));
        int ticks = ui.PostCount;
        splash.Dispose();
        clock.AdvanceBy(TimeSpan.FromSeconds(3));

        ticks.Should().Be(3);
        ui.PostCount.Should().Be(ticks);
    }

    [Fact]
    public async Task TimerStopsOnClose()
    {
        var clock = new HistoricalScheduler();
        var ui = new InlineUiThread();
        SplashScreenViewModel splash = Make(ui, new RecordingDialogService(), clock);

        await splash.CloseSplashScreenAsync();
        int ticks = ui.PostCount;
        clock.AdvanceBy(TimeSpan.FromSeconds(3));

        ui.PostCount.Should().Be(ticks);
    }

    [Fact]
    public void ProgressAfterDisposeIsIgnored()
    {
        SplashScreenViewModel splash = Make(new InlineUiThread(), new RecordingDialogService(), new HistoricalScheduler());
        splash.Dispose();

        Action act = () =>
        {
            splash.IncrementProgress("late");
            splash.UpdateStep("late");
        };

        act.Should().NotThrow();
    }

    [Fact]
    public void UpdateStepResetsProgressAndSetsStepText()
    {
        SplashScreenViewModel splash = Make(new InlineUiThread(), new RecordingDialogService(), new HistoricalScheduler());

        splash.UpdateProgress(40, "x");
        splash.UpdateStep("Step 2", 5);

        splash.StepText.Should().Be("Step 2");
        splash.ProgressValue.Should().Be(0);
        splash.OperationText.Should().Be("Please wait...");
        splash.Dispose();
    }
}
