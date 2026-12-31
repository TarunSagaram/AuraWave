namespace AuraWave.Core;

/// <summary>Undo and redo. Changes with the same key in quick succession, such as one slider drag, count as one step.</summary>
public sealed class EditHistory<T>(T start, TimeProvider? time = null)
{
    private const int MaxSteps = 200;
    private static readonly TimeSpan SameStep = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<T> _undo = [];
    private readonly Stack<T> _redo = new();
    private string? _lastKey;
    private long _lastAt;

    public T Current { get; private set; } = start;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Change(T next, string? key = null)
    {
        if (EqualityComparer<T>.Default.Equals(next, Current)) return;
        bool same = key is not null && key == _lastKey && _undo.Count > 0 && _time.GetElapsedTime(_lastAt) < SameStep;
        if (!same) _undo.Add(Current);
        if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
        _redo.Clear();
        (Current, _lastKey, _lastAt) = (next, key, _time.GetTimestamp());
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        _redo.Push(Current);
        Current = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _lastKey = null;
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var next)) return false;
        _undo.Add(Current);
        (Current, _lastKey) = (next, null);
        return true;
    }
}
