using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace NPC2.Gui.Views;

/// <summary>Splices the repin remedy, in green, directly under the first line of the verdict text; Detail itself stays one plain string.</summary>
public abstract class IssueDetailFormatter : AvaloniaObject
{
    public static readonly AttachedProperty<string?> DetailTextProperty =
        AvaloniaProperty.RegisterAttached<IssueDetailFormatter, TextBlock, string?>("DetailText");

    public static readonly AttachedProperty<string?> RemedyTextProperty =
        AvaloniaProperty.RegisterAttached<IssueDetailFormatter, TextBlock, string?>("RemedyText");

    static IssueDetailFormatter()
    {
        DetailTextProperty.Changed.AddClassHandler<TextBlock>((t, _) => Rebuild(t));
        RemedyTextProperty.Changed.AddClassHandler<TextBlock>((t, _) => Rebuild(t));
    }

    public static string? GetDetailText(TextBlock element) => element.GetValue(DetailTextProperty);

    public static void SetDetailText(TextBlock element, string? value) => element.SetValue(DetailTextProperty, value);

    public static string? GetRemedyText(TextBlock element) => element.GetValue(RemedyTextProperty);

    public static void SetRemedyText(TextBlock element, string? value) => element.SetValue(RemedyTextProperty, value);

    private static void Rebuild(TextBlock textBlock)
    {
        string detail = GetDetailText(textBlock) ?? string.Empty;
        string remedy = GetRemedyText(textBlock) ?? string.Empty;

        InlineCollection inlines = textBlock.Inlines ??= new InlineCollection();
        inlines.Clear();
        if (remedy.Length == 0)
        {
            inlines.Add(new Run(detail));
            return;
        }

        int firstBreak = detail.IndexOf('\n');
        string headline = firstBreak < 0 ? detail : detail[..firstBreak];
        string rest = firstBreak < 0 ? string.Empty : detail[(firstBreak + 1)..];

        if (headline.Length > 0)
        {
            inlines.Add(new Run(headline));
            inlines.Add(new LineBreak());
        }

        var remedyRun = new Run(remedy) { FontWeight = FontWeight.SemiBold };
        remedyRun.Bind(TextElement.ForegroundProperty, textBlock.GetResourceObservable("StatusValidForeground"));
        inlines.Add(remedyRun);
        if (rest.Length > 0)
        {
            inlines.Add(new LineBreak());
            inlines.Add(new Run(rest));
        }
    }
}
