using Glassine.Core;
using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Glassine.App.Services;

/// <summary>The window's dialogs, one at a time: XAML allows no more, so a second waits for the first to close.</summary>
/// <param name="root">The window's content.</param>
internal sealed class Dialogs(FrameworkElement root)
{
    private Task showing = Task.CompletedTask;

    public bool IsOpen => !showing.IsCompleted;

    private async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        while (IsOpen) await showing;
        dialog.XamlRoot = root.XamlRoot;
        dialog.RequestedTheme = root.ActualTheme;
        var shown = dialog.ShowAsync().AsTask();
        showing = shown;
        return await shown;
    }

    public Task<ContentDialogResult> AskAsync(string heading, string text, string? primary, string? secondary, string close) => ShowAsync(new()
    {
        Title = heading,
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        PrimaryButtonText = primary ?? "",
        SecondaryButtonText = secondary ?? "",
        CloseButtonText = close,
        DefaultButton = primary is null ? ContentDialogButton.Close : ContentDialogButton.Primary,
    });

    /// <summary>Shows the whole of an address and asks whether to open it. Enter and Escape do not.</summary>
    public async Task<bool> AskToOpenAsync(string address) => await ShowAsync(ClosedByEnter(new()
    {
        Title = LinkWords.Question,
        Content = Address(address, LinkWords.Warning),
        PrimaryButtonText = "Open",
        CloseButtonText = "Cancel",
        DefaultButton = ContentDialogButton.Close,
    })) == ContentDialogResult.Primary;

    public Task RefuseAsync(string address, LinkRefusal refusal) => ShowAsync(ClosedByEnter(new()
    {
        Title = LinkWords.Refused,
        Content = Address(address, LinkWords.Reason(refusal)),
        CloseButtonText = "OK",
        DefaultButton = ContentDialogButton.Close,
    }));

    /// <summary>The address can be selected, so it has the keys at first, and it keeps Enter from the default button.</summary>
    private ContentDialog ClosedByEnter(ContentDialog dialog)
    {
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || FocusManager.GetFocusedElement(root.XamlRoot) is Button) return;
            e.Handled = true;
            dialog.Hide();
        };
        return dialog;
    }

    private static StackPanel Address(string address, string text)
    {
        var whole = new TextBlock { Text = LinkWords.Visible(address), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(whole, "LinkAddress");
        return new()
        {
            Spacing = 12,
            Children = { new ScrollViewer { Content = whole, MaxHeight = 160, Padding = new(0, 0, 12, 0) }, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } },
        };
    }

    /// <summary>Whether to put a name on highlights and notes, and which.</summary>
    /// <returns>Null when the reader sent the question away unanswered, with Escape.</returns>
    public async Task<AnnotationAuthor?> AskAuthorAsync()
    {
        var name = new TextBox { Text = AccountName.Suggested(), PlaceholderText = "Name", IsSpellCheckEnabled = false };
        Name(name, "AuthorName", "Author name");
        name.Loaded += (_, _) => name.SelectAll();
        var dialog = new ContentDialog
        {
            Title = AuthorQuestion.Heading,
            Content = new StackPanel
            {
                Spacing = 12,
                Children = { new TextBlock { Text = AuthorQuestion.Explanation, TextWrapping = TextWrapping.Wrap }, name },
            },
            PrimaryButtonText = AuthorQuestion.AddName,
            SecondaryButtonText = AuthorQuestion.Decline,
            DefaultButton = ContentDialogButton.Primary,
        };
        return await ShowAsync(dialog) switch
        {
            ContentDialogResult.Primary => AnnotationAuthor.FromAnswer(name.Text),
            ContentDialogResult.Secondary => AnnotationAuthor.NoName,
            _ => null,
        };
    }

    /// <param name="save">Takes the note, or says it cannot.</param>
    public Task EditNoteAsync(string passage, string note, bool editable, Func<string, bool> save)
    {
        var text = new TextBox
        {
            Text = note, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 170, IsReadOnly = !editable, IsSpellCheckEnabled = true,
        };
        Name(text, "HighlightNote", "Highlight note");
        ScrollViewer.SetVerticalScrollBarVisibility(text, ScrollBarVisibility.Auto);
        text.Loaded += (_, _) => text.Select(text.Text.Length, 0);
        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };
        var dialog = new ContentDialog
        {
            Title = editable ? "Highlight Note" : "Highlight Note (Read-Only)",
            Content = new StackPanel
            {
                Spacing = 12, Width = 400,
                Children =
                {
                    new TextBlock { Text = passage, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.7 },
                    text, problem,
                },
            },
            PrimaryButtonText = editable ? "Done" : "",
            CloseButtonText = editable ? "Cancel" : "Close",
        };
        dialog.PrimaryButtonClick += (_, e) => e.Cancel = !Save();
        text.PreviewKeyDown += (_, e) =>
        {
            if (!editable || e.Key != VirtualKey.Enter || !Viewing.PdfView.IsDown(VirtualKey.Control)) return;
            e.Handled = true;
            if (Save()) dialog.Hide();
        };
        return ShowAsync(dialog);

        bool Save()
        {
            if (save(text.Text)) return true;
            problem.Text = "This highlight is no longer editable. Copy your note before closing.";
            problem.Visibility = Visibility.Visible;
            return false;
        }
    }

    /// <summary>The settings there are so far: the author's name. Kept as it is typed, so there is nothing to confirm.</summary>
    /// <param name="keep">Is told only of what is typed: opening the settings and closing them decides nothing.</param>
    public Task ShowSettingsAsync(AnnotationAuthor author, Action<AnnotationAuthor> keep)
    {
        string last = author.Name ?? "";
        var name = new TextBox { Text = last, Header = "Author name:", PlaceholderText = "No name", IsSpellCheckEnabled = false };
        Name(name, "SettingsAuthorName", "Author name");
        name.Loaded += (_, _) => name.SelectAll();
        name.TextChanged += (_, _) =>
        {
            if (name.Text == last) return; // XAML also tells of the text it was given to begin with
            last = name.Text;
            keep(AnnotationAuthor.FromAnswer(last));
        };
        return ShowAsync(new()
        {
            Title = "Settings",
            Content = new StackPanel
            {
                Spacing = 6, Width = 400,
                Children = { name, new TextBlock { Text = AuthorQuestion.SettingCaption, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7 } },
            },
            CloseButtonText = "Close",
        });
    }

    private static void Name(TextBox box, string id, string name)
    {
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, name);
    }
}
