using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>
/// [CRITIQUE] Mise à jour d'une occurrence de macro par identité (clés « E: ») : symbole déplacé à la main conservé (décalage local), liaisons extérieures
/// (bornes, âmes, fils) reportées, refus seulement si l'identité est ambiguë ou manquante, une seule étape d'annulation.
/// </summary>
public class MacroIdentityUpdateTests
{
    private const string No = "iec.contact.no";

    /// <summary>
    /// Source : K1 = bobine (100,100) + contacts NO (100,200) et (100,300), fil interne (100,210)-(100,250) numéroté « 5 ».
    /// Occurrence liée posée à +200 en X : contact A (300,200), contact B (300,300), fil interne (300,210)-(300,250).
    /// </summary>
    private sealed class Scene
    {
        public MacroEnv T { get; } = new();
        public string Tag { get; }
        public EntityId SourceA { get; }
        public EntityId Occurrence { get; }
        public SymbolInstance A => T.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == No && s.Position.X >= 290 && s.Position.Y > 170 && s.Position.Y < 250);
        public SymbolInstance B => T.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == No && s.Position.X >= 290 && s.Position.Y > 250);
        public Wire Inner => T.Doc.All<Wire>().Single(w => w.Points[0].X >= 290 && w.Points[^1].Y == 250);

        public Scene()
        {
            var coil = Add("iec.coil.contactor", 100, 100, "K1");
            Tag = T.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
            SourceA = Add(No, 100, 200, Tag).Id;
            Add(No, 100, 300, Tag);
            using (var tx = T.Doc.Begin("fil"))
            {
                tx.Add(new Wire { Id = EntityId.New(), FolioId = T.Folio, Number = "5", Points = ValueList.Of(new Point2(100, 210), new Point2(100, 250)) });
                tx.Commit();
            }
            var v1 = T.Svc.Create(T.Folio, T.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
            T.Svc.Insert(v1, T.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
            Occurrence = T.Doc.All<MacroOccurrence>().Single().Id;
        }

        public SymbolInstance Add(string key, double x, double y, string? tag)
        {
            var s = new SymbolInstance { Id = EntityId.New(), FolioId = T.Folio, SymbolKey = key, Position = new Point2(x, y) };
            using var tx = T.Doc.Begin("s");
            tx.Add(s);
            if (tag != null) T.Tagging.AssignToComponent(new[] { s.Id }, tag); else T.Tagging.AutoTagInserted(s.Id);
            tx.Commit();
            return T.Doc.Get<SymbolInstance>(s.Id)!;
        }

        /// <summary>Déplacement manuel de A de 10 mm vers le haut ; le fil interne suit (retenue de câblage) et reçoit le numéro « 7 ».</summary>
        public void MoveA()
        {
            var a = A;
            var w = Inner;
            using var tx = T.Doc.Begin("déplacer");
            tx.Update(a with { Position = new Point2(300, 190) });
            tx.Update(w with { Number = "7", Points = ValueList.Of(new Point2(300, 200), new Point2(300, 250)) });
            tx.Commit();
        }

        /// <summary>Nouvelle version : sources (X = 100) + un texte, plus les entités demandées.</summary>
        public Macro Version(string text, params EntityId[] extra)
        {
            using (var tx = T.Doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = T.Folio, Text = text, Position = new Point2(100, 50) }); tx.Commit(); }
            var ids = T.Doc.All<FolioEntity>().Where(e => e.FolioId == T.Folio && e is SymbolInstance or Wire or TextItem && Source(e)).Select(e => e.Id).Concat(extra).ToList();
            return T.Svc.Create(T.Folio, ids, new MacroDraft("bloc")).Value!;
        }

        private static bool Source(FolioEntity e) => e switch
        {
            SymbolInstance s => s.Position.X == 100,
            Wire w => w.Points[0].X == 100,
            _ => true,
        };

        public OccurrenceUpdateReport Update(Macro v) => new MacroOccurrenceService(T.Doc, T.Svc, T.Catalog).Update(v);
    }

    private static Point2 At(SymbolInstance s, MacroEnv t, int pin) => s.Transform.Apply(t.Catalog.Find(s.SymbolKey)!.ConnectionPoints[pin].Position);

    [Fact]
    public void Identity_keys_are_recorded_with_the_placement_position()
    {
        var s = new Scene();
        var occ = s.T.Doc.Get<MacroOccurrence>(s.Occurrence)!;
        occ.Keys.Should().ContainKey(MacroOccurrence.IdentityKey(s.SourceA, new Point2(300, 200)));
        MacroOccurrence.Check(occ).Should().BeNull();
        MacroOccurrence.TryParseIdentityKey("E:" + s.SourceA.Value.ToString("N") + "@1,x", out _, out _).Should().BeFalse("clé mal formée = pas d'identité");
        MacroOccurrence.TryParseIdentityKey("D:-K1#1", out _, out _).Should().BeFalse();
    }

    [Fact]
    public void Moved_symbol_keeps_its_local_offset_through_successive_updates()
    {
        var s = new Scene();
        s.MoveA();
        var report = s.Update(s.Version("v2"));
        report.Updated.Should().Be(1);
        report.Warnings.Should().Contain(w => w.EndsWith(Text.Format("p26b.update.moved", 1), StringComparison.Ordinal));
        s.A.Position.Should().Be(new Point2(300, 190), "le déplacement manuel est conservé");
        s.B.Position.Should().Be(new Point2(300, 300));
        s.Inner.Points.Should().Equal(new Point2(300, 200), new Point2(300, 250));   // fil interne raccordé à la broche déplacée
        s.Inner.Number.Should().Be("7", "numéro repris par identité malgré le tracé modifié");

        s.Update(s.Version("v3")).Updated.Should().Be(1);
        s.A.Position.Should().Be(new Point2(300, 190), "décalage mesuré depuis la position de pose, pas cumulé");
    }

    [Fact]
    public void Moved_and_linked_symbol_keeps_terminal_core_and_external_wire_even_with_a_new_contact_of_the_same_type()
    {
        var s = new Scene();
        s.MoveA();
        var a = s.A;
        var top = At(a, s.T, 0);
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(a.Id, "13") }) };
        var cable = new Cable { Id = EntityId.New(), Tag = "W9" };
        var core = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 1, From = new SymbolLink(a.Id, "14"), Wire = s.Inner.Id };
        var outside = new Wire { Id = EntityId.New(), FolioId = s.T.Folio, Points = ValueList.Of(top, new Point2(top.X + 40, top.Y)) };
        using (var tx = s.T.Doc.Begin("raccorder")) { tx.Add(strip); tx.Add(term); tx.Add(cable); tx.Add(core); tx.Add(outside); tx.Commit(); }
        s.Add(No, 100, 150, s.Tag);   // nouvelle version : un contact du même équipement au-dessus (cas B2, ambigu par la position)

        var report = s.Update(s.Version("v2"));

        report.Updated.Should().Be(1);
        report.Skipped.Should().BeEmpty();
        var newA = s.A;
        newA.Position.Should().Be(new Point2(300, 190));
        s.T.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol.Should().Be(new SymbolLink(newA.Id, "13"));
        var k = s.T.Doc.Get<CableCore>(core.Id)!;
        k.From.Should().Be(new SymbolLink(newA.Id, "14"));
        k.Wire.Should().Be(s.Inner.Id);
        At(newA, s.T, 0).Should().Be(top, "le fil extérieur reste raccordé");
        report.Warnings.Should().NotContain(w => w.Contains(Text.Format("p24.update.lostconn", 1), StringComparison.Ordinal));
        s.T.Doc.All<SymbolInstance>().Should().ContainSingle(x => x.SymbolKey == No && x.Position == new Point2(300, 150), "le nouveau contact est posé");
    }

    [Fact]
    public void Moved_symbol_survives_a_hand_deleted_sibling()
    {
        var s = new Scene();
        s.MoveA();
        var a = s.A;
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(a.Id, "13") }) };
        using (var tx = s.T.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        using (var tx = s.T.Doc.Begin("supprimer B")) { tx.Remove(s.B.Id); tx.Commit(); }

        s.Update(s.Version("v2")).Updated.Should().Be(1);

        s.A.Position.Should().Be(new Point2(300, 190));
        s.B.Position.Should().Be(new Point2(300, 300), "le contenu supprimé à la main est rejoué par la nouvelle version");
        s.T.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!.Symbol.Should().Be(s.A.Id);
    }

    [Fact]
    public void Linked_symbol_removed_from_the_new_version_refuses_the_occurrence()
    {
        var s = new Scene();
        s.MoveA();
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.A.Id, "13") }) };
        using (var tx = s.T.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        using (var tx = s.T.Doc.Begin("retirer la source")) { tx.Remove(s.SourceA); tx.Commit(); }
        var v2 = s.Version("v2");
        var before = s.T.Snapshot();

        var report = s.Update(v2);

        report.Skipped.Should().ContainSingle().Which.Reason.Should().Be(Text.Format("p26.update.reason.nomatch", 1));
        s.T.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Really_ambiguous_identity_is_still_refused()
    {
        var s = new Scene();
        var a = s.A;
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(a.Id, "13") }) };
        using (var tx = s.T.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        // nouvelle version : la source du contact ET le contact posé (issu de la même source) : deux éléments de même identité
        var v2 = s.Version("v2", a.Id);
        var before = s.T.Snapshot();

        var report = s.Update(v2);

        report.Updated.Should().Be(0);
        report.Skipped.Should().ContainSingle().Which.Reason.Should().Be(Text.Format("p26b.update.reason.ambiguous", 1));
        s.T.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Occurrence_without_identity_keys_keeps_the_positional_refusal_for_a_moved_symbol()
    {
        var s = new Scene();
        var occ = s.T.Doc.Get<MacroOccurrence>(s.Occurrence)!;
        using (var tx = s.T.Doc.Begin("ancienne occurrence"))
        {
            tx.Update(occ with { Keys = new ValueMap(occ.Keys.Where(kv => !kv.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal))) });
            tx.Commit();
        }
        s.MoveA();
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.A.Id, "13") }) };
        using (var tx = s.T.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        var v2 = s.Version("v2");
        var before = s.T.Snapshot();

        var report = s.Update(v2);

        report.Skipped.Should().ContainSingle("identité manquante et position changée : correspondance non sûre");
        s.T.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Update_with_a_moved_and_linked_symbol_is_undone_and_redone_in_one_step()
    {
        var s = new Scene();
        s.MoveA();
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.A.Id, "13") }) };
        using (var tx = s.T.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        var v2 = s.Version("v2");
        var before = s.T.Snapshot();

        s.Update(v2).Updated.Should().Be(1);
        var after = s.T.Snapshot();
        after.Should().NotBeEquivalentTo(before);

        s.T.Doc.Undo();
        s.T.Snapshot().Should().BeEquivalentTo(before);
        s.T.Doc.Redo();
        s.T.Snapshot().Should().BeEquivalentTo(after);
    }

    // ---------- revue P26b (docs/reviews/review-p26b-macros.md) : sondes en non-régression ----------

    private static SymbolInstance AddTo(MacroEnv t, string key, double x, double y, string? tag)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = key, Position = new Point2(x, y) };
        using var tx = t.Doc.Begin("s");
        tx.Add(s);
        if (tag != null) t.Tagging.AssignToComponent(new[] { s.Id }, tag); else t.Tagging.AutoTagInserted(s.Id);
        tx.Commit();
        return t.Doc.Get<SymbolInstance>(s.Id)!;
    }

    private static Terminal LinkTerminal(MacroEnv t, EntityId symbol)
    {
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(symbol, "13") }) };
        using var tx = t.Doc.Begin("borne");
        tx.Add(strip);
        tx.Add(term);
        tx.Commit();
        return term;
    }

    [Fact]
    public void B1_a_kept_wire_number_is_never_given_to_two_wires()
    {
        var t = new MacroEnv();
        AddTo(t, No, 100, 200, null);
        var w = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(100, 210), new Point2(100, 250)) };
        using (var tx = t.Doc.Begin("w")) { tx.Add(w); tx.Commit(); }
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var ow = t.Doc.All<Wire>().Single(x => x.Points[0].X == 300);
        using (var tx = t.Doc.Begin("n")) { tx.Update(ow with { Number = "7", NumberLocked = true }); tx.Commit(); }
        using (var tx = t.Doc.Begin("src"))
        {
            tx.Update(t.Doc.Get<Wire>(w.Id)! with { Points = ValueList.Of(new Point2(100, 260), new Point2(100, 290)) });   // même fil retracé
            tx.Add(new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(100, 210), new Point2(100, 250)) });   // nouveau fil à l'ancien tracé
            tx.Commit();
        }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => e is SymbolInstance s ? s.Position.X == 100 : e is Wire x && x.Points[0].X == 100).Select(e => e.Id).ToList(),
            new MacroDraft("m")).Value!;

        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2).Updated.Should().Be(1);

        var seven = t.Doc.All<Wire>().Where(x => x.Number == "7").ToList();
        seven.Should().ContainSingle("un numéro conservé ne va qu'à un seul fil");
        seven[0].Points.Should().Equal(new Point2(300, 260), new Point2(300, 290));   // par identité : le fil retracé
    }

    [Fact]
    public void M1_version_made_from_the_moved_occurrence_itself_neither_moves_twice_nor_jumps()
    {
        var t = new MacroEnv();
        var coil = AddTo(t, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddTo(t, No, 100, 200, tag);
        AddTo(t, No, 100, 300, tag);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var a = t.Doc.All<SymbolInstance>().Single(s => s.Position == new Point2(300, 200));
        using (var tx = t.Doc.Begin("mv")) { tx.Update(a with { Position = new Point2(300, 190) }); tx.Commit(); }
        var occIds = t.Doc.All<MacroOccurrence>().Single().Content.ToHashSet();
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => occIds.Contains(e.Id)).Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        report.Updated.Should().Be(1);
        var occ = t.Doc.All<MacroOccurrence>().Single();
        var syms = occ.Content.Select(t.Doc.Get).OfType<SymbolInstance>().OrderBy(s => s.Position.Y).Select(s => s.Position).ToList();
        syms.Should().Equal(new Point2(300, 100), new Point2(300, 190), new Point2(300, 300));
        report.Warnings.Should().NotContain(w => w.EndsWith(Text.Format("p26b.update.moved", 1), StringComparison.Ordinal));
    }

    [Fact]
    public void Version_made_from_one_occurrence_updates_another_one_by_identity_without_jumping()
    {
        var t = new MacroEnv();
        var coil = AddTo(t, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddTo(t, No, 100, 200, tag);
        AddTo(t, No, 100, 300, tag);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var first = t.Doc.All<MacroOccurrence>().Single();
        t.Svc.Insert(v1, t.Folio, new Vector2(400, 0), 0, false, link: true).Ok.Should().BeTrue();
        var a2 = t.Doc.All<SymbolInstance>().Single(s => s.Position == new Point2(500, 200));
        var term = LinkTerminal(t, a2.Id);
        // nouvelle version prise sur la PREMIÈRE occurrence, avec un contact ajouté au-dessus (même type, même équipement)
        var added = AddTo(t, No, 300, 150, t.Doc.All<SymbolInstance>().Single(s => s.Position == new Point2(300, 200)).Tag);
        var v2 = t.Svc.Create(t.Folio, first.Content.Append(added.Id).Where(id => t.Doc.Get(id) is FolioEntity).ToList(), new MacroDraft("bloc")).Value!;
        using (var tx = t.Doc.Begin("brouillon")) { tx.Remove(added.Id); tx.Commit(); }   // contact d'essai : il est maintenant dans la macro

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        report.Updated.Should().Be(2);
        var linked = t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!;
        t.Doc.Get<SymbolInstance>(linked.Symbol)!.Position.Should().Be(new Point2(500, 200), "identité via l'occurrence source, pas le rang");
        t.Doc.All<SymbolInstance>().Count(s => s.SymbolKey == No && s.Position.X == 500).Should().Be(3);
        t.Doc.All<SymbolInstance>().Should().Contain(s => s.Position == new Point2(500, 150), "la seconde occurrence reste à sa place (pas de saut de +200)");
    }

    private static (MacroEnv T, Macro Duo2, Terminal Term) Composite(bool stripIdentity)
    {
        var t = new MacroEnv();
        AddTo(t, No, 100, 200, null);
        var m = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("un")).Value!;
        t.Svc.Insert(m, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        t.Svc.Insert(m, t.Folio, new Vector2(300, 0), 0, false, link: true).Ok.Should().BeTrue();
        var duoSel = t.Doc.All<SymbolInstance>().Where(s => s.Position.X >= 290).Select(s => s.Id).ToList();
        var duo = t.Svc.Create(t.Folio, duoSel, new MacroDraft("duo")).Value!;
        t.Svc.Insert(duo, t.Folio, new Vector2(0, 200), 0, false, link: true).Ok.Should().BeTrue();
        if (stripIdentity)
            using (var tx = t.Doc.Begin("strip"))
            {
                foreach (var o in t.Doc.All<MacroOccurrence>().ToList())
                    tx.Update(o with { Keys = new ValueMap(o.Keys.Where(kv => !kv.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal))) });
                tx.Commit();
            }
        var duoOcc = t.Doc.All<MacroOccurrence>().Single(o => o.Macro == "duo");
        var target = duoOcc.Content.Select(t.Doc.Get).OfType<SymbolInstance>().OrderBy(s => s.Position.X).First();
        var term = LinkTerminal(t, target.Id);
        using (var tx = t.Doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(300, 50) }); tx.Commit(); }
        var duo2 = t.Svc.Create(t.Folio, duoSel.Concat(t.Doc.All<TextItem>().Select(x => x.Id)).ToList(), new MacroDraft("duo")).Value!;
        return (t, duo2, term);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void M2_composite_macro_built_from_two_occurrences_of_one_macro_is_updated(bool stripIdentity)
    {
        var (t, duo2, term) = Composite(stripIdentity);
        var target = t.Doc.Get<SymbolInstance>(t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!.Symbol)!.Position;

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(duo2);

        report.Updated.Should().Be(1);
        report.Skipped.Should().BeEmpty();
        t.Doc.Get<SymbolInstance>(t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!.Symbol)!.Position.Should().Be(target);
    }

    [Fact]
    public void M4_occurrence_moved_as_a_whole_is_replayed_at_its_new_place_with_its_texts()
    {
        var t = new MacroEnv();
        AddTo(t, No, 100, 200, null);
        using (var tx = t.Doc.Begin("t")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "lbl", Position = new Point2(100, 180) }); tx.Commit(); }
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        using (var tx = t.Doc.Begin("mv"))
        {
            foreach (var e in occ.Content.Select(t.Doc.Get))
                tx.Update(e switch { SymbolInstance s => s with { Position = new Point2(s.Position.X + 50, s.Position.Y) }, TextItem x => x with { Position = new Point2(x.Position.X + 50, x.Position.Y) }, _ => e! });
            tx.Commit();
        }
        using (var tx = t.Doc.Begin("t2")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "x", Position = new Point2(100, 170) }); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => e switch { SymbolInstance s => s.Position.X == 100, TextItem x => x.Position.X == 100, _ => false })
            .Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        report.Updated.Should().Be(1);
        report.Warnings.Should().Contain(w => w.EndsWith(Text.Get("p26b.update.movedwhole"), StringComparison.Ordinal));
        var now = t.Doc.All<MacroOccurrence>().Single();
        now.Offset.Should().Be(new Point2(250, 0));
        var placed = now.Content.Select(t.Doc.Get).OfType<FolioEntity>().ToList();
        placed.OfType<SymbolInstance>().Single().Position.Should().Be(new Point2(350, 200));
        placed.OfType<TextItem>().Select(x => x.Position).Should().BeEquivalentTo(new[] { new Point2(350, 180), new Point2(350, 170) });
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Rotated_and_mirrored_occurrence_keeps_a_moved_linked_symbol(int turns, bool mirror)
    {
        var t = new MacroEnv();
        var coil = AddTo(t, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddTo(t, No, 100, 200, tag);
        AddTo(t, No, 100, 300, tag);
        var sources = t.Doc.All<FolioEntity>().Select(e => e.Id).ToHashSet();
        var v1 = t.Svc.Create(t.Folio, sources, new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(300, 300), turns, mirror, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        var placed = occ.Content.Select(t.Doc.Get).OfType<SymbolInstance>().Where(s => s.SymbolKey == No).OrderBy(s => s.Id.Value).ToList();
        var a = placed[0];
        var other = placed[1].Position;
        var target = new Point2(a.Position.X + 10, a.Position.Y + 5);
        using (var tx = t.Doc.Begin("mv")) { tx.Update(a with { Position = target }); tx.Commit(); }
        var term = LinkTerminal(t, a.Id);
        using (var tx = t.Doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(100, 50) }); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => sources.Contains(e.Id) || e is TextItem).Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        report.Updated.Should().Be(1);
        var linked = t.Doc.Get<SymbolInstance>(t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!.Symbol)!;
        linked.Position.Should().Be(target);
        t.Doc.All<SymbolInstance>().Should().Contain(s => s.SymbolKey == No && s.Position == other, "le voisin non déplacé reste à la pose");
        report.Warnings.Should().Contain(w => w.EndsWith(Text.Format("p26b.update.moved", 1), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public void Version_taken_from_a_rotated_or_mirrored_occurrence_is_replayed_as_is_with_a_frame_note(int turns, bool mirror)
    {
        var t = new MacroEnv();
        AddTo(t, No, 100, 200, null);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(300, 300), turns, mirror, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        using (var tx = t.Doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(150, 50) }); tx.Commit(); }
        var ids = occ.Content.Where(id => t.Doc.Get(id) is FolioEntity).Concat(t.Doc.All<TextItem>().Select(x => x.Id)).ToList();
        var v2 = t.Svc.Create(t.Folio, ids, new MacroDraft("m")).Value!;
        var before = t.Snapshot();

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        report.Updated.Should().Be(1);
        report.Warnings.Should().Contain(w => w.EndsWith(Text.Get("p26b.update.frame"), StringComparison.Ordinal));
        t.Doc.Undo();
        t.Snapshot().Should().BeEquivalentTo(before);
    }

    // ---------- contre-relecture P26b : sondes en non-régression ----------

    private static (Point2 Top, Point2 Bottom) PinsOf(MacroEnv t, SymbolInstance s)
    {
        var ps = t.Catalog.Find(s.SymbolKey)!.ConnectionPoints.Select(p => s.Transform.Apply(p.Position)).OrderBy(p => p.Y).ToList();
        return (ps[0], ps[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void M_CR1_two_wires_of_the_same_potential_keep_the_same_locked_number(bool stripIdentity)
    {
        var t = new MacroEnv();
        var c = AddTo(t, No, 100, 200, null);
        var (_, bot) = PinsOf(t, c);
        var w1 = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(bot, new Point2(bot.X, bot.Y + 40)) };
        var w2 = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(bot.X, bot.Y + 40), new Point2(bot.X + 60, bot.Y + 40)) };
        using (var tx = t.Doc.Begin("w")) { tx.Add(w1); tx.Add(w2); tx.Commit(); }
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        using (var tx = t.Doc.Begin("n"))
        {
            foreach (var ow in occ.Content.Select(t.Doc.Get).OfType<Wire>()) tx.Update(ow with { Number = "7", NumberLocked = true });
            if (stripIdentity) tx.Update(occ with { Keys = new ValueMap(occ.Keys.Where(kv => !kv.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal))) });
            tx.Commit();
        }
        using (var tx = t.Doc.Begin("t")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(100, 50) }); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => e.Id == c.Id || e.Id == w1.Id || e.Id == w2.Id || e is TextItem).Select(e => e.Id).ToList(),
            new MacroDraft("m")).Value!;

        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2).Updated.Should().Be(1);

        var wires = t.Doc.All<MacroOccurrence>().Single().Content.Select(t.Doc.Get).OfType<Wire>().ToList();
        wires.Should().HaveCount(2).And.OnlyContain(x => x.Number == "7" && x.NumberLocked);
    }

    [Fact]
    public void M_CR2_single_moved_symbol_keeps_the_external_connection_of_its_stretched_wire()
    {
        var t = new MacroEnv();
        var c = AddTo(t, No, 100, 200, null);
        var (_, bot) = PinsOf(t, c);
        var w = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(bot, new Point2(bot.X, bot.Y + 40)) };
        using (var tx = t.Doc.Begin("w")) { tx.Add(w); tx.Commit(); }
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        var ow = occ.Content.Select(t.Doc.Get).OfType<Wire>().Single();
        var os = occ.Content.Select(t.Doc.Get).OfType<SymbolInstance>().Single();
        var far = ow.Points[^1];
        using (var tx = t.Doc.Begin("ext")) { tx.Add(new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(far, new Point2(far.X + 100, far.Y)) }); tx.Commit(); }
        using (var tx = t.Doc.Begin("mv"))
        {
            tx.Update(os with { Position = new Point2(os.Position.X, os.Position.Y - 10) });
            tx.Update(ow with { Points = ValueList.Of(new Point2(ow.Points[0].X, ow.Points[0].Y - 10), far) });
            tx.Commit();
        }
        using (var tx = t.Doc.Begin("t")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(100, 50) }); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => e.Id == c.Id || e.Id == w.Id || e is TextItem).Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;

        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        report.Updated.Should().Be(1);
        report.Warnings.Should().NotContain(x => x.EndsWith(Text.Get("p26b.update.movedwhole"), StringComparison.Ordinal));
        report.Warnings.Should().NotContain(x => x.EndsWith(Text.Format("p24.update.lostconn", 1), StringComparison.Ordinal));
        var now = t.Doc.All<MacroOccurrence>().Single();
        now.Offset.Should().Be(new Point2(200, 0));
        var nw = now.Content.Select(t.Doc.Get).OfType<Wire>().Single();
        nw.Points[^1].Should().Be(far, "l'extrémité raccordée à l'extérieur reste en place");
        nw.Points[0].Should().Be(PinsOf(t, now.Content.Select(t.Doc.Get).OfType<SymbolInstance>().Single()).Bottom, "le fil suit la broche déplacée");
    }

    [Fact]
    public void M_CR2_all_symbols_moved_alike_but_wire_stretched_to_a_fixed_point_is_not_a_whole_move()
    {
        var t = new MacroEnv();
        var c1 = AddTo(t, No, 100, 200, null);
        var c2 = AddTo(t, No, 140, 200, null);
        var (_, b1) = PinsOf(t, c1);
        var w = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(b1, new Point2(b1.X, b1.Y + 40)) };
        using (var tx = t.Doc.Begin("w")) { tx.Add(w); tx.Commit(); }
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        var ow = occ.Content.Select(t.Doc.Get).OfType<Wire>().Single();
        var far = ow.Points[^1];
        using (var tx = t.Doc.Begin("ext")) { tx.Add(new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(far, new Point2(far.X + 100, far.Y)) }); tx.Commit(); }
        using (var tx = t.Doc.Begin("mv"))
        {
            foreach (var s in occ.Content.Select(t.Doc.Get).OfType<SymbolInstance>()) tx.Update(s with { Position = new Point2(s.Position.X, s.Position.Y - 10) });
            tx.Update(ow with { Points = ValueList.Of(new Point2(ow.Points[0].X, ow.Points[0].Y - 10), far) });
            tx.Commit();
        }
        using (var tx = t.Doc.Begin("t")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(100, 50) }); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => e.Id == c1.Id || e.Id == c2.Id || e.Id == w.Id || e is TextItem).Select(e => e.Id).ToList(),
            new MacroDraft("m")).Value!;

        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2).Updated.Should().Be(1);

        var nw = t.Doc.All<MacroOccurrence>().Single().Content.Select(t.Doc.Get).OfType<Wire>().Single();
        nw.Points[^1].Should().Be(far);
    }

    [Fact]
    public void M1_self_version_keeps_absolute_positions_over_two_updates()
    {
        var t = new MacroEnv();
        var coil = AddTo(t, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddTo(t, No, 100, 200, tag);
        AddTo(t, No, 100, 300, tag);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var a = t.Doc.All<SymbolInstance>().Single(s => s.Position == new Point2(300, 200));
        using (var tx = t.Doc.Begin("mv")) { tx.Update(a with { Position = new Point2(300, 190) }); tx.Commit(); }
        List<string> Positions() => t.Doc.All<MacroOccurrence>().Single().Content.Select(t.Doc.Get).OfType<SymbolInstance>()
            .Select(s => s.SymbolKey + s.Position).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var before = Positions();
        var occIds = t.Doc.All<MacroOccurrence>().Single().Content.ToHashSet();
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => occIds.Contains(e.Id)).Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2).Updated.Should().Be(1);
        Positions().Should().Equal(before);

        using (var tx = t.Doc.Begin("t")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v3", Position = new Point2(5, 5) }); tx.Commit(); }
        var ids3 = t.Doc.All<MacroOccurrence>().Single().Content.Concat(t.Doc.All<TextItem>().Where(x => x.Text == "v3").Select(x => x.Id)).Where(i => t.Doc.Get(i) is FolioEntity).ToList();
        var v3 = t.Svc.Create(t.Folio, ids3, new MacroDraft("bloc")).Value!;
        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v3).Updated.Should().Be(1);
        Positions().Should().Equal(before);
    }

    [Fact]
    public void M_CR3_whole_load_tolerates_an_out_of_bounds_identity_key_and_the_update_ignores_it()
    {
        var t = new MacroEnv();
        AddTo(t, No, 100, 200, null);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var o = t.Doc.All<MacroOccurrence>().Single();
        var kv = o.Keys.Single(k => k.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal) && k.Key.Contains('@'));
        var oldKey = kv.Key.Split('@')[0] + "@1500000,200";
        var patched = o with { Keys = new ValueMap(o.Keys.Where(k => k.Key != kv.Key).Append(new KeyValuePair<string, string>(oldKey, kv.Value))) };
        var list = t.Doc.Entities.Select(e => e.Id == o.Id ? patched : e).ToList();

        ProjectDocument.ValidateWhole(list);   // lecture : clé indicative, jamais de refus du projet
        t.Doc.Load(list);
        t.Doc.Get<MacroOccurrence>(o.Id)!.Keys.Should().NotContainKey(oldKey, "clé invalide écartée au chargement");
        using (var tx = t.Doc.Begin("t")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(100, 50) }); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Where(e => e is SymbolInstance s ? s.Position.X == 100 : e is TextItem).Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;

        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2).Updated.Should().Be(1);
        t.Doc.All<SymbolInstance>().Should().Contain(s => s.Position == new Point2(300, 200), "pose hors bornes ignorée : aucun décalage absurde");
        MacroOccurrence.Check(t.Doc.All<MacroOccurrence>().Single()).Should().BeNull("la mise à jour réécrit des clés valides");
    }

    [Fact]
    public void Restoring_a_revision_with_an_invalid_identity_key_drops_it_with_a_warning_and_the_occurrence_stays_editable()
    {
        var t = new MacroEnv();
        AddTo(t, No, 100, 200, null);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("m")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var o = t.Doc.All<MacroOccurrence>().Single();
        var kv = o.Keys.Single(k => k.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal) && k.Key.Contains('@'));
        var oldKey = kv.Key.Split('@')[0] + "@1500000,200";
        var patched = o with { Keys = new ValueMap(o.Keys.Where(k => k.Key != kv.Key).Append(new KeyValuePair<string, string>(oldKey, kv.Value))) };
        // révision écrite par une version antérieure (contenu lu tel quel, sans passer par la lecture du fichier projet)
        var content = t.Doc.Entities.Select(e => e.Id == o.Id ? patched : e).ToList();
        var info = new RevisionInfo(Guid.NewGuid(), "ancienne", "", DateTimeOffset.UnixEpoch, "", content.Count, "", false, null);
        var log = new RevisionLog(new[] { new RevisionEntry(info, new MemoryRevisionContent(content)) });
        var revisions = new RevisionService(t.Doc, log, new SystemClock(), () => "");

        revisions.PreviewRestore(info.Id).IsEmpty.Should().BeFalse();
        revisions.Restore(info.Id);

        revisions.LastRestoreWarnings.Should().Equal(Text.Format("p26b.read.identitydropped", 1));
        var restored = t.Doc.Get<MacroOccurrence>(o.Id)!;
        restored.Keys.Should().NotContainKey(oldKey);
        using (var tx = t.Doc.Begin("renommer")) { tx.Update(restored with { Macro = "autre" }); tx.Commit(); }   // contrôle strict à l'écriture : accepté
        t.Doc.Get<MacroOccurrence>(o.Id)!.Macro.Should().Be("autre");
    }

    [Fact]
    public void M1_check_refuses_hostile_or_foreign_identity_keys_and_parsing_is_canonical()
    {
        var s = new Scene();
        var occ = s.T.Doc.Get<MacroOccurrence>(s.Occurrence)!;
        var (key, value) = occ.Keys.First(k => k.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal) && k.Key.Contains('@'));
        var guid = key.Substring(2, 32);
        MacroOccurrence With(string k, string v) => occ with { Keys = new ValueMap(occ.Keys.Where(kv => kv.Key != key).Append(new KeyValuePair<string, string>(k, v))) };

        MacroOccurrence.Check(With("E:" + guid + "@1e308,-1e308", value)).Should().NotBeNull("position de pose hors bornes");
        MacroOccurrence.Check(With(key, EntityId.New().Value.ToString())).Should().NotBeNull("entité hors du contenu");
        MacroOccurrence.Check(With("E:" + guid + "@ 1 , 2", value)).Should().NotBeNull("forme non canonique");
        MacroOccurrence.Check(With("E:" + guid.ToUpperInvariant(), value)).Should().NotBeNull();
        MacroOccurrence.Check(With("E:" + guid + "@1,2", value)).Should().BeNull();
        foreach (var bad in new[] { "@NaN,1", "@1,Infinity", "@1,2,3", "@", "x", "@0x10,1", "@1_0,1", "@1.0,2", "@+1,2" })
            MacroOccurrence.TryParseIdentityKey("E:" + guid + bad, out _, out _).Should().BeFalse(bad);
        MacroOccurrence.TryParseIdentityKey(MacroOccurrence.IdentityKey(new EntityId(Guid.Parse(guid)), new Point2(-1.5, 0.1 + 0.2)), out _, out var p).Should().BeTrue();
        p.Should().Be(new Point2(-1.5, 0.1 + 0.2));
    }
}
