using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Tests.TestSupport;

internal static class ViewHelpers
{
    public static T Show<T>(T window) where T : Window
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    public static List<T> Find<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>().ToList();

    public static Button ButtonNamed(Visual root, string content) =>
        Find<Button>(root).Single(b => (b.Content as string) == content);

    public static void Press(Visual root, string content)
    {
        Button button = ButtonNamed(root, content);
        if (button.Command != null)
        {
            button.Command.CanExecute(null).Should().BeTrue(content);
            button.Command.Execute(null);
        }
        else
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        Dispatcher.UIThread.RunJobs();
    }

    public static NpcsMenuSelectionViewModel Npc(string display, string editorId, string formKey)
    {
        NpcsMenuSelectionViewModel npc = Reflect.Uninitialized<NpcsMenuSelectionViewModel>();
        Reflect.SetField(npc, "DisplayName", display);
        Reflect.SetField(npc, "NpcEditorId", editorId);
        Reflect.SetField(npc, "NpcFormKeyString", formKey);
        Reflect.SetField(npc, "NpcFormKey", MutagenFixtures.Fk(formKey));
        return npc;
    }

    public static void AnswerWhenShown<TVm>(RecordingWindowService windows, Action<TVm> answer) where TVm : class
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (windows.Shown.OfType<TVm>().FirstOrDefault() is { } vm)
            {
                timer.Stop();
                answer(vm);
            }
        };
        timer.Start();
    }
}
