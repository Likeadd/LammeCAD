using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Application.Dossier;

/// <summary>
/// Gestion des folios du dossier : insertion avant/après, duplication, déplacement, suppression, renumérotation, section et numéro affiché.
/// Chaque opération est UNE transaction (une étape d'annulation). <see cref="Folio.Number"/> reste l'entier d'ordre ; en numérotation
/// automatique (<see cref="FolioNumbering.Auto"/>), tout changement de structure renumérote les folios 1…n dans la même transaction.
/// Refus : <see cref="InvalidOperationException"/> ou <see cref="ArgumentException"/>, rien n'est écrit.
/// </summary>
public sealed class FolioService
{
    private readonly ProjectDocument _doc;
    private readonly Func<ClipboardService?> _clipboard;

    public FolioService(ProjectDocument doc, Func<ClipboardService?>? clipboard = null)
    {
        _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        _clipboard = clipboard ?? (() => null);
    }

    public FolioNumbering Numbering => FolioNumbering.Of(_doc.Info);

    private Folio Require(EntityId id) => _doc.Get<Folio>(id) ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));

    // ---------- insertion ----------

    /// <summary>
    /// Insère un folio vide avant ou après <paramref name="reference"/> (nul : en fin de projet). Le numéro suivant ou précédent est pris
    /// s'il est libre, sinon les folios qui suivent sont décalés de 1. Hérite de la section explicite du folio de référence.
    /// </summary>
    public Folio Insert(EntityId? reference, bool after, string? name = null, FolioKind kind = FolioKind.Multiwire)
    {
        using var tx = _doc.Begin(Text.Get(after ? "dossier.tx.insert.after" : "dossier.tx.insert.before"));
        var folio = InsertCore(tx, reference, after, name, kind: kind);
        if (Numbering.Auto) RenumberCore(tx);
        tx.Commit();
        return _doc.Get<Folio>(folio.Id)!;
    }

    private Folio InsertCore(Transaction tx, EntityId? reference, bool after, string? name, Folio? template = null, FolioKind kind = FolioKind.Multiwire)
    {
        int number;
        Folio? at = reference is { } r ? Require(r) : null;
        var all = _doc.Folios.ToList();
        if (at == null) number = all.Count == 0 ? 1 : all.Max(f => f.Number) + 1;
        else if (after)
        {
            number = at.Number + 1;
            if (all.Any(f => f.Number == number)) Shift(tx, all.Where(f => f.Number > at.Number));
        }
        else
        {
            number = at.Number - 1;
            if (number < 1 || all.Any(f => f.Number == number)) { number = at.Number; Shift(tx, all.Where(f => f.Number >= at.Number)); }
        }
        var id = EntityId.New();
        var folio = template != null
            ? template with { Id = id, Number = number, Name = name ?? template.Name }
            : ProjectDefaults.NewFolio(_doc.Info, id, name ?? Text.Format("mvm-commands.033", number), number) with { Kind = kind };
        if (template == null && at != null && at.Properties.TryGetValue(FolioProps.Section, out var section))
            folio = folio with { Properties = folio.Properties.With(FolioProps.Section, section) };
        tx.Add(folio);
        return folio;
    }

    private static void Shift(Transaction tx, IEnumerable<Folio> folios)
    {
        foreach (var f in folios.ToList()) tx.Update(f with { Number = f.Number + 1 });
    }

    // ---------- duplication ----------

    /// <summary>
    /// Duplique le folio (format, cartouche, propriétés, contenu) juste après lui. Le contenu passe par le collage : nouveaux équipements,
    /// repères recalculés en cas de conflit. Un folio généré (dossier, tableaux) ne se duplique pas : il se régénère.
    /// </summary>
    public Folio Duplicate(EntityId id)
    {
        var src = Require(id);
        if (EndFolioGenerator.IsGeneratedFolio(src) || _doc.EntitiesOf(id).Any(GeneratedContent.IsGenerated)) throw new InvalidOperationException(Text.Get("dossier.err.dup.generated"));
        using var tx = _doc.Begin(Text.Get("dossier.tx.duplicate"));
        var copy = InsertCore(tx, id, true, Text.Format("dossier.dup.name", src.Name), src with { Revision = "", Properties = src.Properties.Without(FolioProps.Label).Without(FolioProps.Index) });
        var content = _doc.EntitiesOf(id).Select(e => e.Id).ToList();
        if (content.Count > 0)
        {
            var clip = _clipboard() ?? throw new InvalidOperationException(Text.Get("dossier.err.dup.noclip"));
            var fragment = clip.CreateFragment(id, content);
            if (!fragment.IsOk) throw new InvalidOperationException(fragment.Error);
            var pasted = clip.Paste(fragment.Value!, copy.Id, default, 0, false, Text.Get("dossier.tx.duplicate"), inPlace: true, allowNested: true);
            if (!pasted.Ok) throw new InvalidOperationException(pasted.Message);
        }
        if (Numbering.Auto) RenumberCore(tx);
        tx.Commit();
        return _doc.Get<Folio>(copy.Id)!;
    }

    // ---------- déplacement, suppression, numérotation ----------

    /// <summary>Échange le folio avec son voisin (−1 : plus haut, +1 : plus bas). Faux (rien écrit) en bout de liste.</summary>
    public bool Move(EntityId id, int delta)
    {
        if (delta is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(delta));
        var list = _doc.Folios.ToList();
        int i = list.FindIndex(f => f.Id == id);
        if (i < 0) throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));
        int j = i + delta;
        if (j < 0 || j >= list.Count) return false;
        var numbers = list.Select(f => f.Number).ToList();
        if (numbers.Distinct().Count() != numbers.Count) numbers = Enumerable.Range(1, list.Count).ToList();
        (list[i], list[j]) = (list[j], list[i]);
        using var tx = _doc.Begin(Text.Get(delta < 0 ? "dossier.tx.move.up" : "dossier.tx.move.down"));
        for (int k = 0; k < list.Count; k++)
            if (list[k].Number != numbers[k]) tx.Update(list[k] with { Number = numbers[k] });
        if (Numbering.Auto) RenumberCore(tx);
        tx.Commit();
        return true;
    }

    /// <summary>
    /// Glisser-déposer : place le folio juste avant ou après <paramref name="target"/> et le range dans la section du folio cible (UNE
    /// transaction, même logique de numéros que <see cref="Move"/> : les numéros restent ceux des positions). Faux, rien écrit, si
    /// ni la position ni la section ne changent.
    /// </summary>
    public bool MoveTo(EntityId id, EntityId target, bool after)
    {
        var t = Require(target);
        if (id == target) return false;
        return Place(id, f => f.FindIndex(x => x.Id == target) + (after ? 1 : 0), FolioSections.Of(t));
    }

    /// <summary>Glisser-déposer sur une section : le folio passe en fin de la section (clé intégrée ou nom libre) et en prend la section.</summary>
    public bool MoveToSection(EntityId id, string section)
    {
        var text = (section ?? "").Trim();
        if (text.Length == 0) throw new ArgumentException("section vide", nameof(section));
        if (FolioSections.Check(text) is { } bad) throw new ArgumentException(bad, nameof(section));
        var key = FolioSections.Canonical(text);
        return Place(id, rest =>
        {
            int last = rest.FindLastIndex(x => FolioSections.Of(x) == key);
            return last < 0 ? rest.Count : last + 1;
        }, key);
    }

    // index : position d'insertion dans la liste privée du folio déplacé
    private bool Place(EntityId id, Func<List<Folio>, int> index, string section)
    {
        var moved = Require(id);
        var list = _doc.Folios.ToList();
        int from = list.FindIndex(f => f.Id == id);
        var numbers = list.Select(f => f.Number).ToList();
        if (numbers.Distinct().Count() != numbers.Count) numbers = Enumerable.Range(1, list.Count).ToList();
        list.RemoveAt(from);
        int to = Math.Clamp(index(list), 0, list.Count);
        list.Insert(to, moved);
        var props = moved.Properties;
        if (FolioSections.Of(moved) != section)
        {
            var plain = FolioSections.Of(moved with { Properties = props.Without(FolioProps.Section) });
            props = plain == section ? props.Without(FolioProps.Section) : props.With(FolioProps.Section, section);
        }
        bool sectionChanged = !props.Equals(moved.Properties);
        if (to == from && !sectionChanged) return false;
        using var tx = _doc.Begin(Text.Get("dossier.tx.move.drag"));
        for (int k = 0; k < list.Count; k++)
        {
            var f = list[k] with { Number = numbers[k] };
            if (list[k].Id == id) f = f with { Properties = props };
            if (f != list[k]) tx.Update(f);
        }
        if (Numbering.Auto) RenumberCore(tx);
        tx.Commit();
        return true;
    }

    /// <summary>Supprime le folio et son contenu (jamais le dernier folio du projet).</summary>
    public void Delete(EntityId id)
    {
        Require(id);
        if (_doc.Folios.Count() <= 1) throw new InvalidOperationException(Text.Get("dossier.err.last"));
        using var tx = _doc.Begin(Text.Get("mvm-commands.029"));
        tx.RemoveCascade(id);
        if (Numbering.Auto) RenumberCore(tx);
        tx.Commit();
    }

    /// <summary>Renumérote les folios 1…n dans l'ordre actuel ; retourne le nombre de folios modifiés (0 : rien n'est écrit).</summary>
    public int Renumber()
    {
        using var tx = _doc.Begin(Text.Get("mvm-commands.028"));
        int n = RenumberCore(tx);
        tx.Commit();
        return n;
    }

    /// <summary>Motif du refus de <see cref="RenumberFrom"/>, ou nul : le numéro doit dépasser celui du folio précédent (l'ordre ne change pas).</summary>
    public string? CheckRenumberFrom(EntityId from, int first, int step)
    {
        Require(from);
        var list = _doc.Folios.ToList();
        int i = list.FindIndex(f => f.Id == from);
        if (first < 1 || step is < 1 or > 1000 || first + ((long)step * (list.Count - i - 1)) > MaxFolioNumber) return Text.Format("renumber.err.range", MaxFolioNumber);
        return i > 0 && first <= list[i - 1].Number ? Text.Format("renumber.err.order", list[i - 1].Number) : null;
    }

    public const int MaxFolioNumber = 99_999;

    /// <summary>
    /// Renumérote ce folio et les suivants : <paramref name="first"/>, puis de <paramref name="step"/> en <paramref name="step"/> ; les folios
    /// précédents gardent leur numéro. La numérotation automatique (1…n) est coupée, sinon elle effacerait ce choix. Retourne le nombre de folios modifiés.
    /// </summary>
    public int RenumberFrom(EntityId from, int first, int step = 1)
    {
        if (CheckRenumberFrom(from, first, step) is { } bad) throw new ArgumentException(bad);
        using var tx = _doc.Begin(Text.Get("renumber.tx"));
        int changed = 0, number = first;
        foreach (var f in _doc.Folios.ToList().SkipWhile(f => f.Id != from))
        {
            if (f.Number != number) { tx.Update(f with { Number = number }); changed++; }
            number += step;
        }
        if (changed > 0 && Numbering.Auto && _doc.Info is { } info) tx.Update(info with { Settings = info.Settings.Without(ProjectKeys.FolioNumAuto) });
        tx.Commit();
        return changed;
    }

    private int RenumberCore(Transaction tx)
    {
        int i = 1, changed = 0;
        foreach (var f in _doc.Folios.ToList())
        {
            if (f.Number != i) { tx.Update(f with { Number = i }); changed++; }
            i++;
        }
        return changed;
    }

    // ---------- section, numéro affiché ----------

    /// <summary>Range les folios dans la section (clé intégrée ou nom libre) ; nul ou vide : section par défaut de leur type. Retourne le nombre de folios modifiés.</summary>
    public int SetSection(IReadOnlyCollection<EntityId> ids, string? section)
    {
        var text = (section ?? "").Trim();
        if (FolioSections.Check(text) is { } bad) throw new ArgumentException(bad);
        var key = text.Length == 0 ? "" : FolioSections.Canonical(text);
        using var tx = _doc.Begin(Text.Get("dossier.tx.section"));
        int changed = 0;
        foreach (var id in ids.Distinct())
        {
            var f = Require(id);
            var props = key.Length == 0 ? f.Properties.Without(FolioProps.Section) : f.Properties.With(FolioProps.Section, key);
            if (props.Equals(f.Properties)) continue;
            tx.Update(f with { Properties = props });
            changed++;
        }
        tx.Commit();
        return changed;
    }

    /// <summary>Numéro affiché libre (vide : numéro calculé) et indice (« a » : 2 → « 2a »). Retourne faux si rien ne change.</summary>
    public bool SetNumber(EntityId id, string? label, string? index)
    {
        label = (label ?? "").Trim(); index = (index ?? "").Trim();
        if (FolioNumbering.CheckLabel(label) is { } b1) throw new ArgumentException(b1);
        if (FolioNumbering.CheckLabel(index) is { } b2) throw new ArgumentException(b2);
        var f = Require(id);
        var props = label.Length == 0 ? f.Properties.Without(FolioProps.Label) : f.Properties.With(FolioProps.Label, label);
        props = index.Length == 0 ? props.Without(FolioProps.Index) : props.With(FolioProps.Index, index);
        if (props.Equals(f.Properties)) return false;
        using var tx = _doc.Begin(Text.Get("dossier.tx.number"));
        tx.Update(f with { Properties = props });
        tx.Commit();
        return true;
    }

    // ---------- propriétés du folio ----------

    /// <summary>Aspects IEC 81346 propres au folio (« + » localisation, « = » fonction) ; vides : ceux du projet s'appliquent.</summary>
    public (string Location, string Function) Aspects(EntityId id)
    {
        var settings = _doc.Info?.Settings ?? ValueMap.Empty;
        string Get(string aspect) => settings.TryGetValue(AspectKey(id, aspect), out var v) ? v.Trim() : "";
        return (Get("location"), Get("function"));
    }

    private static string AspectKey(EntityId id, string aspect) => LammeCAD.Domain.Tagging.TagSettings.FolioPrefix + id + "." + aspect;

    /// <summary>
    /// Nom, titre, type, numéro affiché et aspects IEC 81346 (localisation : où l'armoire, le coffret ou l'installation se trouve) d'un folio, en UNE transaction.
    /// Les aspects sont écrits dans les réglages du projet (<c>tag.folio.&lt;id&gt;.location|function</c>, lus par le repérage) ; vide = retire.
    /// Retourne faux si rien ne change.
    /// </summary>
    public bool SetProperties(EntityId id, FolioProperties wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var f = Require(id);
        var name = (wanted.Name ?? "").Trim();
        if (name.Length == 0) throw new ArgumentException(Text.Get("folioprops.err.name"));
        if (name.Length > 128 || name.Any(char.IsControl)) throw new ArgumentException(Text.Get("folioprops.err.text"));
        var title = (wanted.Title ?? "").Trim();
        if (title.Length > 256 || title.Any(char.IsControl)) throw new ArgumentException(Text.Get("folioprops.err.text"));
        if (!Enum.IsDefined(wanted.Kind)) throw new ArgumentException(Text.Get("folioprops.err.kind"));
        var label = (wanted.Label ?? "").Trim();
        if (FolioNumbering.CheckLabel(label) is { } bad) throw new ArgumentException(bad);
        var location = CheckAspect(wanted.Location);
        var function = CheckAspect(wanted.Function);

        var props = label.Length == 0 ? f.Properties.Without(FolioProps.Label) : f.Properties.With(FolioProps.Label, label);
        var next = f with { Name = name, Title = title, Kind = wanted.Kind, Properties = props };
        var info = _doc.Info;
        ValueMap? settings = null;
        if (info != null)
        {
            var s = info.Settings;
            s = location.Length == 0 ? s.Without(AspectKey(id, "location")) : s.With(AspectKey(id, "location"), location);
            s = function.Length == 0 ? s.Without(AspectKey(id, "function")) : s.With(AspectKey(id, "function"), function);
            if (!s.Equals(info.Settings)) settings = s;
        }
        else if (location.Length > 0 || function.Length > 0) throw new InvalidOperationException(Text.Get("p14.l4a.props.noinfo"));
        if (next == f && settings == null) return false;
        using var tx = _doc.Begin(Text.Get("folioprops.tx"));
        if (next != f) tx.Update(next);
        if (settings != null) tx.Update(info! with { Settings = settings.Value });
        tx.Commit();
        return true;
    }

    /// <summary>Segment d'aspect IEC 81346 sans son signe (« +A2 » → « A2 ») : lettres, chiffres, point, tiret bas ; 32 caractères au plus.</summary>
    internal static string CheckAspect(string? raw)
    {
        var v = (raw ?? "").Trim().TrimStart('+', '=').Trim();
        if (v.Length > 32 || v.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '_' or '-'))) throw new ArgumentException(Text.Format("folioprops.err.aspect", raw));
        return v;
    }
}

/// <summary>Propriétés voulues d'un folio (voir <see cref="FolioService.SetProperties"/>) ; <c>Label</c> vide = numéro calculé.</summary>
public sealed record FolioProperties(string Name, string Title, FolioKind Kind, string Label, string Location, string Function);
