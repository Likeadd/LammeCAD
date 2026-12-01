namespace LammeCAD.Cli;

/// <summary>Usage invalide (option inconnue, argument manquant, combinaison interdite) : code de sortie 2.</summary>
internal sealed class UsageException : Exception
{
    public UsageException(string message) : base(message) { }
}

/// <summary>Sortie anticipée avec un code et un message pour stderr.</summary>
internal sealed class CliExit : Exception
{
    public CliExit(int code, string message, Exception? inner = null) : base(message, inner) => Code = code;

    public int Code { get; }
}

/// <summary>Options d'une commande : options à valeur et drapeaux autorisés.</summary>
internal sealed record CommandSpec(string Name, IReadOnlySet<string> ValueOptions, IReadOnlySet<string> Flags);

/// <summary>Arguments analysés à la main (aucune dépendance) : <c>--option valeur</c>, <c>--option=valeur</c>, drapeaux, positionnels.</summary>
internal sealed class CliArguments
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public List<string> Positional { get; } = new();

    public bool Has(string flag) => _flags.Contains(flag);

    public string? Value(string name) => _values.GetValueOrDefault(name);

    public bool HasValue(string name) => _values.ContainsKey(name);

    public static CliArguments Parse(IReadOnlyList<string> args, CommandSpec spec)
    {
        var a = new CliArguments();
        for (int i = 0; i < args.Count; i++)
        {
            var t = args[i];
            if (t == "--") { a.Positional.AddRange(args.Skip(i + 1)); break; }
            if (!t.StartsWith('-') || t == "-") { a.Positional.Add(t); continue; }
            if (!t.StartsWith("--", StringComparison.Ordinal)) throw new UsageException($"option inconnue : {Show(t)}");
            string name = t, value = "";
            bool inline = false;
            int eq = t.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0) { name = t[..eq]; value = t[(eq + 1)..]; inline = true; }
            if (spec.Flags.Contains(name))
            {
                if (inline) throw new UsageException($"l'option {name} n'accepte pas de valeur");
                if (!a._flags.Add(name)) throw new UsageException($"option répétée : {name}");
            }
            else if (spec.ValueOptions.Contains(name))
            {
                if (!inline)
                {
                    if (i + 1 >= args.Count || (args[i + 1].StartsWith("--", StringComparison.Ordinal))) throw new UsageException($"l'option {name} attend une valeur");
                    value = args[++i];
                }
                if (value.Length == 0) throw new UsageException($"l'option {name} attend une valeur non vide");
                if (!a._values.TryAdd(name, value)) throw new UsageException($"option répétée : {name}");
            }
            else throw new UsageException($"option inconnue : {Show(name)}");
        }
        return a;
    }

    private static string Show(string s) => CliText.Clean(s.Length > 60 ? s[..60] + "…" : s);

    /// <summary>Valeur d'une option à choix fermé ; valeur hors liste : usage invalide.</summary>
    public string Choice(string name, string fallback, params string[] allowed)
    {
        var v = Value(name);
        if (v == null) return fallback;
        return allowed.Contains(v, StringComparer.Ordinal) ? v : throw new UsageException($"valeur invalide pour {name} : « {Show(v)} » ({string.Join(", ", allowed)})");
    }
}
