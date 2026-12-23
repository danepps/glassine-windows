namespace Glassine.Viewer;

/// <summary>What has been done to a document, to be undone and done again.</summary>
public sealed class EditHistory
{
    private sealed record Step(string Name, Action Undo, Action Redo, long Before, long After);

    private readonly Stack<Step> done = new(), undone = new();
    private long newest;

    /// <summary>
    /// A number for how the document is now. Undoing brings back the number it
    /// had, so that a document is as it was saved whenever the number is.
    /// </summary>
    public long State { get; private set; }

    /// <summary>What would be undone, as the menu names it; null when there is nothing.</summary>
    public string? UndoName => done.TryPeek(out var step) ? step.Name : null;

    public string? RedoName => undone.TryPeek(out var step) ? step.Name : null;

    /// <summary>Records what has just been done.</summary>
    public void Did(string name, Action undo, Action redo)
    {
        undone.Clear();
        done.Push(new(name, undo, redo, State, ++newest));
        State = newest;
    }

    /// <returns>False when there was nothing to undo.</returns>
    public bool Undo()
    {
        if (!done.TryPeek(out var step)) return false;
        step.Undo(); // if this fails the step stays where it is
        undone.Push(done.Pop());
        State = step.Before;
        return true;
    }

    /// <inheritdoc cref="Undo"/>
    public bool Redo()
    {
        if (!undone.TryPeek(out var step)) return false;
        step.Redo();
        done.Push(undone.Pop());
        State = step.After;
        return true;
    }
}
