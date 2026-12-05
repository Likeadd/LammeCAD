namespace LammeCAD.Application.Commands;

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

    /// <summary>
    /// Forme AFFICHÉE d'un raccourci (menus, infobulles, listes) : noms de touches lisibles dans la langue de l'interface. La forme canonique reste
    /// la seule enregistrée et analysée.
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(shortcut))]
    public static string? Display(string? shortcut)
    {
        if (string.IsNullOrEmpty(shortcut)) return shortcut;
        bool fr = Localization.Text.Current.TwoLetterISOLanguageName == "fr";
        return string.Join('+', shortcut.Split('+').Select(k => k switch
        {
            "Shift" => fr ? "Maj" : k,
            "Escape" => fr ? "Échap" : "Esc",
            "Delete" => fr ? "Suppr" : "Del",
            "Enter" => fr ? "Entrée" : k,
            "Space" => fr ? "Espace" : k,
            "Back" => fr ? "Retour arrière" : "Backspace",
            "Insert" => fr ? "Inser" : k,
            "Home" => fr ? "Début" : k,
            "End" => fr ? "Fin" : k,
            "PageUp" => fr ? "Pg préc" : "Page Up",
            "PageDown" => fr ? "Pg suiv" : "Page Down",
            "Up" => fr ? "Haut" : k,
            "Down" => fr ? "Bas" : k,
            "Left" => fr ? "Gauche" : k,
            "Right" => fr ? "Droite" : k,
            "Add" or "OemPlus" => "+",
            "Subtract" or "OemMinus" => "−",
            "Multiply" => "*",
            "Divide" => "/",
            "OemComma" => ",",
            "OemPeriod" => ".",
            _ => k,
        }));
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

    /// <summary>
    /// Raccourcis universels protégés et leur commande d'origine (revue P19 I4) : un import ne peut ni les donner à une autre commande ni les retirer à la leur ;
    /// l'éditeur ne le fait qu'après confirmation explicite.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Protected = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ctrl+C"] = "edit.copy", ["Ctrl+V"] = "edit.paste", ["Ctrl+X"] = "edit.cut", ["Ctrl+Z"] = "edit.undo", ["Ctrl+Y"] = "edit.redo",
        ["Ctrl+S"] = "file.save", ["Ctrl+A"] = "edit.select.all", ["Escape"] = "draw.select", ["Alt+F4"] = "file.exit",
    };

    /// <summary>
    /// Vrai si donner <paramref name="canonical"/> (nul ou vide : retrait) à <paramref name="commandId"/> touche un raccourci protégé : il appartient à une autre
    /// commande, ou la commande perdrait le raccourci protégé qu'elle porte actuellement (<paramref name="current"/>, forme canonique ou nul).
    /// </summary>
    public static bool TouchesProtected(string commandId, string? canonical, string? current)
    {
        if (!string.IsNullOrEmpty(canonical) && Protected.TryGetValue(canonical, out var owner) && owner != commandId) return true;
        return current != null && current != canonical && Protected.TryGetValue(current, out var mine) && mine == commandId;
    }

    /// <summary>Touches d'outil (rotation, miroir pendant la pose) et la commande qui les porte par défaut : affecter la touche ailleurs est un conflit avec cette commande.</summary>
    public static readonly IReadOnlyDictionary<string, string> ToolKeys = new Dictionary<string, string>(StringComparer.Ordinal) { ["R"] = "edit.rotate", ["M"] = "edit.mirror" };

    /// <summary>Motif d'un refus de touche réservée, ou nul : Alt+F4 (système) ; Échap (annule l'outil, réservé à l'outil de sélection).</summary>
    public static string? ReservedReason(string canonical, string commandId) => canonical switch
    {
        "Alt+F4" when commandId != "file.exit" => "system",
        "Escape" when commandId != "draw.select" => "escape",
        _ => null,
    };
}
