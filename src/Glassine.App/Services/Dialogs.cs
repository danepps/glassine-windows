using Glassine.App.Diagnostics;
using Glassine.Core;
using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Glassine.App.Services;

/// <summary>The window's dialogs, one at a time: XAML allows no more, so a second waits for the first to close.</summary>
/// <param name="root">The window's content.</param>
internal sealed class Dialogs(FrameworkElement root)
{
    private Task showing = Task.CompletedTask;

    public bool IsOpen => !showing.IsCompleted;

    /// <summary>A dialog has closed. Another may be about to open.</summary>
    public event Action? Closed;

    private async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        while (IsOpen) await showing;
        dialog.XamlRoot = root.XamlRoot;
        dialog.RequestedTheme = root.ActualTheme;
        var shown = dialog.ShowAsync().AsTask();
        showing = shown;
        try
        {
            return await shown;
        }
        finally
        {
            Closed?.Invoke();
        }
    }

    /// <param name="first">The button that Enter presses: the primary one if there is one, unless said otherwise.</param>
    public Task<ContentDialogResult> AskAsync(string heading, string text, string? primary, string? secondary, string close, ContentDialogButton? first = null) => ShowAsync(new()
    {
        Title = heading,
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
        PrimaryButtonText = primary ?? "",
        SecondaryButtonText = secondary ?? "",
        CloseButtonText = close,
        DefaultButton = first ?? (primary is null ? ContentDialogButton.Close : ContentDialogButton.Primary),
    });

    /// <summary>
    /// Gets files from Windows, by its dialog or by a drop. Should that fail, for whatever reason, the reader is
    /// told: nothing awaits the command that asked, so the error would end the app.
    /// </summary>
    /// <param name="problem">What to say then.</param>
    /// <returns>Null also when it failed.</returns>
    public async Task<T?> PickAsync<T>(Func<Task<T?>> pick, string problem = "Windows could not show its file dialog.") where T : class
    {
        try
        {
            return await pick();
        }
        catch (Exception error)
        {
            ErrorLog.Caught("getting files from Windows", error);
            await AskAsync(problem, error.Message, null, null, "OK");
            return null;
        }
    }

    /// <summary>Shows the whole of an address and asks whether to open it. Enter and Escape do not.</summary>
    public async Task<bool> AskToOpenAsync(string address) => await ShowAsync(new()
    {
        Title = LinkWords.Question,
        Content = Address(address, LinkWords.Warning),
        PrimaryButtonText = "Open",
        CloseButtonText = "Cancel",
        DefaultButton = ContentDialogButton.Close,
    }) == ContentDialogResult.Primary;

    public Task RefuseAsync(string address, LinkRefusal refusal) => ShowAsync(new()
    {
        Title = LinkWords.Refused,
        Content = Address(address, LinkWords.Reason(refusal)),
        CloseButtonText = "OK",
        DefaultButton = ContentDialogButton.Close,
    });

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
            // WinUI drops everything after the first line if Text is set while the box is single-line.
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 170, IsReadOnly = !editable, IsSpellCheckEnabled = true,
            Text = note,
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
                Spacing = 12, MaxWidth = 400,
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

    /// <summary>The page as ordinary text, for a screen reader or to select and copy with the keyboard.</summary>
    public Task ShowPageTextAsync(string heading, string text)
    {
        var page = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, IsReadOnly = true,
            IsSpellCheckEnabled = false, MaxWidth = 460, Height = Math.Clamp(root.ActualHeight * 0.55, 120, 420),
            Text = text, // must follow AcceptsReturn, as in the note editor
        };
        Name(page, "PageText", heading);
        ScrollViewer.SetVerticalScrollBarVisibility(page, ScrollBarVisibility.Auto);
        var dialog = new ContentDialog { Title = heading, Content = page, CloseButtonText = "Close" };
        dialog.Opened += (_, _) =>
        {
            page.Focus(FocusState.Programmatic);
            page.Select(0, 0);
        };
        return ShowAsync(dialog);
    }

    /// <summary>The settings. Each is kept as it is chosen, and seen at once, so there is nothing to confirm.</summary>
    /// <param name="change">Is told only of what the reader does: opening the settings and closing them decides nothing.</param>
    /// <returns>Whether the reader asked to clear the history. That has a question of its own, which has to wait for this to close.</returns>
    public async Task<bool> ShowSettingsAsync(AppSettings settings, Action<Func<AppSettings, AppSettings>> change)
    {
        string last = AnnotationAuthor.FromStored(settings.AnnotationAuthor).Name ?? "";
        var name = new TextBox { Text = last, Header = "Author name:", PlaceholderText = "No name", IsSpellCheckEnabled = false };
        Name(name, "SettingsAuthorName", "Author name");
        name.Loaded += (_, _) => name.SelectAll();
        name.TextChanged += (_, _) =>
        {
            if (name.Text == last) return; // XAML also tells of the text it was given to begin with
            last = name.Text;
            change(known => known with { AnnotationAuthor = AnnotationAuthor.FromAnswer(last).Stored });
        };

        var dialog = new ContentDialog { Title = "Settings", CloseButtonText = "Close" };
        const string inversion = "Invert page colors in dark mode";
        var invert = new CheckBox { Content = new TextBlock { Text = inversion, TextWrapping = TextWrapping.Wrap }, IsChecked = settings.InvertsPages };
        Name(invert, "SettingsInvert", inversion);
        var paper = Choice("SettingsDarkPaper", "Dark paper:", ["Black", "Charcoal", "Gray"], (int)settings.ChosenPaper, index => Change(known => known.With((DarkPaper)index)));
        paper.IsEnabled = settings.InvertsPages;
        invert.Click += (_, _) =>
        {
            bool inverts = paper.IsEnabled = invert.IsChecked == true;
            Change(known => known.WithInversion(inverts));
        };
        bool clear = false;
        var forget = new Button { Content = "Clear History\u2026" };
        AutomationProperties.SetAutomationId(forget, "SettingsClearHistory");
        forget.Click += (_, _) =>
        {
            clear = true;
            dialog.Hide();
        };
        const string choose = "Choose default apps in Windows";
        var defaults = new Button { Content = new TextBlock { Text = choose, TextWrapping = TextWrapping.Wrap } };
        Name(defaults, "SettingsDefaultApps", choose);
        var instructions = Caption("You can choose different apps for PDF and Markdown files.");
        defaults.Click += async (_, _) =>
        {
            if (!await ReaderView.Succeeds(Handover.ChooseDefaultsAsync))
                instructions.Text = "Open Windows Settings, then select Apps and Default apps.";
        };

        var look = settings.Markdown;
        dialog.Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 16, MaxWidth = 400, Padding = new(0, 0, 16, 0),
                Children =
                {
                    Section("Annotations", name, Caption(AuthorQuestion.SettingCaption)),
                    Section("Reading",
                        Caption("Reading and Markdown changes apply to all tabs immediately."),
                        Choice("SettingsAppearance", "Appearance:", ["System", "Light", "Dark"], (int)settings.ChosenAppearance, index => Change(known => known.With((Appearance)index))),
                        invert, paper),
                    Section("Markdown",
                        Choice("SettingsMarkdownStyle", "Markdown style:", [.. MarkdownLook.Styles.Select(style => style.Title)], MarkdownLook.Styles.Index().First(style => style.Item.Id == look.Style).Index,
                            index => Typeset(known => known with { Style = MarkdownLook.Styles[index].Id })),
                        Choice("SettingsMarkdownSize", "Markdown text size:", [.. MarkdownLook.Sizes.Select(size => $"{size} pt")], MarkdownLook.Sizes.Index().First(size => size.Item == look.Size).Index,
                            index => Typeset(known => known with { Size = MarkdownLook.Sizes[index] })),
                        Choice("SettingsMarkdownLayout", "Markdown layout:", ["Pages", "Continuous"], look.IsContinuous ? 1 : 0, index => Typeset(known => known with { IsContinuous = index == 1 }))),
                    Section("Privacy", forget, Caption("Forgets the recent documents and your place in each.")),
                    Section("Windows", defaults, instructions),
                },
            },
        };
        await ShowAsync(dialog);
        return clear;

        void Change(Func<AppSettings, AppSettings> how)
        {
            change(how);
            dialog.RequestedTheme = root.RequestedTheme; // it is not under the root, which has just been told
        }

        void Typeset(Func<MarkdownLook, MarkdownLook> how) => change(known => known.With(how(known.Markdown)));

        static TextBlock Caption(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };

        static StackPanel Section(string title, params UIElement[] controls)
        {
            var heading = new TextBlock { Text = title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            var section = new StackPanel { Spacing = 6, Children = { heading } };
            foreach (var control in controls) section.Children.Add(control);
            return section;
        }
    }

    /// <param name="log">Where errors are written. The file is there only once there has been one.</param>
    public Task ShowAboutAsync(BuildStamp build, string log)
    {
        var lines = new TextBlock { Text = build.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(lines, "AboutBuild");
        var copy = new Button { Content = "Copy Details" };
        copy.Click += async (_, _) => copy.Content = await TextClipboard.SetAsync(build.Text) ? "Copied" : "Not Copied";

        var place = new TextBlock
        {
            Text = BuildStamp.Shown(log, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        };
        AutomationProperties.SetAutomationId(place, "AboutLog");
        bool isThere = File.Exists(log);
        var note = new TextBlock { Text = "There is no log yet: no error has been recorded.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7, Visibility = isThere ? Visibility.Collapsed : Visibility.Visible };
        var show = new Button { Content = "Show in File Explorer", IsEnabled = isThere };
        show.Click += async (_, _) =>
        {
            if (await ReaderView.Succeeds(() => Handover.ShowAsync(log))) return;
            note.Text = "The log could not be shown.";
            note.Visibility = Visibility.Visible;
        };
        return ShowAsync(new()
        {
            Title = "About Glassine",
            Content = new StackPanel
            {
                Spacing = 20, MaxWidth = 400,
                Children =
                {
                    new StackPanel { Spacing = 8, Children = { lines, copy } },
                    new StackPanel { Spacing = 8, Children = { new TextBlock { Text = "Error log:" }, place, note, show } },
                },
            },
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
        });
    }

    private static ComboBox Choice(string id, string header, string[] names, int chosen, Action<int> choose)
    {
        var box = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (string item in names) box.Items.Add(item);
        box.SelectedIndex = chosen;
        Name(box, id, header.TrimEnd(':'));
        box.SelectionChanged += (_, _) => choose(box.SelectedIndex);
        return box;
    }

    private static void Name(Control box, string id, string name)
    {
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, name);
    }
}
