using FluentAssertions;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Macros;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Macros;
using Xunit;

namespace VoltCAD.Application.Tests;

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
        occ.Keys.Should().ContainKey(MacroService.IdentityKey(s.SourceA, new Point2(300, 200)));
        MacroOccurrence.Check(occ).Should().BeNull();
        MacroService.TryParseIdentityKey("E:" + s.SourceA.Value.ToString("N") + "@1,x", out _, out _).Should().BeFalse("clé mal formée = pas d'identité");
        MacroService.TryParseIdentityKey("D:-K1#1", out _, out _).Should().BeFalse();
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
            tx.Update(occ with { Keys = new ValueMap(occ.Keys.Where(kv => !kv.Key.StartsWith(MacroService.IdentityPrefix, StringComparison.Ordinal))) });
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
}
