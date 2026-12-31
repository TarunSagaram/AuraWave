namespace AuraWave.Core;

/// <summary>Which of the keyboard's numbered lights sits under which key, as found in the guided test. Lights without a key stay dark.</summary>
public sealed class KeyboardMap
{
    private readonly int[] _keyOfSlot = new int[KreoPacket.Slots];

    private KeyboardMap(IReadOnlyDictionary<int, string> found, IReadOnlyCollection<int> notKeys)
    {
        Array.Fill(_keyOfSlot, -1);
        var keys = KeyboardLayout.Compact75.Keys;
        foreach (var (slot, name) in found) Set(slot, name);
        // If the walk was cut short, the rest uses the starting map, as long as nothing found speaks against it.
        foreach (var (name, slot) in KeyboardTest.ExpectedSlots)
            if (!found.Values.Contains(name) && !found.ContainsKey(slot) && !notKeys.Contains(slot)) Set(slot, name);
        Missing = keys.Where((_, i) => !_keyOfSlot.Contains(i)).Select(k => k.Name).ToArray();

        void Set(int slot, string name)
        {
            for (int i = 0; i < keys.Count; i++) if (keys[i].Name == name && slot is >= 0 and < KreoPacket.Slots) _keyOfSlot[slot] = i;
        }
    }

    /// <summary>The key above each light, or -1.</summary>
    public IReadOnlyList<int> KeyOfSlot => _keyOfSlot;

    /// <summary>Keys without a known light.</summary>
    public IReadOnlyList<string> Missing { get; }

    /// <summary>The map from a test that went well, or null.</summary>
    public static KeyboardMap? From(KeyboardTestResult? result) => result is { Passed: true } ? new(result.Keys, [.. result.NotLit, .. result.NotKeys]) : null;
}
