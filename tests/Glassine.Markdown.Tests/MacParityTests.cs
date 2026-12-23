using System.Security.Cryptography;
using System.Text;

namespace Glassine.Markdown.Tests;

/// <summary>
/// The library must write the Mac's HTML, byte for byte. The text and digests
/// are those of <c>MarkdownBodyParityTests.swift</c> in <c>external/glassine</c>,
/// recorded on macOS; change them only with that file.
/// </summary>
public class MacParityTests
{
    private const string Text = """
        ---
        title: Harbour survey
        tags: [tides, "quoted"]
        ---

        # Harbour survey

        A paragraph with *emphasis*, **strong text**, ~~struck text~~, `inline <code>`,
        "smart quotes", an en--dash, an em---dash and an ellipsis...  
        A hard break, then café, 潮汐表 and 🌊.

        ## Findings

        | Station | Depth (m) | Note |
        | :--- | ---: | :---: |
        | North | 12.5 | *calm* |
        | South \| East | 7 | see https://example.com/south?a=1&b=2 |

        - [x] Chart the channel
        - [ ] Mark the shoal
          1. Nested item
          2. Another, with [a link](https://example.org/a_(b) "A title")

        ## Findings

        ### See https://example.com/a--b for *more*[^depth]

        ```swift
        let depth = "12 < 13 && true"
        ```

        > A quotation with a [fragment link](#findings-1), a [relative link](notes/tide.md)
        > and a bare address: https://example.com/tides/~user, then text.[^depth]

        <div class="note" onclick="alert(1)">Raw <b>HTML</b> &amp; an entity</div>

        <script>alert("no")</script>

        <iframe src="https://example.com/frame"></iframe>

        Inline <meta http-equiv="refresh" content="0"> and <a href="glassine-outline://9">forged</a>.

        ![Dot](data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7)
        ![Remote](https://example.com/remote.png)

        [Script link](javascript:alert(1))

        ---

        [^depth]: Measured at *low* water, per https://example.com/datum.

            A second paragraph in the note.
        """;

    [Theory]
    [InlineData(MarkdownOutput.Reader, "7626fa65fbbf453b32e8cc9e710f9b455857f0ca54b054c9e71815708cda2b51")]
    [InlineData(MarkdownOutput.Preview, "c66537c5218665fef9f51b565e9216ae40b8c0a71751082d83b0669d4c7e3a0a")]
    public void WritesTheMacsHtml(MarkdownOutput output, string digest)
    {
        // CRLF, as in the Swift test, however this file was checked out.
        var page = MarkdownRenderer.Render(Text.ReplaceLineEndings("\r\n"), new MarkdownOptions { Output = output }).Html;

        // The digests are of the body alone.
        const string start = "</head><body>\n", end = "\n</body></html>";
        Assert.EndsWith(end, page);
        var body = page[(page.IndexOf(start, StringComparison.Ordinal) + start.Length)..^end.Length];
        var actual = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        Assert.True(digest == actual, $"{output} differs from the Mac's: {body}");
    }
}
