namespace AuraWave.Core;

/// <summary>Names a key by where it is on the board, whatever the language setting. The names match <see cref="KeyboardLayout"/>.</summary>
public static class KeyNames
{
    private static readonly string[] Plain =
    [
        "", "Esc", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace", "Tab",
        "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "Enter", "Left Ctrl",
        "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "`", "Left Shift", "\\",
        "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "Right Shift", "", "Left Alt", "Space", "Caps Lock",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10",
    ];

    public static string FromScanCode(uint code, bool extended) => (code, extended) switch
    {
        (87, false) => "F11",
        (88, false) => "F12",
        (29, true) => "Right Ctrl",
        (56, true) => "Right Alt",
        (71, true) => "Home",
        (72, true) => "Up",
        (73, true) => "Page Up",
        (75, true) => "Left",
        (77, true) => "Right",
        (79, true) => "End",
        (80, true) => "Down",
        (81, true) => "Page Down",
        (82, true) => "Insert",
        (83, true) => "Delete",
        (91, true) => "Windows",
        ( > 0, false) when code < Plain.Length && Plain[code] != "" => Plain[code],
        _ => $"Key {code}{(extended ? " extended" : "")}",
    };
}
