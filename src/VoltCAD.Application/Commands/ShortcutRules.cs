namespace VoltCAD.Application.Commands;

/// <summary>
/// Règles de forme des raccourcis clavier (« Ctrl+Shift+S », « W », « F7 ») : noms de touches acceptés, forme canonique (celle de <c>Gestures.From</c> :
/// Ctrl, Alt, Shift puis la touche), touches réservées, notion de « touche nue » (sans Ctrl ni Alt : jamais déclenchée pendant une saisie de texte).
/// </summary>
public static class ShortcutRules
{
    private static readonly string[] Named =
    {
        "Enter", "Escape", "Space", "Tab", "Back", "Delete", "Insert", "Home", "End", "PageUp", "PageDown", "Up", "Down", "Left", "Right",
        "Add", "Subtract", "Multiply", "Divide", "Decimal",
        "OemComma", "OemPeriod", "OemMinus", "OemPlus", "OemQuestion", "OemTilde", "OemOpenBrackets", "OemCloseBrackets", "OemPipe", "OemQuotes", "OemSemicolon", "OemBackslash",
        "Oem1", "Oem2", "Oem3", "Oem4", "Oem5", "Oem6", "Oem7", "Oem8",
    };

    private static readonly Dictionary<string, string> Keys = BuildKeys();

    private static Dictionary<string, string> BuildKeys()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (char c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c.ToString();
        for (int i = 0; i <= 9; i++) { d[i.ToString()] = i.ToString(); d["Num" + i] = "Num" + i; }
        for (int i = 1; i <= 24; i++) d["F" + i] = "F" + i;
        foreach (var n in Named) d[n] = n;
        d["Return"] = "Enter"; d["Next"] = "PageDown"; d["Prior"] = "PageUp"; d["Esc"] = "Escape"; d["Backspace"] = "Back"; d["Del"] = "Delete";
        return d;
    }

    /// <summary>Longueur maximale d'une saisie de raccourci (au-delà : refus sans analyse).</summary>
    public const int MaxLength = 40;

    /// <summary>Forme canonique d'un raccourci valide (casse libre, modificateurs dans n'importe quel ordre) ; faux si vide, inconnu ou sans touche.</summary>
    public static bool TryParse(string? text, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Any(p => p.Length == 0)) return false;
        if (!Keys.TryGetValue(parts[^1], out var key)) return false;
        bool ctrl = false, alt = false, shift = false;
        foreach (var m in parts[..^1])
        {
            switch (m.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                default: return false;
            }
        }
        canonical = string.Join('+', new[] { ctrl ? "Ctrl" : null, alt ? "Alt" : null, shift ? "Shift" : null, key }.Where(s => s != null)!);
        return true;
    }

    /// <summary>Touche « nue » : ni Ctrl ni Alt, et une touche de saisie (lettre, chiffre, ponctuation, espace). Elle est ignorée quand le focus est dans un champ de texte ou une liste.</summary>
    public static bool IsBare(string? shortcut)
    {
        if (!TryParse(shortcut, out var c)) return false;
        var parts = c.Split('+');
        if (parts.Contains("Ctrl") || parts.Contains("Alt")) return false;
        var key = parts[^1];
        return key.Length == 1 || key == "Space" || key.StartsWith("Oem", StringComparison.Ordinal) || key.StartsWith("Num", StringComparison.Ordinal);
    }

    /// <summary>Motif d'un refus de touche réservée, ou nul : Alt+F4 (système) ; Échap (annule l'outil, réservé à l'outil de sélection).</summary>
    public static string? ReservedReason(string canonical, string commandId) => canonical switch
    {
        "Alt+F4" when commandId != "file.exit" => "system",
        "Escape" when commandId != "draw.select" => "escape",
        _ => null,
    };
}
