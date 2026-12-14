using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Plc;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Symbols;
using LammeCAD.Application.Potentials;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Configurateur d'automate : cartes par référence, mnémoniques, application en une étape, reconfiguration sans perte.</summary>
public class PlcConfiguratorTests
{
    private static readonly InMemoryArticleCatalog Articles = new(new[]
    {
        new Article { Reference = "DEMO-DDI16", Family = "Automate", Designation = "Module 16 entrées TOR 24 V", Characteristics = ValueMap.Empty.With("Entrées TOR", "16") },
        new Article { Reference = "DEMO-AMI4", Family = "Automate", Designation = "Module 4 entrées analogiques" },
    });

    private static PlcConfigurator Open(ProjectDocument doc, EntityId? plc = null) =>
        new(doc, new InMemorySymbolCatalog(), () => Articles, new PlcTemplateLibrary(), plc);

    [Fact]
    public void Cards_are_completed_from_their_reference_and_unknown_ones_need_channels()
    {
        var c = Open(new ProjectDocument());
        c.Tag.Should().Be("A1");
        c.AddCard("demo-ddi16").Should().Match<PlcCardRow>(r => r.Channels == "DI16" && r.Designation == "Module 16 entrées TOR 24 V" && r.Slot == 1);
        c.AddCard("DEMO-AMI4").Channels.Should().Be("AI4", "déduit de la désignation");
        var unknown = c.AddCard("INCONNUE-1");
        unknown.Channels.Should().BeEmpty();
        unknown.Slot.Should().Be(3);
        c.Lookup("INCONNUE-1").Should().BeNull();
        unknown.Channels = "DX8";
        c.Error.Should().Contain("Emplacement 3");
        unknown.Channels = "DO8";
        c.Error.Should().BeNull();
    }

    [Fact]
    public void Apply_writes_plc_cards_names_addresses_and_sheets_in_one_undo_step_and_reconfiguration_keeps_names()
    {
        var doc = new ProjectDocument();
        var c = Open(doc);
        c.CpuReference = "DEMO-CPU";
        c.AddCard("DEMO-DDI16");
        c.AddCard("SORTIES").Channels = "DO8";
        c.RefreshChannels();
        c.Channels.Should().HaveCount(24);
        c.Channels[0].Address.Should().Be("%IX0.0", "adresses calculées avant application");
        c.Channels[0].Mnemonic = "DCY";
        c.Channels[0].Comment = "Départ cycle";
        c.Channels.Single(x => x.Type == IoType.DO && x.Channel == 2).Mnemonic = "KM1";
        int steps = doc.UndoHistory.Count;

        var plc = c.Apply();
        doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
        plc.Attributes[PlcConfiguration.CpuReferenceKey].Should().Be("DEMO-CPU");
        doc.All<IoModule>().Select(m => m.ArticleRef).Should().BeEquivalentTo("DEMO-DDI16", "SORTIES");
        var dcy = doc.All<IoPoint>().Single(p => p.Signal == "DCY");
        dcy.Comment.Should().Be("Départ cycle");
        dcy.Address.Should().Be("%IX0.0");
        doc.All<IoPoint>().Single(p => p.Signal == "KM1").Address.Should().Be("%QX0.2");
        doc.Folios.Should().HaveCount(3, "configuration + 2 cartes");
        doc.All<SymbolInstance>().Should().HaveCount(2);
        dcy.Symbol.Should().NotBeNull();

        // reconfiguration : carte de sorties ramenée à 4 voies, mnémoniques conservés
        var again = Open(doc, plc.Id);
        again.Cards.Should().HaveCount(2);
        again.Channels.Single(x => x.Mnemonic == "DCY").Comment.Should().Be("Départ cycle");
        again.Cards[1].Channels = "DO4";
        again.RefreshChannels();
        again.Channels.Single(x => x.Mnemonic == "KM1").Address.Should().Be("%QX0.2");
        var wiredSymbol = dcy.Symbol!.Symbol;
        again.Apply();
        doc.All<IoPoint>().Count(p => p.Type == IoType.DO).Should().Be(4);
        doc.All<IoPoint>().Single(p => p.Signal == "DCY").Id.Should().Be(dcy.Id, "voie conservée : liens et câblage intacts");
        doc.Get<SymbolInstance>(wiredSymbol).Should().NotBeNull();

        doc.Undo();
        doc.All<IoPoint>().Count(p => p.Type == IoType.DO).Should().Be(8);
        doc.Undo();
        doc.All<PlcDevice>().Should().BeEmpty();
        doc.Folios.Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_names_slots_and_tags_are_refused()
    {
        var doc = new ProjectDocument();
        var c = Open(doc);
        c.AddCard("DEMO-DDI16");
        c.RefreshChannels();
        c.Channels[0].Mnemonic = "X"; c.Channels[1].Mnemonic = "X";
        c.Error.Should().Contain("« X »");
        c.Channels[1].Mnemonic = "Y";
        c.AddCard().Slot = 1;
        c.Error.Should().Contain("Emplacement 1");
        c.Cards.RemoveAt(1);
        c.Apply();
        var second = Open(doc);
        second.Tag = "A1";
        second.AddCard().Channels = "DI8";
        second.Error.Should().Contain("existe déjà");
    }

    private static (ProjectDocument Doc, ISymbolCatalog Catalog, PlcDevice Plc) Configured(string channels = "DI8", string reference = "")
    {
        var doc = new ProjectDocument();
        var catalog = RealSymbols.FullIec();
        var c = new PlcConfigurator(doc, catalog, () => Articles, new PlcTemplateLibrary(), null);
        var card = c.AddCard(reference);
        card.Channels = channels;
        c.RefreshChannels();
        c.Channels[0].Mnemonic = "DCY";
        return (doc, catalog, c.Apply());
    }

    [Fact]
    public void Channel_symbols_are_project_content_and_reserve_channels_are_not_anomalies()
    {
        var (doc, catalog, _) = Configured();
        var sym = doc.All<SymbolInstance>().Should().ContainSingle(s => s.SymbolKey == PlcCardFolios.InputSymbol).Subject;
        GeneratedContent.IsGenerated(sym).Should().BeFalse("vu par la vérification, les rapports et la recherche");
        sym.Layer.Should().Be(PlcCardFolios.SymbolLayer);
        PlcAddressing.Check(doc.Entities.ToList(), catalog).Should().BeEmpty("symbole présent ; les 7 voies sans mnémonique sont des réserves");
        doc.Folios.Select(f => f.Title).Should().Contain("Automate A1 — Carte 1 : DI8", "sans référence : les voies, jamais « : » dans le vide");
    }

    [Fact]
    public void A_moved_channel_symbol_keeps_its_position_when_the_plc_is_reconfigured()
    {
        var (doc, catalog, plc) = Configured();
        var sym = doc.All<SymbolInstance>().Single(s => s.SymbolKey == PlcCardFolios.InputSymbol);
        using (var tx = doc.Begin("déplacer"))
        {
            tx.Update(sym with { Position = new Point2(sym.Position.X, sym.Position.Y - 30) });
            tx.Commit();
        }
        var again = new PlcConfigurator(doc, catalog, () => Articles, new PlcTemplateLibrary(), plc.Id) { Tag = "A9" };
        again.RefreshChannels();
        again.Apply();
        var after = doc.Get<SymbolInstance>(sym.Id)!;
        after.Position.Y.Should().Be(sym.Position.Y - 30);
        after.Tag.Should().Be("A9");
    }

    [Fact]
    public void Removing_the_plc_removes_its_drawn_sheets_and_channel_symbols_in_one_undoable_step()
    {
        var (doc, catalog, plc) = Configured();
        var svc = new PlcService(doc, catalog, new PotentialService(doc, catalog), new PlcTemplateLibrary());
        svc.GenerateFolios(plc.Id);
        int folios = doc.Folios.Count();
        doc.Folios.Count(f => f.Kind == FolioKind.Plc).Should().BeGreaterThan(2);

        svc.RemovePlc(plc.Id);
        doc.Folios.Should().NotContain(f => f.Kind == FolioKind.Plc);
        doc.All<SymbolInstance>().Should().BeEmpty();
        doc.All<FolioEntity>().Should().NotContain(e => GeneratedContent.IsGenerated(e));

        doc.Undo();
        doc.Folios.Count().Should().Be(folios);
        doc.All<PlcDevice>().Should().ContainSingle();
    }

    [Fact]
    public void Cards_on_an_extension_rack_keep_their_rack_names_and_reach_the_bill_of_materials()
    {
        var doc = new ProjectDocument();
        var c = Open(doc);
        c.AddCard("DEMO-DDI16");
        var ext = c.AddCard("DEMO-DDI16");
        ext.Rack = 1; ext.Slot = 1;
        c.RefreshChannels();
        c.Error.Should().BeNull("même emplacement sur deux châssis différents");
        c.Channels.Where(x => x.Rack == 1).Should().HaveCount(16);
        c.Channels.First(x => x.Rack == 1).Card.Should().StartWith("1.1");
        c.Channels.First(x => x.Rack == 1).Mnemonic = "EXT0";
        var plc = c.Apply();

        var modules = doc.All<IoModule>().Where(m => m.PlcId == plc.Id).ToList();
        modules.Select(m => (m.Rack, m.Slot)).Should().BeEquivalentTo(new[] { (0, 1), (1, 1) });
        var again = Open(doc, plc.Id);
        again.Cards.Should().Contain(r => r.Rack == 1 && r.Slot == 1 && r.Position == "1.1");
        again.Channels.Single(x => x.Rack == 1 && x.Channel == 0).Mnemonic.Should().Be("EXT0");

        var bom = BomBuilder.Build(doc.Entities, new InMemorySymbolCatalog(), Articles);
        bom.Lines.Single(l => l.Reference == "DEMO-DDI16").Quantity.Should().Be(2, "les cartes entrent dans la nomenclature");
        bom.Lines.Single(l => l.Reference == "DEMO-DDI16").Tags.Should().Contain("A1:R1S1");

        var dup = Open(doc, plc.Id);
        dup.Cards[1].Rack = 0;
        dup.Error.Should().Contain("1", "deux cartes au même emplacement du même châssis");
        dup.Cards[1].Rack = -1;
        dup.Error.Should().Contain("Châssis -1");
    }
}
