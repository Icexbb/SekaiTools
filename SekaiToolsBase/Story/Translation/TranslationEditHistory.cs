namespace SekaiToolsBase.Story.Translation;

public sealed class TranslationEditHistory<T> where T : notnull
{
    public readonly record struct Change(int Index, T Before, T After);

    private readonly Stack<Change[]> _redo = [];
    private readonly List<Change[]> _undo = [];
    private T[] _current = [];
    private long _lastTypingTime;
    private bool _mergeTyping;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Reset(T[] values)
    {
        BreakGroup();
        _undo.Clear();
        _redo.Clear();
        _current = values;
    }

    public void BreakGroup() => _mergeTyping = false;

    public bool Record(T[] next, bool typing, long timestamp)
    {
        var changes = next.Select((value, index) => new Change(index, _current[index], value))
            .Where(HasChanged).ToArray();
        if (changes.Length == 0)
            return false;

        if (typing && _mergeTyping && timestamp - _lastTypingTime < 1500)
        {
            var merged = _undo[^1].ToDictionary(change => change.Index);
            foreach (var change in changes)
                merged[change.Index] = merged.TryGetValue(change.Index, out var previous)
                    ? new Change(change.Index, previous.Before, change.After)
                    : change;

            var netChanges = merged.Values.Where(HasChanged).ToArray();
            if (netChanges.Length == 0)
                _undo.RemoveAt(_undo.Count - 1);
            else
                _undo[^1] = netChanges;
            _mergeTyping = netChanges.Length > 0;
        }
        else
        {
            _undo.Add(changes);
            _mergeTyping = typing;
        }

        if (_undo.Count > 500) _undo.RemoveAt(0);
        _lastTypingTime = timestamp;
        _redo.Clear();
        _current = next;
        return true;
    }

    public bool Undo(Func<Change[], T[]> apply)
    {
        BreakGroup();
        if (!CanUndo) return false;

        var changes = _undo[^1];
        _current = apply(changes);
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Push(changes);
        return true;
    }

    public bool Redo(Func<Change[], T[]> apply)
    {
        BreakGroup();
        if (!CanRedo) return false;

        var changes = _redo.Peek();
        _current = apply(changes);
        _redo.Pop();
        _undo.Add(changes);
        return true;
    }

    private static bool HasChanged(Change change) =>
        !EqualityComparer<T>.Default.Equals(change.Before, change.After);
}
