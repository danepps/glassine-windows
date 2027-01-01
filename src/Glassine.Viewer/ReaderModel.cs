using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Glassine.Viewer;

/// <summary>What the sidebar shows.</summary>
public enum SidebarPane { Contents, Results, Highlights }

/// <summary>What the window's words and lists say. The window binds to it and holds no rules of its own.</summary>
public sealed class ReaderModel : INotifyPropertyChanged
{
    public const string AppName = "Glassine";

    private ViewerDocument? document;
    private int page;
    private double zoom = 1;
    private int percent;
    private (SidebarPane Pane, bool Open)? beforeResults;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string WindowTitle => document is null ? AppName : $"{document.Name} \u2013 {AppName}";

    public bool HasDocument => document is not null;

    /// <summary>The page the reader is on, from 0.</summary>
    public int Page => page;

    /// <summary>A single long page has a scroll percentage in place of a printed page number.</summary>
    public string Readout => document is null ? "" : document.NeedsPages ? $"{percent}%" : document.Readout(page);

    public int Percent => percent;

    public void ProgressChanged(double fraction)
    {
        int next = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 100);
        if (percent == next || document is not { NeedsPages: true }) return;
        percent = next;
        Changed(nameof(Readout));
    }

    public string ZoomText => document is null ? "" : zoom.ToString("P0", CultureInfo.CurrentCulture);

    /// <summary>What the window says in place of a page: that it is opening something, or why it could not.</summary>
    public string Message { get; private set => Set(ref field, value); } = "";

    public OutlineTree Outline { get; private set => Set(ref field, value); } = new([]);

    /// <summary>The document has been looked through for an outline, and there is none.</summary>
    public bool HasNoHeadings { get; private set => Set(ref field, value); }

    /// <summary>Going to a page: the field for it has taken the readout's place.</summary>
    public bool IsChoosingPage { get; set => Set(ref field, value); }

    public bool CanGoBack { get; private set => Set(ref field, value); }
    public bool CanGoForward { get; private set => Set(ref field, value); }

    public void OfferHistory(NavigationHistory history) => (CanGoBack, CanGoForward) = (history.CanGoBack, history.CanGoForward);

    public bool IsSidebarOpen { get; set => Set(ref field, value); }

    public SidebarPane Pane
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
            Changed(nameof(Pane));
            Changed(nameof(ShowsContents));
            Changed(nameof(ShowsResults));
            Changed(nameof(ShowsHighlights));
        }
    }

    public bool ShowsContents => Pane == SidebarPane.Contents;
    public bool ShowsResults => Pane == SidebarPane.Results;
    public bool ShowsHighlights => Pane == SidebarPane.Highlights;

    // What the menus offer.

    /// <summary>There is a selection, and the document lets it be copied.</summary>
    public bool CanCopy { get; private set => Set(ref field, value); }

    public bool HasSelection { get; private set => Set(ref field, value); }

    /// <summary>The document lets itself be printed.</summary>
    public bool CanPrint { get; private set => Set(ref field, value); }

    /// <summary>There is a selection, and the document takes highlights.</summary>
    public bool CanHighlight { get; private set => Set(ref field, value); }

    /// <summary>The document's highlights can be changed, and so it can be saved.</summary>
    public bool CanSave { get; private set => Set(ref field, value); }

    public bool CanRemoveAuthors { get; private set => Set(ref field, value); }
    public bool CanExportHighlights { get; private set => Set(ref field, value); }
    public string UndoText { get; private set => Set(ref field, value); } = "Undo";
    public string RedoText { get; private set => Set(ref field, value); } = "Redo";
    public bool CanUndo { get; private set => Set(ref field, value); }
    public bool CanRedo { get; private set => Set(ref field, value); }

    /// <param name="canEdit"><see cref="HighlightEditor.CanEdit"/>, or false until it is known.</param>
    public void Offer(ViewerDocument? from, bool canEdit, bool hasSelection)
    {
        var edits = from?.Highlights;
        canEdit &= from is not null;
        CanSave = canEdit;
        CanPrint = from is { CanPrint: true };
        HasSelection = hasSelection;
        CanCopy = hasSelection && from is { CanCopy: true };
        CanHighlight = canEdit && hasSelection;
        (CanUndo, UndoText) = Named("Undo", edits?.UndoName);
        (CanRedo, RedoText) = Named("Redo", edits?.RedoName);

        static (bool, string) Named(string verb, string? what) => what is null ? (false, verb) : (true, $"{verb} {what}");
    }

    /// <summary>What takes a look at every page to know.</summary>
    public void OfferWhole(ViewerDocument from, bool hasAuthors, bool hasHighlights)
    {
        if (from != document) return;
        CanRemoveAuthors = hasAuthors && CanSave;
        CanExportHighlights = hasHighlights && from.CanCopy;
    }

    /// <summary>The document has been saved as another file.</summary>
    public void Renamed() => Changed(nameof(WindowTitle));

    /// <summary>The find field is out.</summary>
    public bool IsFinding { get; private set => Set(ref field, value); }

    /// <summary>The document needs a password, and the field for it is out.</summary>
    public bool IsLocked { get; private set => Set(ref field, value); }

    /// <summary>What the line over the password field says. The words are those of the Mac's PDFKit.</summary>
    public string PasswordPrompt { get; private set => Set(ref field, value); } = "";

    /// <param name="wasWrong">A password was given, and it was not the right one.</param>
    public void AskPassword(bool wasWrong)
    {
        if (document is not null)
        {
            // The file has been read again, and is protected now. Nothing of what it said is to be seen meanwhile.
            Release();
            IsChoosingPage = IsFinding = IsSidebarOpen = false;
            Pane = SidebarPane.Contents;
            foreach (string name in (string[])[nameof(HasDocument), nameof(WindowTitle), nameof(Readout), nameof(ZoomText)]) Changed(name);
        }
        Message = "";
        PasswordPrompt = wasWrong ? "Invalid Password" : "Please enter the password below.";
        IsLocked = true;
    }

    /// <summary>Lets go of the document, which has been closed. The window can outlast it.</summary>
    public void Release()
    {
        beforeResults = null;
        document = null;
        Outline = new([]);
        CanRemoveAuthors = CanExportHighlights = false;
        Offer(null, canEdit: false, hasSelection: false);
    }

    public void Opening(string name)
    {
        if (!IsLocked) Message = $"Opening {name}\u2026"; // or it would be over the password field
    }

    private bool isSidebarDecided;

    /// <summary>Whether the sidebar was open, to be kept; null when that says nothing about how the reader wants it.</summary>
    public bool? SidebarToKeep => isSidebarDecided && Pane != SidebarPane.Results ? IsSidebarOpen : null;

    /// <summary>Shows a document.</summary>
    /// <param name="sidebar">Whether the sidebar is open. When null, it opens for a document with an outline.</param>
    public void Show(ViewerDocument shown, bool? sidebar = null)
    {
        page = percent = 0;
        beforeResults = null;
        Outline = new([]);
        Take(shown);
        IsSidebarOpen = sidebar ?? IsSidebarOpen;
        isSidebarDecided = sidebar is not null;
        HasNoHeadings = IsChoosingPage = false;
        CanRemoveAuthors = CanExportHighlights = false;
        IsFinding = false;
        Pane = SidebarPane.Contents;
    }

    /// <summary>
    /// Shows another version of the same document, its file changed or typeset anew. Everything
    /// around it stays as it is. Its outline should have been read by now, off the interface's thread.
    /// </summary>
    public void ShowAgain(ViewerDocument shown)
    {
        page = Math.Min(page, shown.PageSizes.Count - 1);
        Take(shown);
        ShowOutline(shown, shown.Outline);
    }

    private void Take(ViewerDocument shown)
    {
        document = shown;
        Message = "";
        IsLocked = false;
        Changed(nameof(HasDocument));
        Changed(nameof(WindowTitle));
        Changed(nameof(Readout));
        Changed(nameof(ZoomText));
    }

    /// <summary>Brings out the find field, and the results in the sidebar.</summary>
    public void OpenFind(bool openResults = true)
    {
        if (document is null) return;
        IsFinding = true;
        ShowPane(SidebarPane.Results, openResults);
    }

    public void CloseFind()
    {
        IsFinding = false;
        DismissResults();
    }

    /// <summary>Restore the previous pane only if the reader has not since picked a different one.</summary>
    public void DismissResults()
    {
        if (Pane != SidebarPane.Results) return;
        var previous = beforeResults ?? (Pane: SidebarPane.Contents, Open: false);
        beforeResults = null;
        IsSidebarOpen = previous.Open;
        Pane = previous.Pane;
    }

    public void ShowPane(SidebarPane pane, bool open = true)
    {
        if (pane == SidebarPane.Results)
            beforeResults ??= (Pane, IsSidebarOpen);
        else beforeResults = null;
        Pane = pane;
        IsSidebarOpen = open;
    }

    /// <summary>Fills in the sidebar, which can be later than the first page.</summary>
    public void ShowOutline(ViewerDocument from, IReadOnlyList<OutlineRow> rows)
    {
        if (from != document) return;
        Outline = Outline.With(rows);
        HasNoHeadings = rows.Count == 0;
        if (Pane == SidebarPane.Contents && !isSidebarDecided) IsSidebarOpen = rows.Count > 0; // or the reader is already finding something
        isSidebarDecided = true;
    }

    /// <summary>The document that was being opened is not to be shown after all.</summary>
    public void Stayed() => Message = "";

    public void Failed(string name, string reason)
    {
        IsLocked = false;
        Message = $"{name} could not be opened. {reason}";
    }

    public void PageChanged(int current)
    {
        if (current == page) return;
        page = current;
        Changed(nameof(Readout));
    }

    public void ZoomChanged(double current)
    {
        zoom = current;
        Changed(nameof(ZoomText));
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}
