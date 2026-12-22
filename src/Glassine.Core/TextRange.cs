namespace Glassine.Core;

/// <summary>A run of UTF-16 code units in a page's text, as <c>NSRange</c> is on the Mac.</summary>
public readonly record struct TextRange(int Location, int Length)
{
    /// <summary>The index just past the run.</summary>
    public int End => Location + Length;

    public bool Contains(int index) => index >= Location && index < End;

    /// <summary>The run's characters in <paramref name="text"/>.</summary>
    public string In(string text) => text.Substring(Location, Length);
}
