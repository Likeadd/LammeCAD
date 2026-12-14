using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LammeCAD.Application.Commands;

/// <summary>
/// Pas d'une suite de commandes enregistrée : identifiant et paramètre simple (texte, oui/non ou nombre ; au plus un des trois).
/// Une commande lancée avec un paramètre d'un autre type est enregistrée sans paramètre (<see cref="Interactive"/>) : à la relecture,
/// elle ouvre son formulaire comme depuis le menu.
/// </summary>
public sealed record CommandStep
{
    public required string Id { get; init; }
    public string? Text { get; init; }
    public bool? Flag { get; init; }
    public double? Number { get; init; }
    /// <summary><see cref="Number"/> est un entier (rejoué en <see cref="int"/>, comme à l'enregistrement).</summary>
    public bool Integer { get; init; }
    public bool Interactive { get; init; }

    /// <summary>Paramètre passé à <see cref="CommandRegistry.Execute"/>.</summary>
    [JsonIgnore]
    public object? Parameter => Text != null ? Text : Flag is { } f ? f : Number is { } n ? (Integer ? (object)(int)n : n) : null;
}

/// <summary>Suite de commandes enregistrée (<c>lammecad-commands/1</c>), rejouable par <c>macro.run</c>. Fichier non fiable à la lecture.</summary>
public sealed record CommandScript
{
    public const string FormatName = "lammecad-commands/1";
    public const int MaxSteps = 1000, MaxText = 2000, MaxInput = 1024 * 1024;

    /// <summary>Commandes jamais enregistrées ni rejouées : l'enregistrement lui-même et la relecture (pas de récursion).</summary>
    public static readonly IReadOnlySet<string> Excluded = new HashSet<string>(StringComparer.Ordinal) { "macro.record", "macro.run" };

    [JsonRequired]
    public string Format { get; init; } = FormatName;
    public string Name { get; init; } = "";
    public IReadOnlyList<CommandStep> Steps { get; init; } = Array.Empty<CommandStep>();

    /// <summary>Pas correspondant à une exécution : paramètre simple gardé, autre paramètre → pas interactif ; nul si la commande est exclue.</summary>
    public static CommandStep? StepOf(string id, object? parameter)
    {
        if (Excluded.Contains(id)) return null;
        return parameter switch
        {
            null => new CommandStep { Id = id },
            string t when t.Length <= MaxText => new CommandStep { Id = id, Text = t },
            bool b => new CommandStep { Id = id, Flag = b },
            int i => new CommandStep { Id = id, Number = i, Integer = true },
            double d when double.IsFinite(d) => new CommandStep { Id = id, Number = d },
            _ => new CommandStep { Id = id, Interactive = true },
        };
    }

    /// <summary>Motif du refus, ou nul. <paramref name="known"/> : la commande existe dans le registre de cette version.</summary>
    public string? Error(Func<string, bool> known)
    {
        if (Format != FormatName) return $"format inconnu : {Format}";
        if (Name == null || Name.Length > 200 || Name.Any(char.IsControl)) return "nom invalide";
        if (Steps == null || Steps.Count == 0) return "aucune commande";
        if (Steps.Count > MaxSteps) return $"plus de {MaxSteps} commandes";
        for (int i = 0; i < Steps.Count; i++)
        {
            var s = Steps[i];
            var where = (i + 1).ToString(CultureInfo.InvariantCulture);
            if (s == null || string.IsNullOrEmpty(s.Id)) return $"commande {where} : identifiant vide";
            if (Excluded.Contains(s.Id)) return $"commande {where} : {s.Id} ne peut pas être rejouée";
            if (!known(s.Id)) return $"commande {where} : {s.Id} inconnue de cette version";
            int set = (s.Text != null ? 1 : 0) + (s.Flag != null ? 1 : 0) + (s.Number != null ? 1 : 0);
            if (set > 1 || (s.Interactive && set > 0)) return $"commande {where} : plusieurs paramètres";
            if (s.Text is { Length: > MaxText }) return $"commande {where} : texte trop long";
            if (s.Text != null && s.Text.Any(char.IsControl)) return $"commande {where} : caractère de contrôle";
            if (s.Number is { } n && !double.IsFinite(n)) return $"commande {where} : nombre invalide";
            if (s.Integer && (s.Number is not { } k || k != Math.Floor(k) || k is < int.MinValue or > int.MaxValue)) return $"commande {where} : entier invalide";
        }
        return null;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
    };

    public static string Write(CommandScript s) => JsonSerializer.Serialize(s, Json);

    /// <summary>Lecture d'un texte non fiable ; refus → <see cref="FormatException"/>.</summary>
    public static CommandScript Parse(string text, Func<string, bool> known)
    {
        if (text == null || text.Length > MaxInput) throw new FormatException("fichier trop volumineux");
        CommandScript? s;
        try { s = JsonSerializer.Deserialize<CommandScript>(text, Json); }
        catch (JsonException ex) { throw new FormatException(ex.Message, ex); }
        if (s == null) throw new FormatException("contenu vide");
        return s.Error(known) is { } e ? throw new FormatException(e) : s;
    }
}

/// <summary>Enregistreur : suit les commandes de premier niveau du registre entre <see cref="Start"/> et <see cref="Stop"/>.</summary>
public sealed class CommandRecorder
{
    private readonly CommandRegistry _registry;
    private List<CommandStep>? _steps;

    public CommandRecorder(CommandRegistry registry)
    {
        _registry = registry;
        _registry.TopLevelRan += OnRan;
    }

    public bool IsRecording => _steps != null;
    public int Count => _steps?.Count ?? 0;

    public void Start() => _steps = new List<CommandStep>();

    /// <summary>Fin de l'enregistrement : suite obtenue (éventuellement vide).</summary>
    public CommandScript Stop(string name)
    {
        var steps = _steps ?? new List<CommandStep>();
        _steps = null;
        return new CommandScript { Name = name, Steps = steps };
    }

    private void OnRan(string id, object? parameter)
    {
        if (_steps == null || _steps.Count >= CommandScript.MaxSteps) return;
        if (CommandScript.StepOf(id, parameter) is { } step) _steps.Add(step);
    }
}
