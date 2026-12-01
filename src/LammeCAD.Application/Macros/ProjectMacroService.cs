using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Macros;

namespace LammeCAD.Application.Macros;

/// <summary>
/// Macros embarquées dans le projet (P23, source « Projet ») : chaque macro est une entité <see cref="ProjectMacro"/> (octets de l'enveloppe
/// <c>lammecad.macro</c>), validée à l'écriture comme au chargement par <see cref="ProjectDocument"/>. Toute écriture est une transaction annulable.
/// Les occurrences posées depuis l'interface sont liées (<see cref="MacroOccurrence"/>) : <see cref="MacroOccurrenceService"/> les met à jour.
/// </summary>
public sealed class ProjectMacroService
{
    private readonly ProjectDocument _doc;

    public ProjectMacroService(ProjectDocument doc) { _doc = doc ?? throw new ArgumentNullException(nameof(doc)); }

    private IEnumerable<ProjectMacro> All => _doc.Entities.OfType<ProjectMacro>();

    private ProjectMacro? Find(string name) => All.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>En-têtes des macros du projet (illisibles omises), triés par nom.</summary>
    public IReadOnlyList<MacroHeader> List() =>
        All.Select(m => MacroCodec.TryDecode(m.Data)).Where(r => r.IsOk).Select(r => r.Value!.Header)
            .OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool Contains(string name) => Find(name) != null;

    /// <summary>Macro du projet de ce nom, ou motif du refus.</summary>
    public Result<Macro, string> Load(string name)
    {
        var e = Find(name);
        return e == null ? Result<Macro, string>.Fail(Text.Format("p23.macro.unknown", name)) : MacroCodec.TryDecode(e.Data);
    }

    /// <summary>Embarque la macro (remplace celle de même nom si <paramref name="overwrite"/>) en une transaction ; renvoie le motif du refus, ou nul.</summary>
    public string? Save(Macro macro, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(macro);
        if (_doc.InTransaction) return Text.Get("p23.macro.busy");
        var bytes = MacroCodec.Encode(macro);
        if (bytes.Length > ProjectDocument.MaxProjectMacroBytes) return Text.Format("p23.macro.toolarge", ProjectDocument.MaxProjectMacroBytes / 1024);
        var existing = Find(macro.Header.Name);
        if (existing != null && !overwrite) return Text.Format("p23.macro.exists", macro.Header.Name);
        try
        {
            using var tx = _doc.Begin(Text.Format("p23.tx.macro.save", macro.Header.Name));
            if (existing != null) tx.Update(existing with { Name = macro.Header.Name, Data = bytes });
            else tx.Add(new ProjectMacro { Id = EntityId.New(), Name = macro.Header.Name, Data = bytes });
            tx.Commit();
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return ex.Message; }
    }

    /// <summary>
    /// Remplace le contenu et l'en-tête de la macro du projet <paramref name="name"/> par <paramref name="macro"/> SANS la supprimer (même entité, même
    /// identifiant, une transaction annulable). Un nom d'en-tête différent la renomme : refusé s'il est déjà pris ; les occurrences liées suivent le
    /// nouveau nom, et celles dont la version posée est encore la version courante restent « à jour » (le nom n'entre pas dans l'empreinte).
    /// Renvoie le motif du refus, ou nul.
    /// </summary>
    public string? Replace(string name, Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var existing = Find(name);
        if (existing == null) return Text.Format("p23.macro.unknown", name);
        if (_doc.InTransaction) return Text.Get("p23.macro.busy");
        var newName = macro.Header.Name;
        if (!string.Equals(newName, name, StringComparison.OrdinalIgnoreCase) && Find(newName) != null) return Text.Format("p23.macro.exists", newName);
        if (MacroRules.ValidateHeader(macro.Header) is { } bad) return Text.Format("p20.header.invalid", bad);
        var bytes = MacroCodec.Encode(macro);
        if (bytes.Length > ProjectDocument.MaxProjectMacroBytes) return Text.Format("p23.macro.toolarge", ProjectDocument.MaxProjectMacroBytes / 1024);
        try
        {
            using var tx = _doc.Begin(Text.Format("p24.tx.macro.replace", name));
            tx.Update(existing with { Name = newName, Data = bytes });
            foreach (var o in _doc.All<MacroOccurrence>().Where(o => string.Equals(o.Macro, name, StringComparison.OrdinalIgnoreCase)).ToList())
                if (!string.Equals(o.Macro, newName, StringComparison.Ordinal)) tx.Update(o with { Macro = newName });
            tx.Commit();
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return ex.Message; }
    }

    /// <summary>Renomme la macro du projet sans la supprimer (voir <see cref="Replace"/>) ; nom invalide ou déjà pris = refus.</summary>
    public string? Rename(string name, string newName)
    {
        var r = Load(name);
        if (!r.IsOk) return r.Error;
        var header = r.Value!.Header with { Name = (newName ?? "").Trim() };
        if (MacroRules.ValidateHeader(header) is { } bad) return Text.Format("p20.header.invalid", bad);
        return Replace(name, r.Value with { Header = header });
    }

    /// <summary>Retire la macro du projet (une transaction) ; renvoie le motif du refus, ou nul.</summary>
    public string? Delete(string name)
    {
        var e = Find(name);
        if (e == null) return Text.Format("p23.macro.unknown", name);
        if (_doc.InTransaction) return Text.Get("p23.macro.busy");
        using var tx = _doc.Begin(Text.Format("p23.tx.macro.delete", name));
        tx.Remove(e.Id);
        tx.Commit();
        return null;
    }
}
