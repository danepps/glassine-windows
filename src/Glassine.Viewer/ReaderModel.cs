using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Glassine.Core;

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

    public event PropertyChangedEventHandler? PropertyChanged;

    public string WindowTitle => document is null ? AppName : $"{document.Name} \u2013 {AppName}";

    public bool HasDocument => document is not null;

    /// <summary>The page the reader is on, from 0.</summary>
    public int Page => page;

    /// <summary>"Page 2 of 20", or nothing without a document.</summary>
    public string Readout => document is null ? "" : document.Readout(page);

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
        CanSave = canEdit;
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

    /// <summary>The dark paper pages are shown on, or null for their own colours.</summary>
    public DarkPaper? Paper { get; set => Set(ref field, value); }

    public void Opening(string name) => Message = $"Opening {name}\u2026";

    /// <summary>Shows a document, from its first page. The sidebar opens for one with an outline.</summary>
    public void Show(ViewerDocument shown)
    {
        document = shown;
        page = 0;
        Message = "";
        Changed(nameof(HasDocument));
        Changed(nameof(WindowTitle));
        Changed(nameof(Readout));
        Changed(nameof(ZoomText));
        Outline = new([]);
        HasNoHeadings = IsChoosingPage = false;
        CanRemoveAuthors = CanExportHighlights = false;
        IsFinding = false;
        Pane = SidebarPane.Contents;
    }

    /// <summary>Brings out the find field, and the results in the sidebar.</summary>
    public void OpenFind()
    {
        if (document is null) return;
        IsFinding = true;
        ShowPane(SidebarPane.Results);
    }

    public void CloseFind()
    {
        IsFinding = false;
        DismissResults();
    }

    /// <summary>Nothing is being looked for: the results leave, and as on the Mac the sidebar with them.</summary>
    public void DismissResults()
    {
        if (Pane != SidebarPane.Results) return;
        IsSidebarOpen = false;
        Pane = SidebarPane.Contents;
    }

    public void ShowPane(SidebarPane pane)
    {
        Pane = pane;
        IsSidebarOpen = true;
    }

    /// <summary>Fills in the sidebar, which can be later than the first page.</summary>
    public void ShowOutline(ViewerDocument from, IReadOnlyList<OutlineRow> rows)
    {
        if (from != document) return;
        Outline = new(rows);
        HasNoHeadings = rows.Count == 0;
        if (Pane == SidebarPane.Contents) IsSidebarOpen = rows.Count > 0; // or the reader is already finding something
    }

    /// <summary>The document that was being opened is not to be shown after all.</summary>
    public void Stayed() => Message = "";

    public void Failed(string name, string reason) => Message = $"{name} could not be opened. {reason}";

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
