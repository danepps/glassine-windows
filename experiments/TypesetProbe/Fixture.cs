using System.Text;

namespace TypesetProbe;

/// <summary>Invented documents. Every name, number and address is made up.</summary>
internal static class Fixture
{
    public const string WrappedHeading =
        "Why the harbour ledger, the tide book and the lamp register disagree about the same night";
    public const string TableHeader = "Ledger entry";
    public const string EndMarker = "End marker zulu quebec.";
    public const string BodyPhrase = "the lamp was lit before the tide turned";
    public const string CodePhrase = "reconcile_ledgers";

    /// <summary>What the renderer's sanitiser and the page's CSP must both stop.</summary>
    public const string RawHostile = """
        <script>document.title = 'OWNED'; var d = document.createElement('div'); d.id = 'owned'; document.documentElement.appendChild(d);</script>
        <img src="data:image/png;base64,AAAA" onerror="document.title = 'OWNED'; var e = document.createElement('div'); e.id = 'owned-onerror'; document.documentElement.appendChild(e);">
        <img src="https://tracker.invalid/raw-pixel.png">
        <iframe src="https://tracker.invalid/frame.html"></iframe>
        <link rel="stylesheet" href="https://tracker.invalid/style.css">
        <meta http-equiv="refresh" content="0;url=https://tracker.invalid/refresh">
        """;

    private static readonly string[] Sentences =
    [
        "The harbour office kept three books, and no two clerks agreed on which one ruled.",
        "On the night in question the lamp was lit before the tide turned, or so the register says.",
        "A second hand has corrected the hour in pencil, without initials and without a reason.",
        "The pilot's own account is shorter and does not mention the lamp at all.",
        "Where the entries conflict, this memo follows the book written closest to the event.",
        "Nothing in the surviving pages explains why the cargo was counted twice.",
        "The simplest reading is that the relief clerk copied the total from the day before.",
        "That reading fails for the last week of the month, when no relief clerk was on duty.",
        "Each correction is therefore listed below with the page on which it first appears.",
    ];

    public static string Prose(int seed, int sentences)
    {
        var text = new StringBuilder();
        for (var i = 0; i < sentences; i++) text.Append(Sentences[(seed * 5 + i * 2) % Sentences.Length]).Append(' ');
        return text.ToString().TrimEnd();
    }

    public static string Memo()
    {
        var m = new StringBuilder();
        var seed = 0;
        void P(int paragraphs, int sentences = 6)
        {
            for (var i = 0; i < paragraphs; i++) m.Append(Prose(seed++, sentences)).Append("\n\n");
        }

        m.Append("# Memo on the harbour ledgers\n\n");
        P(2);
        m.Append("See [the method section](#method), the [published index](https://example.com/harbour/index?part=2#top), "
            + "and the [annex file](annex-b.md). The claim rests on two notes.[^one] [^two]\n\n");
        m.Append("## Background\n\n");
        P(3);
        m.Append("### Sources\n\n");
        P(2);
        m.Append("### Summary\n\n");
        P(1);
        m.Append("## Method\n\n");
        P(2);
        m.Append("- [x] Compare the tide book with the register\n- [ ] Count the cargo again\n- [ ] Ask for the missing volume\n\n");
        m.Append("### Reconciling the books\n\n");
        P(1);
        m.Append("```python\ndef reconcile_ledgers(first, second):\n    \"\"\"Return the entries that differ.\"\"\"\n"
            + "    pairs = zip(first, second)\n    return [(a, b) for a, b in pairs if a != b]\n```\n\n");
        P(1);
        m.Append($"## {WrappedHeading}\n\n");
        P(3);
        m.Append("## The entries\n\n");
        P(1);
        m.Append($"| {TableHeader} | Counted | What the book says |\n|---|---:|---|\n");
        for (var row = 1; row <= 120; row++)
        {
            var note = row % 7 == 0
                ? "A long remark that wraps, so that the row is taller than its neighbours and could be split by a careless page break"
                : "Agrees with the tide book";
            m.Append($"| Row{row:000} | {row * 37 % 991} | {note} fin{row:000} |\n");
        }
        m.Append("\n### Reading the table\n\n");
        P(2);
        m.Append("## Hostile content\n\n");
        P(1);
        m.Append("<script>document.title = 'OWNED'; document.body.id = 'owned';</script>\n\n");
        m.Append("<img src=\"data:image/png;base64,AAAA\" onerror=\"document.title = 'OWNED'\">\n\n");
        m.Append("A [script link](javascript:document.title='OWNED') and a remote picture ![pixel](https://tracker.invalid/pixel.png) "
            + "and a missing one ![missing](pictures/none.png).\n\n");
        m.Append("## Findings\n\n");
        P(2);
        m.Append("### First finding\n\n");
        P(2);
        m.Append("### Summary\n\n");
        P(2);
        m.Append("## Open questions\n\n");
        P(2);
        m.Append("One more note belongs here.[^three]\n\n");
        m.Append("## Conclusion\n\n");
        P(2);
        m.Append($"{EndMarker}\n\n");
        m.Append("[^one]: The first note cites the tide book.\n[^two]: The second note cites the lamp register.\n"
            + "[^three]: The third note says the volume is missing.\n");
        return m.ToString();
    }

    /// <summary>Many short sections of uneven length, so headings keep landing near the foot of a page.</summary>
    public static string HeadingStress()
    {
        var m = new StringBuilder("# Heading stress\n\n");
        for (var i = 1; i <= 160; i++)
        {
            m.Append($"{(i % 3 == 0 ? "###" : "##")} Section number {i}\n\n");
            if (i % 5 == 0) m.Append("```\n" + string.Join("\n", Enumerable.Range(1, 3 + i % 6).Select(l => $"code line {l}")) + "\n```\n\n");
            else m.Append(Prose(i, 1 + i * 7 % 6)).Append("\n\n");
        }
        return m.ToString();
    }

    /// <summary>Numbered paragraphs with a heading every 25, ending in the end marker.</summary>
    public static string Tall(int paragraphs)
    {
        var m = new StringBuilder("# A very tall page\n\n");
        for (var i = 1; i <= paragraphs; i++)
        {
            if (i % 25 == 0) m.Append($"## Milestone {i}\n\n");
            m.Append($"Para{i:00000} {Prose(i, 3)}\n\n");
        }
        return m.Append(EndMarker).Append('\n').ToString();
    }
}
