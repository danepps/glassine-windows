using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>One thing found, as a row of the results list.</summary>
/// <param name="Index">Its place among the results, from 0.</param>
/// <param name="Label">The page's printed label, or null when it has none of its own.</param>
/// <param name="pageText">The text of the page it is on.</param>
public sealed class FindHit(int index, PdfSearchMatch match, string? label, string pageText)
{
    private const int LettersBefore = 40, LettersAfter = 95;

    public int Index { get; } = index;
    public PdfSearchMatch Match { get; } = match;

    /// <summary>"Page 5", or "Page iii · PDF 3" where the printed number is another.</summary>
    public string Page { get; } = label is null || label == $"{match.PageIndex + 1}"
        ? $"Page {match.PageIndex + 1}" : $"Page {label} \u00B7 PDF {match.PageIndex + 1}";

    // Cut from the page only when a row is shown: there can be tens of thousands.

    /// <summary>What comes before the match, on one line.</summary>
    public string Before
    {
        get
        {
            int start = Math.Max(0, Match.Range.Location - LettersBefore);
            return (start > 0 ? "\u2026" : "") + OnOneLine(start, Match.Range.Location).TrimStart();
        }
    }

    public string Term => OnOneLine(Match.Range.Location, Match.Range.End);

    public string After
    {
        get
        {
            int end = Math.Min(pageText.Length, Match.Range.End + LettersAfter);
            return OnOneLine(Match.Range.End, end).TrimEnd() + (end < pageText.Length ? "\u2026" : "");
        }
    }

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{Page}. {Before}{Term}{After}";

    private string OnOneLine(int start, int end)
    {
        // Not through the middle of a character made of two.
        if (start > 0 && start < pageText.Length && char.IsLowSurrogate(pageText[start])) start--;
        if (end > 0 && end < pageText.Length && char.IsLowSurrogate(pageText[end])) end++;
        var line = new StringBuilder(end - start);
        for (int at = start; at < end; at++)
        {
            char c = pageText[at];
            if (!char.IsWhiteSpace(c)) line.Append(c);
            else if (line.Length == 0 || line[^1] != ' ') line.Append(' ');
        }
        return line.ToString();
    }
}

/// <summary>
/// Finding in a document as the reader types. The search runs off the
/// interface's thread; everything here is called on it, and tells of its
/// changes there. Follows the Mac's FindController.
/// </summary>
/// <param name="post">Queues work for the interface's thread, in order, to be done after the reader's own input.</param>
public sealed class FindSession(Action<Action> post) : INotifyPropertyChanged
{
    /// <summary>With more matches than this, only the one the reader is at is marked on the pages.</summary>
    public const int MarkedLimit = 500;

    /// <summary>How often results are handed over while a search runs.</summary>
    private static readonly TimeSpan pace = TimeSpan.FromMilliseconds(150);

    /// <summary>How many are handed over at a time, so that input gets its turn between.</summary>
    private const int Handful = 200;

    private PdfDocument? document;
    private CancellationTokenSource? running;
    private bool acrossLines;
    private bool stays; // the first match is not to be gone to
    private readonly Dictionary<int, (int First, int Count)> byPage = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>A new search, or none: forget what was marked and selected.</summary>
    public event Action? Cleared;

    /// <summary>There are more matches, or the reader is at another.</summary>
    public event Action? MarksChanged;

    /// <summary>Go to this match.</summary>
    public event Action<FindHit>? Shown;

    /// <summary>In reading order; it grows as the search goes on.</summary>
    public ObservableCollection<FindHit> Hits { get; } = [];

    /// <summary>The match the reader is at, from 0.</summary>
    public int Index { get; private set; }

    public FindHit? Current => Index < Hits.Count ? Hits[Index] : null;

    /// <summary>What was last searched for.</summary>
    public string Query { get; private set; } = "";

    public bool InProgress { get; private set; }

    public bool CanStep => Hits.Count > 0;

    /// <summary>"Match 2 of 9", "9 matches…" while still searching, or "No matches".</summary>
    public string Count => Query.Length == 0 ? ""
        : Hits.Count == 0 ? InProgress ? "" : "No matches"
        : InProgress ? $"{Hits.Count} {(Hits.Count == 1 ? "match" : "matches")}\u2026"
        : $"Match {Index + 1} of {Hits.Count}";

    /// <summary>The line above the results.</summary>
    public string Status
    {
        get
        {
            if (Query.Length == 0) return "";
            string count = $"{Hits.Count} {(Hits.Count == 1 ? "result" : "results")}";
            string status = InProgress ? $"{count} \u00B7 Searching\u2026" : Hits.Count == 0 ? "No matches" : count;
            return Hits.Count > MarkedLimit ? status + "\nOnly the selected match is highlighted" : status;
        }
    }

    /// <summary>Changes the document searched, and ends any search of the one before.</summary>
    /// <param name="again">It is the same document typeset anew: what was searched for is searched for again, and the reader stays where they are.</param>
    public void SetDocument(PdfDocument? searched, bool again = false)
    {
        document = searched;
        Start(again ? Query : "", again && acrossLines);
        stays = again;
    }

    /// <summary>Searches for what the find field holds, unless that is what was last searched for.</summary>
    /// <param name="acrossLines">Find it also where a line ends between its words. The reader's own typing does not ask for that.</param>
    /// <returns>Whether a search was started.</returns>
    public bool Search(string query, bool acrossLines = false)
    {
        string wanted = query.Trim();
        if (wanted == Query && (this.acrossLines || !acrossLines)) return false;
        Start(wanted, acrossLines);
        return true;
    }

    /// <summary>Searches from the beginning, in place of any search still running. An empty query ends the finding.</summary>
    public void Start(string query, bool acrossLines = false)
    {
        this.acrossLines = acrossLines;
        running?.Cancel();
        running = null;
        stays = false;
        Hits.Clear();
        byPage.Clear();
        Index = 0;
        Query = query.Trim();
        InProgress = Query.Length > 0 && document is not null;
        Cleared?.Invoke();
        Changed();
        if (!InProgress) return;

        running = new();
        var (searched, wanted, cancel) = (document!, Query, running.Token);
        var options = PdfSearchOptions.Default with { AcrossLines = acrossLines };
        Task.Run(() => Run(searched, wanted, options, cancel));
    }

    /// <summary>
    /// Moves by so many matches, round from the last to the first. With no
    /// matches it searches for <paramref name="query"/>.
    /// </summary>
    /// <returns>False when that has been searched for already and is not there.</returns>
    public bool Step(int by, string query)
    {
        if (Hits.Count > 0)
        {
            Show(Index + by);
            return true;
        }
        string wanted = query.Trim();
        // Still searching: the first match will be shown when it comes.
        if (wanted.Length > 0 && wanted == Query) return InProgress;
        Start(wanted);
        return true;
    }

    /// <summary>Goes to a match. Past either end it goes round.</summary>
    public void Show(int index)
    {
        if (Hits.Count == 0) return;
        Index = (index % Hits.Count + Hits.Count) % Hits.Count;
        Shown?.Invoke(Hits[Index]);
        MarksChanged?.Invoke();
        Changed();
    }

    /// <summary>The matches to mark on a page.</summary>
    public IEnumerable<PdfSearchMatch> MarkedOn(int page)
    {
        if (Hits.Count > MarkedLimit) return Current is { } current && current.Match.PageIndex == page ? [current.Match] : [];
        return byPage.TryGetValue(page, out var run) ? Enumerable.Range(run.First, run.Count).Select(index => Hits[index].Match) : [];
    }

    private void Run(PdfDocument searched, string query, PdfSearchOptions options, CancellationToken cancel)
    {
        List<FindHit> news = [];
        int found = 0;
        long lastPost = 0;
        try
        {
            int page = -1;
            string text = "";
            foreach (var match in searched.Search(query, options, cancel))
            {
                if (page != match.PageIndex)
                {
                    page = match.PageIndex;
                    text = searched.Pages[page].Text.Text;
                }
                news.Add(new(found++, match, searched.PageLabels[page], text));
                // The first at once, then bounded batches even on a single tall page.
                if (lastPost == 0 || news.Count == Handful || Stopwatch.GetElapsedTime(lastPost) >= pace) HandOver();
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        HandOver();
        post(() =>
        {
            if (cancel.IsCancellationRequested) return;
            InProgress = false;
            Changed();
        });

        void HandOver()
        {
            if (news.Count == 0) return;
            var some = news;
            news = [];
            post(() =>
            {
                if (!cancel.IsCancellationRequested) Add(some);
            });
            lastPost = Stopwatch.GetTimestamp();
        }
    }

    private void Add(List<FindHit> news)
    {
        bool first = Hits.Count == 0;
        foreach (var hit in news)
        {
            int page = hit.Match.PageIndex;
            byPage[page] = byPage.TryGetValue(page, out var run) ? run with { Count = run.Count + 1 } : (hit.Index, 1);
            Hits.Add(hit);
        }
        if (first && !stays)
        {
            Show(0);
            return;
        }
        MarksChanged?.Invoke();
        Changed();
    }

    private void Changed()
    {
        foreach (string name in (string[])[nameof(Count), nameof(Status), nameof(CanStep)]) PropertyChanged?.Invoke(this, new(name));
    }
}
