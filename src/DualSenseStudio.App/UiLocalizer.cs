using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

/// <summary>
/// Puts the window into English when <see cref="Loc.English"/> is on, without touching the XAML: every
/// text, button caption, tab header, tooltip and accessibility name is passed through <see cref="Loc.T"/>
/// once, and text blocks and buttons are watched so that text the code writes into them later is
/// translated as it arrives. In Persian nothing is attached and nothing changes.
/// </summary>
public static class UiLocalizer
{
    private static readonly DependencyPropertyDescriptor TextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
    private static readonly DependencyPropertyDescriptor ContentDescriptor =
        DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl));
    private static readonly HashSet<DependencyObject> Watched = new(ReferenceEqualityComparer.Instance);

    /// <summary>Translates the whole tree and keeps watching it for text set later.</summary>
    public static void Attach(DependencyObject root)
    {
        if (!Loc.English) return;
        Walk(root, watch: true);
    }

    /// <summary>Translates a subtree built in code (game cards, prerequisite lines) without retaining discarded cards.</summary>
    public static void Translate(DependencyObject root)
    {
        if (!Loc.English) return;
        Walk(root, watch: false);
    }

    private static void Walk(DependencyObject node, bool watch)
    {
        switch (node)
        {
            case Window window:
                window.Title = Loc.T(window.Title);
                break;
            case TextBlock text:
                TranslateTextBlock(text);
                if (watch && Watched.Add(text)) TextDescriptor.AddValueChanged(text, OnTextChanged);
                break;
            case HeaderedContentControl headered when headered.Header is string header:
                headered.Header = Loc.T(header);
                break;
        }
        if (node is ContentControl content)
        {
            if (content.Content is string s) content.Content = Loc.T(s);
            if (watch && content is not Window && Watched.Add(content)) ContentDescriptor.AddValueChanged(content, OnContentChanged);
        }
        if (node is FrameworkElement element)
        {
            if (element.ToolTip is string tip) element.ToolTip = Loc.T(tip);
            var name = AutomationProperties.GetName(element);
            if (!string.IsNullOrEmpty(name)) AutomationProperties.SetName(element, Loc.T(name));
            if (element is ComboBox combo && combo.ItemsSource == null)
                foreach (var item in combo.Items.OfType<DependencyObject>()) Walk(item, watch);
        }
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Walk(child, watch);
    }

    // A text block made of several runs (a link, a coloured mark) keeps its runs; each is translated.
    // Inlines are found through the logical tree: reading TextBlock.Inlines would turn a plain text block
    // into a text tree for good, and every later Text change would then insert a new Run element
    // (an inheritance walk and a Loaded broadcast) several times a second.
    private static void TranslateTextBlock(TextBlock text)
    {
        var inlines = LogicalTreeHelper.GetChildren(text).OfType<Inline>().ToList();
        if (inlines.Count > 1)
        {
            // Snapshot first: setting Run.Text edits the text container, which ends any live enumeration.
            var runs = inlines.OfType<Run>()
                .Concat(inlines.OfType<Hyperlink>().SelectMany(link => link.Inlines.OfType<Run>())).ToList();
            foreach (var run in runs) run.Text = Loc.T(run.Text);
            return;
        }
        var translated = Loc.T(text.Text);
        if (!ReferenceEquals(translated, text.Text) && translated != text.Text) text.Text = translated;
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock text && Loc.HasPersian(text.Text)) TranslateTextBlock(text);
    }

    private static void OnContentChanged(object? sender, EventArgs e)
    {
        if (sender is ContentControl content && content.Content is string s && Loc.HasPersian(s)) content.Content = Loc.T(s);
    }
}
