using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace LocDex;

// Chord text -> Windows virtual-key codes. Modifiers first, then exactly one key.
// Text-only mapping: no input injection and no dependencies beyond WPF's Key enum.
internal static class ComputerKeys
{
    // Modifier token -> its virtual-key code. Accepts both bare and XKB-style names.
    static readonly Dictionary<string, ushort> Modifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Ctrl", 0x11 }, { "Control_L", 0x11 }, { "Control", 0x11 },
        { "Shift", 0x10 }, { "Shift_L", 0x10 },
        { "Alt", 0x12 }, { "Alt_L", 0x12 },
    };

    // Rejected outright: Windows/OS keys and chords used to switch OS desktops.
    static readonly HashSet<string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "Win", "Windows", "Windows_L", "Windows_R", "Meta", "Super_L", "Super_R",
        "Cmd", "Command", "Launch", "AltGr", "Alt_R", "Hyper", "Compose",
    };

    internal static ushort[] Parse(string chord)
    {
        if (chord is null) throw new ArgumentException("Chord is required.", nameof(chord));

        string[] parts = chord.Split('+');
        if (parts.Length == 0) throw new ArgumentException("Chord is empty.", nameof(chord));

        List<ushort> result = new(parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i].Trim();
            if (token.Length == 0) throw new ArgumentException("Chord token is empty: '" + chord + "'.", nameof(chord));
            if (Forbidden.Contains(token)) throw new ArgumentException("Chord key is not allowed: '" + token + "'.", nameof(chord));

            bool isKey = i == parts.Length - 1;
            if (!isKey)
            {
                if (char.IsAsciiDigit(token[0])) throw new ArgumentException("Numeric enum values are not accepted: '" + token + "'.", nameof(chord));
                if (!Modifiers.TryGetValue(token, out ushort modVk)) throw new ArgumentException("Unknown modifier: '" + token + "'.", nameof(chord));
                if (result.Contains(modVk)) throw new ArgumentException("Duplicate modifier: '" + token + "'.", nameof(chord));
                result.Add(modVk);
                continue;
            }

            if (Modifiers.ContainsKey(token)) throw new ArgumentException("Chord must end with a key, not a modifier.", nameof(chord));
            if (!TryKey(token, out ushort keyVk)) throw new ArgumentException("Unknown key: '" + token + "'.", nameof(chord));
            if(keyVk==27 || result.Contains(0x12) && keyVk is 9 or 0x73 or 0x20 ||
               result.Contains(0x11) && result.Contains(0x12))
                throw new ArgumentException("Reserved desktop shortcut.");
            result.Add(keyVk);
        }
        return result.ToArray();
    }

    static bool TryKey(string token, out ushort vk)
    {
        vk = 0;
        string up = token.ToUpperInvariant();
        if (up.Length == 0 || char.IsDigit(up[0]) && up.Length != 1) return false; // no numeric enum injection
        Key key;
        if (up.Length == 1 && up[0] >= 'A' && up[0] <= 'Z') key = Key.A + (up[0] - 'A');
        else if (up.Length == 1 && up[0] >= '0' && up[0] <= '9') key = Key.D0 + (up[0] - '0');
        else if (up.Length >= 2 && up[0] == 'F' && int.TryParse(up.Substring(1), out int fn) && fn >= 1 && fn <= 12) key = Key.F1 + (fn - 1);
        else if (!TryName(up, out key)) return false;
        vk = (ushort)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    // Names are stored without underscores so XKB-style text (Page_Up) and WPF-style text (PageUp) both resolve.
    static bool TryName(string up, out Key key)
    {
        if (Names.TryGetValue(up, out key)) return true;
        if (up.IndexOf('_') >= 0 || up.IndexOf('-') >= 0)
        {
            string bare = up.Replace("_", "").Replace("-", "");
            if (bare.Length != up.Length && Names.TryGetValue(bare, out key)) return true;
        }
        key = Key.None;
        return false;
    }

    static readonly Dictionary<string, Key> Names = new(StringComparer.Ordinal)
    {
        // Enter / Tab / Escape / Space
        { "ENTER", Key.Return }, { "RETURN", Key.Return },
        { "TAB", Key.Tab }, { "ESCAPE", Key.Escape }, { "ESC", Key.Escape },
        { "SPACE", Key.Space },
        // Navigation
        { "LEFT", Key.Left }, { "RIGHT", Key.Right }, { "UP", Key.Up }, { "DOWN", Key.Down },
        { "HOME", Key.Home }, { "END", Key.End },
        { "PAGEUP", Key.PageUp }, { "PAGEDOWN", Key.PageDown },
        { "PRIOR", Key.PageUp }, { "NEXT", Key.PageDown },
        { "INSERT", Key.Insert }, { "INS", Key.Insert }, { "DELETE", Key.Delete }, { "DEL", Key.Delete },
        { "BACK", Key.Back }, { "BACKSPACE", Key.Back }, { "SEPARATOR", Key.Separator },
        { "PERIOD", Key.OemPeriod }, { "COMMA", Key.OemComma },
        // Punctuation
        { ",", Key.OemComma }, { ".", Key.OemPeriod },
        { "-", Key.OemMinus }, { "+", Key.OemPlus },
        { "[", Key.OemOpenBrackets }, { "]", Key.OemCloseBrackets },
        { "'", Key.OemQuotes }, { ";", Key.OemSemicolon },
        { "\\", Key.OemBackslash }, { "/", Key.OemQuestion },
        { "`", Key.OemTilde }, { "|", Key.OemPipe },
        { "OEMCOMMA", Key.OemComma }, { "OEMPERIOD", Key.OemPeriod },
        { "OEMMINUS", Key.OemMinus }, { "OEMPLUS", Key.OemPlus },
        { "OEMOPENBRACKETS", Key.OemOpenBrackets }, { "OEMCLOSEBRACKETS", Key.OemCloseBrackets },
        { "OEMQUOTES", Key.OemQuotes }, { "OEMSEMICOLON", Key.OemSemicolon },
        { "OEMBACKSLASH", Key.OemBackslash }, { "OEMQUESTION", Key.OemQuestion },
        { "OEMTILDE", Key.OemTilde }, { "OEMPIPE", Key.OemPipe },
        { "OEM1", Key.Oem1 }, { "OEM2", Key.Oem2 }, { "OEM3", Key.Oem3 },
        { "OEM4", Key.Oem4 }, { "OEM5", Key.Oem5 }, { "OEM6", Key.Oem6 }, { "OEM7", Key.Oem7 },
    };
}
