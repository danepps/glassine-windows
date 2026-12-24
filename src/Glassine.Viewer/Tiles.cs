using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>What a page's image depends on besides the page.</summary>
/// <param name="Scale">Device pixels to the point.</param>
/// <param name="Paper">The dark paper pages are shown on, or null for the page's own colours.</param>
public readonly record struct TileLook(double Scale, DarkPaper? Paper);

/// <summary>One square of one page's image, at column and row from the page's top left.</summary>
public readonly record struct TileKey(int Page, int Column, int Row, TileLook Look);

public readonly record struct PlacedPage(int Page, PixelRect Bounds);

/// <param name="Bounds">
/// Where the whole square goes. It can reach past the page, where the tile is
/// clear, and is not <see cref="TilePlan.TileSize"/> across when a tile drawn at
/// another zoom stands in.
/// </param>
public readonly record struct PlacedTile(TileKey Key, PixelRect Bounds);

/// <summary>What to show in the window now, and what to draw for it.</summary>
/// <param name="Pages">The pages in or near the window.</param>
/// <param name="StandIns">Tiles of an earlier look, to go under <paramref name="Tiles"/> while those are being drawn.</param>
/// <param name="Tiles">The tiles there are.</param>
/// <param name="Missing">Those there are not, most wanted first.</param>
/// <param name="MissingInView">How many of the missing are in the window itself.</param>
/// <param name="BareShare">How much of the pages' area in the window has no tile of any kind, 0 to 1.</param>
public sealed record TilePlan(
    IReadOnlyList<PlacedPage> Pages, IReadOnlyList<PlacedTile> StandIns, IReadOnlyList<PlacedTile> Tiles,
    IReadOnlyList<TileKey> Missing, int MissingInView, double BareShare)
{
    /// <summary>Device pixels along a tile's side. Four bytes a pixel, so one is a megabyte.</summary>
    public const int TileSize = 512;

    public const int TileBytes = 4 * TileSize * TileSize;

    /// <summary>The tiles of a page that an area in the layout's pixels touches.</summary>
    public static IEnumerable<TileKey> Under(PageLayout layout, int page, DarkPaper? paper, PixelRect area) =>
        Covering(layout[page], area.Intersect(layout[page]), TileSize).Select(place => new TileKey(page, place.Column, place.Row, new(layout.Scale, paper)));

    public static TilePlan Empty { get; } = new([], [], [], [], 0, 0);

    /// <param name="window">What is on screen, in the layout's pixels.</param>
    /// <param name="margin">How far above and below the window to draw ahead, in pixels.</param>
    /// <param name="earlier">The last look that was drawn in full, if it was another.</param>
    /// <param name="has">Whether a tile is at hand.</param>
    public static TilePlan Make(PageLayout layout, PixelRect window, double margin, DarkPaper? paper, TileLook? earlier, Func<TileKey, bool> has)
    {
        if (layout.PageCount == 0 || window.IsEmpty) return Empty;
        var look = new TileLook(layout.Scale, paper);
        var near = window.Grow(0, margin);
        List<PlacedPage> pages = [];
        List<PlacedTile> standIns = [], tiles = [];
        List<(TileKey Key, bool InView, double Distance)> missing = [];
        double pageArea = 0, bareArea = 0;

        var (first, end) = layout.PagesBetween(near.Y, near.Bottom);
        for (int page = first; page < end; page++)
        {
            var bounds = layout[page];
            pages.Add(new(page, bounds));
            var inWindow = bounds.Intersect(window);
            pageArea += inWindow.Width * inWindow.Height;

            List<PixelRect> gaps = [];
            foreach (var (column, row) in Covering(bounds, bounds.Intersect(near), TileSize))
            {
                var key = new TileKey(page, column, row, look);
                var place = new PixelRect(bounds.X + column * TileSize, bounds.Y + row * TileSize, TileSize, TileSize);
                if (has(key))
                {
                    tiles.Add(new(key, place));
                    continue;
                }
                var seen = place.Intersect(inWindow);
                missing.Add((key, !seen.IsEmpty, Math.Abs(place.Y + TileSize / 2.0 - (window.Y + window.Height / 2))
                    + Math.Abs(place.X + TileSize / 2.0 - (window.X + window.Width / 2))));
                if (!seen.IsEmpty) gaps.Add(seen);
            }
            if (gaps.Count == 0) continue;

            double covered = 0;
            if (earlier is { } old && old != look)
            {
                // The old tile grid, stretched to the page's size now.
                double side = TileSize * layout.Scale / old.Scale;
                foreach (var (column, row) in Covering(bounds, inWindow, side))
                {
                    var key = new TileKey(page, column, row, old);
                    if (!has(key)) continue;
                    var place = new PixelRect(bounds.X + column * side, bounds.Y + row * side, side, side);
                    standIns.Add(new(key, place));
                    foreach (var gap in gaps)
                    {
                        var both = gap.Intersect(place);
                        covered += both.Width * both.Height;
                    }
                }
            }
            bareArea += Math.Max(0, gaps.Sum(gap => gap.Width * gap.Height) - covered);
        }

        var wanted = missing.OrderBy(tile => tile.InView ? 0 : 1).ThenBy(tile => tile.Distance).Select(tile => tile.Key).ToList();
        return new(pages, standIns, tiles, wanted, missing.Count(tile => tile.InView), pageArea > 0 ? bareArea / pageArea : 0);
    }

    /// <summary>The columns and rows of a page's grid that touch an area, which must lie within the page.</summary>
    private static IEnumerable<(int Column, int Row)> Covering(PixelRect page, PixelRect area, double side)
    {
        if (area.IsEmpty) yield break;
        int left = (int)Math.Floor((area.X - page.X) / side), right = (int)Math.Ceiling((area.Right - page.X) / side);
        int top = (int)Math.Floor((area.Y - page.Y) / side), bottom = (int)Math.Ceiling((area.Bottom - page.Y) / side);
        for (int row = top; row < bottom; row++)
            for (int column = left; column < right; column++)
                yield return (column, row);
    }
}
