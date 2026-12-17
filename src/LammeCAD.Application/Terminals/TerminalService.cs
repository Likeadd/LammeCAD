using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Terminals;

/// <summary>
/// Borniers et connecteurs (F-06) : création, bornes, numérotation, ponts, liens vers le dessin, liste de raccordement, folio de bornier.
/// Chaque opération = UNE transaction (une étape d'annulation). Les refus sont des <see cref="ArgumentException"/> /
/// <see cref="InvalidOperationException"/> (rien n'est écrit).
/// </summary>
public sealed class TerminalService
{
    public const int MaxTerminalsPerCall = 1000;
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;

    public TerminalService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
    }

    public IEnumerable<TerminalStrip> Strips => _doc.Indexed<TerminalStrip>().OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value);

    public TerminalStrip CreateStrip(string tag, TerminalStripKind kind = TerminalStripKind.TerminalBlock, string firstNumber = "1", string location = "", string description = "")
    {
        tag = tag?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException("repère de bornier vide", nameof(tag));
        if (_doc.All<TerminalStrip>().Any(s => s.Tag.Trim() == tag)) throw new InvalidOperationException($"le bornier « {tag} » existe déjà");
        var strip = new TerminalStrip
        {
            Id = EntityId.New(), Tag = tag, Kind = kind, FirstNumber = firstNumber ?? "1", Location = location ?? "", Description = description ?? "",
        };
        // réglages de la racine (ADR-0023 § 6) : premier numéro seulement s'il n'est pas donné autrement que par défaut
        if (RootOf(tag) is { } root)
            strip = root.ApplyTo(strip) with { FirstNumber = firstNumber is null or "1" ? root.FirstNumber.Trim() : firstNumber };
        using var tx = _doc.Begin("Nouveau bornier");
        tx.Add(strip);
        tx.Commit();
        return strip;
    }

    /// <summary>Supprime le bornier et ses bornes (les folios générés ne sont pas touchés : régénérer pour les retirer).</summary>
    /// <summary>
    /// Accessoires automatiques (<see cref="Domain.Projects.StripAccessories"/>) d'un bornier, ou défaut du projet si <paramref name="strip"/> est nul ;
    /// blanc = retirer, « - » = aucun pour ce bornier. Texte invalide : <see cref="ArgumentException"/>, rien n'est écrit. Une étape d'annulation.
    /// </summary>
    public void SetAccessories(EntityId? strip, string text)
    {
        var t = text?.Trim() ?? "";
        if (Domain.Projects.StripAccessories.Error(t) is { Length: > 0 } error) throw new ArgumentException(error);
        const string key = Domain.Projects.StripAccessories.Attribute;
        if (strip is { } id)
        {
            var s = _doc.Get<TerminalStrip>(id) ?? throw new InvalidOperationException("bornier introuvable");
            var attributes = t.Length == 0 ? s.Attributes.Without(key) : s.Attributes.With(key, t);
            if (attributes == s.Attributes) return;
            using var tx = _doc.Begin("Accessoires du bornier");
            tx.Update(s with { Attributes = attributes });
            tx.Commit();
            return;
        }
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        if (t == Domain.Projects.StripAccessories.None) throw new ArgumentException("« - » ne vaut que pour un bornier");
        var settings = t.Length == 0 ? info.Settings.Without(Domain.Projects.StripAccessories.Setting) : info.Settings.With(Domain.Projects.StripAccessories.Setting, t);
        if (settings == info.Settings) return;
        using var ptx = _doc.Begin("Accessoires des borniers");
        ptx.Update(info with { Settings = settings });
        ptx.Commit();
    }

    public void RemoveStrip(EntityId strip)
    {
        if (_doc.Get<TerminalStrip>(strip) == null) throw new InvalidOperationException("bornier introuvable");
        using var tx = _doc.Begin("Supprimer le bornier");
        tx.RemoveCascade(strip);
        tx.Commit();
    }

    public void RemoveTerminals(IEnumerable<EntityId> terminals)
    {
        var ids = terminals.Where(t => _doc.Get<Terminal>(t) != null).Distinct().ToList();
        if (ids.Count == 0) return;
        using var tx = _doc.Begin("Supprimer les bornes");
        foreach (var id in ids) tx.Remove(id);
        tx.Commit();
    }

    /// <summary>Ajoute <paramref name="count"/> bornes en fin de bornier et les numérote (sans toucher aux numéros existants).
    /// Étages par borne : <c>levels</c>, sinon ceux de la méthode de la racine du bornier, sinon 1 (ADR-0023 § 6).</summary>
    public IReadOnlyList<Terminal> AddTerminals(EntityId stripId, int count, TerminalKind kind = TerminalKind.Feedthrough, int? levels = null, bool reserved = false)
    {
        if (_doc.Get<TerminalStrip>(stripId) == null) throw new InvalidOperationException("bornier introuvable");
        if (count is < 1 or > MaxTerminalsPerCall) throw new ArgumentException($"nombre de bornes hors [1, {MaxTerminalsPerCall}] : {count}", nameof(count));
        var root = RootOf(_doc.Get<TerminalStrip>(stripId)!.Tag);
        int n = levels ?? root?.Levels ?? 1;
        if (n is < 1 or > 16) throw new ArgumentException($"nombre de niveaux hors [1, 16] : {n}", nameof(levels));
        int order = _doc.All<Terminal>().Where(t => t.StripId == stripId).Select(t => t.Order).DefaultIfEmpty(0).Max();
        var added = new List<Terminal>();
        using var tx = _doc.Begin("Ajouter des bornes");
        for (int i = 0; i < count; i++)
        {
            var t = new Terminal
            {
                Id = EntityId.New(), StripId = stripId, Order = ++order, Kind = kind, Reserved = reserved,
                Levels = Enumerable.Range(0, n).Select(_ => new TerminalLevel()).ToValueList(),
            };
            if (root != null) t = root.ApplyTo(t);
            tx.Add(t);
            added.Add(t);
        }
        Apply(TerminalNumbering.Plan(_doc.Entities.ToList(), renumberExisting: false));
        // noms d'étages des seules bornes ajoutées (revue lot 1 M3 : les noms des bornes existantes ne sont jamais écrasés)
        if (n > 1 && _doc.Get<TerminalStrip>(stripId) is { } strip && (TerminalLevelNaming.FirstOf(strip) != "1" || strip.LevelOrder != LevelOrder.PerTerminal))
        {
            var ids = added.Select(t => t.Id).ToHashSet();
            foreach (var e in TerminalLevelNaming.PlanLevels(_doc.Entities.ToList(), stripId).Edits.Where(e => ids.Contains(e.Terminal))) tx.Update(e.After);
        }
        tx.Commit();
        return added.Select(t => _doc.Get<Terminal>(t.Id)!).ToList();
    }

    // ---------- numérotation ----------

    public TerminalNumberPlan PlanNumbers(bool renumberExisting, IReadOnlySet<EntityId>? strips = null) =>
        TerminalNumbering.Plan(_doc.Entities.ToList(), renumberExisting, strips);

    public int Apply(TerminalNumberPlan plan, string name = "Numérotation des bornes")
    {
        if (plan.IsEmpty) return 0;
        using var tx = _doc.Begin(name);
        foreach (var c in plan.Changes)
            if (_doc.Get<Terminal>(c.Terminal) is { } t) tx.Update(TerminalNumberPlan.Apply(t, c));
        tx.Commit();
        return plan.Changes.Count;
    }

    /// <summary><paramref name="strips"/> non nul : numérote seulement ces borniers (sinon tout le projet).</summary>
    public int AutoNumber(bool renumberExisting, IReadOnlySet<EntityId>? strips = null) => Apply(PlanNumbers(renumberExisting, strips));

    // ---------- ponts, cavaliers, ordre (plans purs, ADR-0017) ----------

    public TerminalEditPlan PlanBridge(IReadOnlyList<EntityId> terminals, int level, string? label = null, string slot = BridgeSlots.Default)
    {
        CheckCount(terminals.Count);
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return BridgePlan.Add(s.Entities, terminals, level, label, _catalog, s.Potentials, slot) with { Revision = _doc.Revision };
    }

    /// <summary>Cavaliers du bornier (tous si <paramref name="labels"/> est nul) convertis en ponts mécaniques (ADR-0023 § 3).</summary>
    public TerminalEditPlan PlanJumpersToBridges(EntityId strip, IReadOnlyCollection<string>? labels = null) =>
        JumperPlan.ToBridges(_doc.Entities.ToList(), strip, labels) with { Revision = _doc.Revision };

    /// <summary>« Renuméroter à partir d'ici » (ADR-0023 § 5).</summary>
    public TerminalEditPlan PlanRenumberFrom(EntityId terminal, string firstNumber, string? firstLevel = null) =>
        TerminalLevelNaming.RenumberFrom(_doc.Entities.ToList(), terminal, firstNumber, firstLevel) with { Revision = _doc.Revision };

    /// <summary>
    /// Réglage de la numérotation des étages du bornier puis renommage de ses étages, en UNE transaction (ADR-0023 § 4).
    /// Retourne le nombre de bornes renommées.
    /// </summary>
    public int SetLevelNaming(EntityId stripId, string firstLevel, LevelOrder order)
    {
        var strip = _doc.Get<TerminalStrip>(stripId) ?? throw new InvalidOperationException("bornier introuvable");
        var first = firstLevel?.Trim() ?? "";
        if (first.Length == 0) throw new ArgumentException("premier étage vide", nameof(firstLevel));
        if (!Enum.IsDefined(order)) throw new ArgumentException($"enchaînement inconnu : {(int)order}", nameof(order));
        var updated = strip with { FirstLevel = first, LevelOrder = order };
        var entities = _doc.Entities.Select(e => e.Id == stripId ? updated : e).ToList();
        var plan = TerminalLevelNaming.PlanLevels(entities, stripId);
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (updated == strip && plan.IsEmpty) return 0;
        using var tx = _doc.Begin("Numérotation des étages");
        if (updated != strip) tx.Update(updated);
        foreach (var e in plan.Edits) tx.Update(e.After);
        tx.Commit();
        return plan.Edits.Count;
    }

    /// <summary>Rangs de pont et fils par côté des bornes données, en une transaction (ADR-0023 § 2 et 8). Rang sous un pont posé : refus.</summary>
    public int SetCapacity(IReadOnlyCollection<EntityId> terminals, int ranksLeft, int ranksRight, int maxWiresPerSide)
    {
        if (ranksLeft is < 1 or > BridgeSlots.MaxRank || ranksRight is < 1 or > BridgeSlots.MaxRank) throw new ArgumentException($"rangs de pont hors [1, {BridgeSlots.MaxRank}]");
        if (maxWiresPerSide is < 0 or > Terminal.MaxWiresLimit) throw new ArgumentException($"fils par côté hors [0, {Terminal.MaxWiresLimit}]");
        CheckCount(terminals.Count);
        var list = terminals.Distinct().Select(id => _doc.Get<Terminal>(id) ?? throw new InvalidOperationException("borne introuvable")).ToList();
        var changed = new List<Terminal>();
        foreach (var t in list)
        {
            var after = t with { BridgeRanksLeft = ranksLeft, BridgeRanksRight = ranksRight, MaxWiresPerSide = maxWiresPerSide };
            if (after.Levels.SelectMany(l => l.Bridges()).FirstOrDefault(b => !after.HasSlot(b.Slot)) is { Label: { } lost })
                throw new InvalidOperationException($"la borne {t.Number.Trim()} porte le pont « {lost} » au-delà des rangs demandés");
            if (after != t) changed.Add(after);
        }
        if (changed.Count == 0) return 0;
        using var tx = _doc.Begin("Rangs de pont et fils par côté");
        foreach (var t in changed) tx.Update(t);
        tx.Commit();
        return changed.Count;
    }

    /// <summary>Niveaux de borne non représentés dans le schéma (lien absent ou vers un symbole disparu), dans l'ordre du bornier.</summary>
    public IReadOnlyList<(Terminal Terminal, int Level)> UnplacedLevels(EntityId stripId) =>
        TerminalNumbering.Ordered(_doc.Entities.ToList(), stripId)
            .SelectMany(t => Enumerable.Range(1, t.Levels.Count).Select(lv => (t, lv)))
            .Where(x => x.t.Levels[x.lv - 1].Symbol is not { } l || _doc.Get<SymbolInstance>(l.Symbol) == null)
            .ToList();

    /// <summary>
    /// Lie un symbole de borne qui vient d'être posé au niveau d'une borne (pose depuis le bornier) : l'ancien lien du symbole est retiré,
    /// le symbole affiche le repère du bornier. Niveau déjà représenté par un autre symbole : refus. Joint la transaction ouverte s'il y en a une.
    /// </summary>
    public void LinkPlaced(EntityId symbol, EntityId terminalId, int level)
    {
        var sym = _doc.Get<SymbolInstance>(symbol) ?? throw new InvalidOperationException("symbole introuvable");
        if (!IsTerminalSymbol(symbol)) throw new InvalidOperationException($"« {sym.SymbolKey} » n'est pas un symbole de borne");
        var terminal = _doc.Get<Terminal>(terminalId) ?? throw new InvalidOperationException("borne introuvable");
        if (level < 1 || level > terminal.Levels.Count) throw new ArgumentException($"niveau {level} absent de la borne", nameof(level));
        var strip = _doc.Get<TerminalStrip>(terminal.StripId) ?? throw new InvalidOperationException("bornier introuvable");
        if (terminal.Levels[level - 1].Symbol is { } other && other.Symbol != symbol && _doc.Get<SymbolInstance>(other.Symbol) != null)
            throw new InvalidOperationException($"{TerminalNumbering.Designation(strip, terminal, level)} est déjà représentée");
        using var tx = _doc.Begin("Poser la borne");
        foreach (var t in _doc.All<Terminal>().Where(t => t.Id != terminalId && t.Levels.Any(l => l.Symbol?.Symbol == symbol)).ToList())
            tx.Update(t with { Levels = t.Levels.Select(l => l.Symbol?.Symbol == symbol ? l with { Symbol = null } : l).ToValueList() });
        var levels = terminal.Levels.Select((l, i) => i == level - 1 ? l with { Symbol = new SymbolLink(symbol) } : l.Symbol?.Symbol == symbol ? l with { Symbol = null } : l).ToValueList();
        tx.Update(terminal with { Levels = levels });
        if (sym.Tag != strip.Tag) tx.Update(sym with { Tag = strip.Tag });
        tx.Commit();
    }

    // ---------- réglages par racine (ADR-0023 § 6) ----------

    private ValueMap Settings => _doc.Info?.Settings ?? ValueMap.Empty;

    public IReadOnlyList<StripRootDefaults> RootDefaults => StripRootDefaults.All(Settings);

    /// <summary>Réglage de la racine du repère, nul si aucun.</summary>
    public StripRootDefaults? RootOf(string? tag) => StripRootDefaults.For(Settings, tag);

    /// <summary>Enregistre (ou remplace) le réglage d'une racine. Une étape d'annulation.</summary>
    public void SaveRootDefaults(StripRootDefaults defaults)
    {
        if (defaults.Error() is { } e) throw new ArgumentException(e);
        UpdateSettings("Méthode de bornier", s => s.With(StripRootDefaults.Prefix + defaults.Root, defaults.Format()));
    }

    public void RemoveRootDefaults(string root) => UpdateSettings("Supprimer la méthode de bornier", s => s.Without(StripRootDefaults.Prefix + (root ?? "").Trim()));

    /// <summary>
    /// Réapplique au bornier le réglage de sa racine : numérotation, étages (renommés), rangs de pont, fils par côté, article manquant. UNE transaction ;
    /// retourne le nombre d'entités modifiées. Sans réglage pour la racine : <see cref="InvalidOperationException"/>.
    /// </summary>
    public int UpdateStripFromRoot(EntityId stripId)
    {
        var strip = _doc.Get<TerminalStrip>(stripId) ?? throw new InvalidOperationException("bornier introuvable");
        var root = RootOf(strip.Tag) ?? throw new InvalidOperationException($"aucune méthode pour la racine « {StripRootDefaults.RootOf(strip.Tag)} »");
        var newStrip = root.ApplyTo(strip);
        var terms = _doc.All<Terminal>().Where(t => t.StripId == stripId).ToDictionary(t => t.Id, t => root.ApplyTo(t));
        var entities = _doc.Entities.Select(e => e.Id == stripId ? newStrip : e is Terminal t && terms.TryGetValue(t.Id, out var a) ? a : e).ToList();
        foreach (var edit in TerminalLevelNaming.PlanLevels(entities, stripId).Edits) terms[edit.Terminal] = edit.After;
        var changed = terms.Values.Where(t => _doc.Get<Terminal>(t.Id) != t).Cast<Entity>().ToList();
        if (newStrip != strip) changed.Add(newStrip);
        if (changed.Count == 0) return 0;
        using var tx = _doc.Begin("Mettre à jour selon la méthode");
        foreach (var e in changed) tx.Update(e);
        tx.Commit();
        return changed.Count;
    }

    // ---------- configurations de génération (ADR-0023 § 7) ----------

    public IReadOnlyList<StripFolioConfig> FolioConfigs => StripFolioConfigs.All(Settings);

    public StripFolioConfig? DefaultFolioConfig => StripFolioConfigs.Default(Settings);

    public void SaveFolioConfig(StripFolioConfig config, bool makeDefault = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        config = config with { Name = (config.Name ?? "").Trim(), Description = config.Description ?? "" };
        if (StripFolioConfigs.NameError(config.Name) is { } e) throw new ArgumentException(e);
        if ((config.Description ?? "").Length > 200 || (config.Description ?? "").Any(c => char.IsControl(c) || c == ';')) throw new ArgumentException("description : 200 caractères au plus, sans « ; »");
        _ = StripFolioConfigs.Parse(config.Name.Trim(), StripFolioConfigs.Format(config));   // format borné : même contrôle qu'à la lecture
        var name = config.Name.Trim();
        UpdateSettings("Configuration de folio de bornier", s =>
        {
            var next = s.With(StripFolioConfigs.Prefix + name, StripFolioConfigs.Format(config with { Name = name }));
            return makeDefault ? next.With(StripFolioConfigs.DefaultKey, name) : next;
        });
    }

    public void SetDefaultFolioConfig(string? name)
    {
        if (name != null && FolioConfigs.All(c => c.Name != name)) throw new InvalidOperationException($"configuration « {name} » introuvable");
        UpdateSettings("Configuration par défaut", s => name == null ? s.Without(StripFolioConfigs.DefaultKey) : s.With(StripFolioConfigs.DefaultKey, name));
    }

    public void RemoveFolioConfig(string name) => UpdateSettings("Supprimer la configuration", s =>
    {
        var next = s.Without(StripFolioConfigs.Prefix + name);
        return next.TryGetValue(StripFolioConfigs.DefaultKey, out var d) && d == name ? next.Without(StripFolioConfigs.DefaultKey) : next;
    });

    private void UpdateSettings(string name, Func<ValueMap, ValueMap> change)
    {
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var settings = change(info.Settings);
        if (settings == info.Settings) return;
        using var tx = _doc.Begin(name);
        tx.Update(info with { Settings = settings });
        tx.Commit();
    }

    public TerminalEditPlan PlanBridgeRemove(EntityId strip, string label) => BridgePlan.Remove(_doc.Entities.ToList(), strip, label) with { Revision = _doc.Revision };

    public TerminalEditPlan PlanJumper(IReadOnlyList<(EntityId Terminal, int Level)> members, string? label = null)
    {
        CheckCount(members.Count);
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return JumperPlan.Add(s.Entities, members, label, _catalog, s.Potentials) with { Revision = _doc.Revision };
    }

    public TerminalEditPlan PlanJumperRemove(EntityId strip, string label) => JumperPlan.Remove(_doc.Entities.ToList(), strip, label) with { Revision = _doc.Revision };

    public TerminalEditPlan PlanMove(EntityId strip, IReadOnlyList<EntityId> moved, int targetIndex, bool dropBrokenBridges)
    {
        CheckCount(moved.Count);
        return TerminalOrderPlan.Move(_doc.Entities.ToList(), strip, moved, targetIndex, dropBrokenBridges) with { Revision = _doc.Revision };
    }

    private static void CheckCount(int n)
    {
        if (n > MaxTerminalsPerCall) throw new ArgumentException($"sélection de plus de {MaxTerminalsPerCall} éléments : {n}");
    }

    /// <summary>
    /// Applique le plan en UNE transaction nommée. Plan refusé → <see cref="InvalidOperationException"/> ; plan périmé (le document a changé
    /// depuis le calcul, ou une borne visée a changé) → <see cref="StalePlanException"/> ; dans les deux cas rien n'est écrit. Retourne le nombre de bornes modifiées (0 : aucun ChangeSet).
    /// </summary>
    public int Apply(TerminalEditPlan plan, string name)
    {
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (plan.IsEmpty) return 0;
        int stale = plan.Revision is { } rev && rev != _doc.Revision ? plan.Edits.Count : plan.Edits.Count(e => _doc.Get<Terminal>(e.Terminal) != e.Before);
        if (stale > 0) throw new StalePlanException(stale);
        using var tx = _doc.Begin(name);
        foreach (var e in plan.Edits) tx.Update(e.After);
        tx.Commit();
        return plan.Edits.Count;
    }

    public TerminalStripReport BuildStripReport(EntityId strip)
    {
        var s = VariantProjection.Current(_doc).Contains(strip) ? ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials) : ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return TerminalStripReport.Build(s.Entities, strip, ConnectionLists.Build(s.Entities, _catalog, s.Potentials));
    }

    public IReadOnlyList<TerminalIssue> CheckCoherence()
    {
        var s = ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials);
        return TerminalCoherence.Run(s.Entities, _catalog, s.Potentials);
    }

    // ---------- ponts et liens ----------

    /// <summary>Relie les bornes (au moins deux) par un pont de ce label sur ce niveau (1-based) ; label vide = retire le pont.</summary>
    public void SetBridge(IReadOnlyCollection<EntityId> terminals, string label, int level = 1)
    {
        label = label?.Trim() ?? "";
        var list = terminals.Distinct().Select(id => _doc.Get<Terminal>(id) ?? throw new InvalidOperationException("borne introuvable")).ToList();
        if (list.Count == 0) throw new ArgumentException("aucune borne", nameof(terminals));
        if (label.Length > 0 && list.Count < 2) throw new ArgumentException("un pont relie au moins deux bornes", nameof(terminals));
        if (list.Any(t => level < 1 || level > t.Levels.Count)) throw new ArgumentException($"niveau {level} absent d'une des bornes", nameof(level));
        using var tx = _doc.Begin(label.Length == 0 ? "Retirer le pont" : "Ponter les bornes");
        foreach (var t in list)
            tx.Update(t with { Levels = t.Levels.SetItem(level - 1, t.Levels[level - 1] with { Bridge = label }) });
        tx.Commit();
    }

    /// <summary>Lie un niveau (1-based) de borne à un symbole du dessin (<c>null</c> : retire le lien).</summary>
    public void Link(EntityId terminal, int level, SymbolLink? link)
    {
        var t = _doc.Get<Terminal>(terminal) ?? throw new InvalidOperationException("borne introuvable");
        if (level < 1 || level > t.Levels.Count) throw new ArgumentException($"niveau {level} absent de la borne", nameof(level));
        using var tx = _doc.Begin("Lier la borne au symbole");
        tx.Update(t with { Levels = t.Levels.SetItem(level - 1, t.Levels[level - 1] with { Symbol = link }) });
        tx.Commit();
    }

    /// <summary>Lie le niveau 1 des bornes (dans l'ordre donné) aux symboles (dans l'ordre donné) ; retourne le nombre de liens posés.</summary>
    public int LinkSymbols(IReadOnlyList<EntityId> terminals, IReadOnlyList<EntityId> symbols)
    {
        int n = Math.Min(terminals.Count, symbols.Count);
        if (n == 0) return 0;
        using var tx = _doc.Begin("Lier les bornes aux symboles");
        for (int i = 0; i < n; i++)
        {
            if (_doc.Get<SymbolInstance>(symbols[i]) == null) throw new InvalidOperationException("symbole introuvable");
            Link(terminals[i], 1, new SymbolLink(symbols[i]));
        }
        tx.Commit();
        return n;
    }

    // ---------- désignation depuis le schéma (« XALIM:1 ») ----------

    /// <summary>Désignation actuelle d'un symbole de borne (« X1:5 »), nulle s'il n'est lié à aucune borne.</summary>
    public string? DesignationOf(EntityId symbol)
    {
        foreach (var t in _doc.All<Terminal>())
            for (int lv = 1; lv <= t.Levels.Count; lv++)
                if (t.Levels[lv - 1].Symbol?.Symbol == symbol)
                    return TerminalNumbering.Designation(_doc.Get<TerminalStrip>(t.StripId), t, lv);
        return null;
    }

    /// <summary>Symbole de rôle « borne » dans la bibliothèque.</summary>
    public bool IsTerminalSymbol(EntityId symbol) =>
        _doc.Get<SymbolInstance>(symbol) is { } s && _catalog.Find(s.SymbolKey)?.Role == SymbolRole.Terminal;

    /// <summary>
    /// Désigne un symbole de borne du schéma par « bornier:numéro[.niveau] » en UNE transaction : le bornier et la borne sont créés s'ils n'existent pas
    /// (numéro verrouillé, rang dans l'ordre naturel des numéros), l'ancien lien du symbole est retiré et son repère affiché suit le bornier.
    /// Refus (rien n'écrit) : saisie illisible, symbole qui n'est pas une borne, niveau absent, borne déjà raccordée à un autre symbole du schéma.
    /// </summary>
    public TerminalAddress Designate(EntityId symbol, string text)
    {
        var sym = _doc.Get<SymbolInstance>(symbol) ?? throw new InvalidOperationException(Localization.Text.Get("term.designate.nosymbol"));
        if (!IsTerminalSymbol(symbol)) throw new InvalidOperationException(Localization.Text.Format("term.designate.notterminal", sym.SymbolKey));
        if (!TerminalDesignation.TryParse(text, out var a)) throw new ArgumentException(Localization.Text.Format("term.designate.syntax", text ?? ""));

        using var tx = _doc.Begin(Localization.Text.Format("term.designate.tx", a));
        var strip = _doc.All<TerminalStrip>().FirstOrDefault(s => TerminalDesignation.SameStrip(s.Tag, a.Strip));
        if (strip == null)
        {
            strip = new TerminalStrip { Id = EntityId.New(), Tag = a.Strip };
            tx.Add(strip);
        }
        var ordered = TerminalNumbering.Ordered(_doc.Entities, strip.Id);
        var terminal = ordered.FirstOrDefault(t => TerminalDesignation.SameNumber(t.Number, a.Number));
        if (terminal == null)
        {
            int levels = a.Level != null && int.TryParse(a.Level, out int lv) && lv is >= 1 and <= 16 ? lv : 1;
            var (order, shifted) = TerminalDesignation.PlaceNew(ordered, a.Number);
            foreach (var t in shifted) tx.Update(t);
            terminal = new Terminal
            {
                Id = EntityId.New(), StripId = strip.Id, Number = a.Number, NumberLocked = true, Order = order,
                Levels = Enumerable.Range(0, levels).Select(_ => new TerminalLevel()).ToValueList(),
            };
            tx.Add(terminal);
        }
        int level = LevelFor(terminal, a, symbol);
        if (terminal.Levels[level - 1].Symbol is { } other && other.Symbol != symbol && _doc.Get<SymbolInstance>(other.Symbol) != null)
            throw new InvalidOperationException(Localization.Text.Format("term.designate.taken", TerminalNumbering.Designation(strip, terminal, level)));

        // l'ancien lien du symbole est retiré (une borne n'est désignée que par un symbole, un symbole ne désigne qu'une borne)
        foreach (var t in _doc.All<Terminal>().ToList())
        {
            var cur = t.Id == terminal.Id ? terminal : t;
            if (!cur.Levels.Any(l => l.Symbol?.Symbol == symbol)) continue;
            var cleared = cur with { Levels = cur.Levels.Select(l => l.Symbol?.Symbol == symbol ? l with { Symbol = null } : l).ToValueList() };
            tx.Update(cleared);
            if (t.Id == terminal.Id) terminal = cleared;
        }
        terminal = terminal with { Levels = terminal.Levels.SetItem(level - 1, terminal.Levels[level - 1] with { Symbol = new SymbolLink(symbol) }) };
        tx.Update(terminal);
        if (sym.Tag != strip.Tag) tx.Update(sym with { Tag = strip.Tag });
        tx.Commit();
        return new TerminalAddress(strip.Tag, terminal.Number, terminal.Levels.Count > 1 ? TerminalNumbering.LevelName(terminal, level) : null);
    }

    /// <summary>Niveau visé : celui nommé dans la saisie, sinon le niveau déjà lié à ce symbole, sinon le premier niveau libre, sinon le niveau 1.</summary>
    private int LevelFor(Terminal t, TerminalAddress a, EntityId symbol)
    {
        if (a.Level != null)
        {
            for (int lv = 1; lv <= t.Levels.Count; lv++)
                if (string.Equals(TerminalNumbering.LevelName(t, lv), a.Level, StringComparison.OrdinalIgnoreCase)) return lv;
            throw new ArgumentException(Localization.Text.Format("term.designate.nolevel", a.Level, TerminalNumbering.Designation(_doc.Get<TerminalStrip>(t.StripId), t)));
        }
        for (int lv = 1; lv <= t.Levels.Count; lv++) if (t.Levels[lv - 1].Symbol?.Symbol == symbol) return lv;
        for (int lv = 1; lv <= t.Levels.Count; lv++)
            if (t.Levels[lv - 1].Symbol is not { } l || _doc.Get<SymbolInstance>(l.Symbol) == null) return lv;
        return 1;
    }

    /// <summary>
    /// Renomme un bornier en UNE transaction : son repère et celui de tous les symboles du schéma liés à ses bornes (le schéma suit toujours le bornier).
    /// Refus : repère vide ou déjà pris par un autre bornier.
    /// </summary>
    public int RenameStrip(EntityId stripId, string tag)
    {
        var strip = _doc.Get<TerminalStrip>(stripId) ?? throw new InvalidOperationException("bornier introuvable");
        tag = tag?.Trim() ?? "";
        if (tag.Length == 0 || tag.Any(char.IsWhiteSpace) || tag.Contains(':')) throw new ArgumentException(Localization.Text.Format("term.rename.invalid", tag));
        if (_doc.All<TerminalStrip>().Any(s => s.Id != stripId && TerminalDesignation.SameStrip(s.Tag, tag)))
            throw new InvalidOperationException(Localization.Text.Format("term.rename.taken", tag));
        var symbols = _doc.All<Terminal>().Where(t => t.StripId == stripId)
            .SelectMany(t => t.Levels).Select(l => l.Symbol?.Symbol).OfType<EntityId>().Distinct()
            .Select(id => _doc.Get<SymbolInstance>(id)).OfType<SymbolInstance>().Where(s => s.Tag != tag).ToList();
        using var tx = _doc.Begin(Localization.Text.Format("term.rename.tx", strip.Tag, tag));
        tx.Update(strip with { Tag = tag });
        foreach (var s in symbols) tx.Update(s with { Tag = tag });
        tx.Commit();
        return symbols.Count;
    }

    // ---------- rapports (à la demande) ----------

    public IReadOnlyList<TerminalIssue> Check() => TerminalNumbering.Check(_doc.Entities.ToList());

    public ConnectionReport BuildReport()
    {
        var s = ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials);
        return ConnectionLists.Build(s.Entities, _catalog, s.Potentials);
    }

    public GeneratedFolioPlan PlanFolios(EntityId stripId, ConnectionReport? report = null, GeneratedFolioOptions? options = null)
    {
        if (_doc.Get<TerminalStrip>(stripId) == null) throw new InvalidOperationException("bornier introuvable");
        return TerminalStripFolioGenerator.Plan(VariantProjection.Current(_doc).Contains(stripId) ? VariantProjection.PlanningEntities(_doc) : _doc.Entities.ToList(), stripId, report ?? BuildReport(),
            options ?? DefaultFolioConfig?.Options);
    }

    /// <summary>Génère ou régénère le folio de bornier ; retourne le nombre d'entités ajoutées, mises à jour ou retirées (0 = déjà à jour).</summary>
    public int GenerateFolios(EntityId stripId, GeneratedFolioOptions? options = null) =>
        FolioPlanApplier.Apply(_doc, PlanFolios(stripId, null, options), "Générer le folio de bornier");
}
