using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using LammeCAD.Application.Macros;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Blocs et macros rangés par base : ce qui est proposé suit les bases actives du projet.</summary>
[Collection("MainWindow")]
public class BaseContentUiTests
{
    private const string Breaker = "iec.prot.breaker3p";
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(Iec.Value);
        return vm;
    }

    private static void Draw(MainViewModel vm, string text = "K1", string? symbol = null)
    {
        var f = vm.ActiveFolio!.FolioId;
        FolioEntity e = symbol == null
            ? new TextItem { Id = EntityId.New(), FolioId = f, Position = new Point2(20, 20), Text = text }
            : new SymbolInstance { Id = EntityId.New(), FolioId = f, Position = new Point2(100, 100), SymbolKey = symbol, Tag = "Q1" };
        using (var tx = vm.Doc.Begin("init")) { tx.Add(e); tx.Commit(); }
        vm.ActiveFolio!.Selection.Set(new[] { e.Id });
    }

    private static SymbolBaseRow Create(SymbolBasesViewModel bases, string name)
    {
        bases.Create(name).Should().BeTrue(bases.Status);
        return bases.Selected;
    }

    private static string TextOf(MainViewModel vm, string block) =>
        vm.BlockEntries().Where(e => e.Entry.Header.Name == block).Select(e => vm.BlocksOf(e.Base).Load(block).Value!.Fragment.Items.OfType<TextItem>().Single().Text).Single();

    [Fact]
    public void New_blocks_and_macros_go_to_the_working_base_and_follow_the_active_bases()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        Draw(vm);
        vm.Registry.Execute("block.create", new BlockCreateArgs("Ancien")).Should().BeTrue();
        File.Exists(Path.Combine(rig.Root, "blocks", "Ancien.vblock")).Should().BeTrue("la base personnelle garde le dossier historique");

        var bases = new SymbolBasesViewModel(vm);
        var id = Create(bases, "Pompes").Id;
        vm.Registry.Execute("block.create", new BlockCreateArgs("Départ"));
        vm.Registry.Execute("macro.create", new MacroCreateArgs("Cycle"));
        var b = vm.UserBases.Single(x => x.Id == id);
        Directory.GetFiles(Path.Combine(b.Directory, SymbolBaseRegistry.BlocksFolder), "*.vblock").Should().ContainSingle();
        Directory.GetFiles(Path.Combine(b.Directory, SymbolBaseRegistry.MacrosFolder), "*.vmacro").Should().ContainSingle();
        vm.BlockEntries().Select(e => e.Entry.Header.Name).Should().BeEquivalentTo("Ancien", "Départ");
        vm.Macros.Items.Should().Contain(i => i.Name == "Cycle" && i.BaseName == "Pompes");

        bases.SetActive(id, false).Should().BeTrue();
        vm.BlockEntries().Select(e => e.Entry.Header.Name).Should().Equal("Ancien");
        vm.Macros.Items.Should().NotContain(i => i.Name == "Cycle");
        vm.Doc.Undo();
        vm.BlockEntries().Should().HaveCount(2);
        vm.Macros.Items.Should().Contain(i => i.Name == "Cycle");
    }

    [Fact]
    public void Starter_macros_follow_the_shipped_iec_base()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Macros.Items.Should().Contain(i => i.IsStarter);
        new SymbolBasesViewModel(vm).SetActive(ProjectSymbolBases.ShippedId(SymbolStandard.Iec), false).Should().BeTrue();
        vm.Macros.Items.Should().NotContain(i => i.IsStarter);
    }

    [Fact]
    public void With_the_same_name_the_highest_base_wins_and_file_actions_reach_its_own_file()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        Draw(vm, "perso");
        vm.Registry.Execute("block.create", new BlockCreateArgs("Cadre"));
        var bases = new SymbolBasesViewModel(vm);
        var id = Create(bases, "Pompes").Id;
        Draw(vm, "pompes");
        vm.Registry.Execute("block.create", new BlockCreateArgs("Cadre", BaseId: id)).Should().BeTrue();
        TextOf(vm, "Cadre").Should().Be("perso", "la base personnelle est au-dessus");
        for (int i = 0; i < 10 && bases.Move(id, -1); i++) { }
        TextOf(vm, "Cadre").Should().Be("pompes");

        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Delete, "Cadre", "", true));
        TextOf(vm, "Cadre").Should().Be("perso", "seul le bloc de la base prioritaire est supprimé");
    }

    [Fact]
    public void The_creation_form_offers_the_base_only_when_there_is_a_choice()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var seen = new List<IReadOnlyList<FormField>>();
        string? pick = null;
        ui.FormEdit = fields =>
        {
            seen.Add(fields);
            fields[0].Text = "Bloc " + seen.Count;
            if (pick != null) fields[^1].Text = pick;
        };
        Draw(vm);
        vm.Registry.Execute("block.create");
        var bases = new SymbolBasesViewModel(vm);
        Create(bases, "Pompes");
        pick = vm.UserBases.Single(b => b.IsPersonal).Name;
        vm.Registry.Execute("block.create");
        seen[1].Should().HaveCount(seen[0].Count + 1);
        seen[1][^1].Choices.Should().BeEquivalentTo(pick, "Pompes");
        vm.BlocksOf(vm.UserBases.Single(b => b.IsPersonal)).List().Select(e => e.Header.Name).Should().BeEquivalentTo("Bloc 1", "Bloc 2");
    }

    [Fact]
    public void The_bases_window_copies_moves_renames_compares_and_deletes_blocks_and_macros()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = true };
        var vm = Vm(rig, ui);
        Draw(vm);
        vm.Registry.Execute("block.create", new BlockCreateArgs("Cadre", "Plans"));
        var bases = new SymbolBasesViewModel(vm) { Kind = BaseContentKind.Blocks };
        var id = Create(bases, "Pompes").Id;
        bases.Symbols.Should().BeEmpty();
        bases.Select(ProjectSymbolBases.Personal);
        bases.Symbols.Should().ContainSingle(s => s.Name == "Cadre" && s.Detail.StartsWith("Plans"));
        bases.CopyTo(id, new[] { "Cadre" }).Should().BeTrue(bases.Status);
        bases.Compare(id);
        bases.Symbols.Should().BeEmpty("deux copies d'un même bloc sont identiques");
        bases.Compare(null);
        bases.RenameItem("Cadre", "Cadre A3").Should().BeTrue(bases.Status);
        bases.Compare(id);
        bases.Symbols.Select(s => s.Name).Should().BeEquivalentTo("Cadre", "Cadre A3");
        bases.Compare(null);
        bases.CopyTo(id, new[] { "Cadre A3" }, move: true).Should().BeTrue(bases.Status);
        bases.Symbols.Should().BeEmpty();
        bases.Select(id);
        bases.Symbols.Should().HaveCount(2);
        var folder = Directory.CreateDirectory(Path.Combine(rig.Root, "sortie")).FullName;
        bases.Export(folder).Should().BeTrue(bases.Status);
        Directory.GetFiles(folder, "*.vblock").Should().HaveCount(2);
        bases.Delete(new[] { "Cadre", "Cadre A3" }).Should().BeTrue(bases.Status);
        bases.Import(Directory.GetFiles(folder, "*.vblock")[0]).Should().BeTrue(bases.Status);
        bases.Symbols.Should().ContainSingle();

        // macros de départ : en lecture seule, mais copiables pour être modifiées
        bases.Kind = BaseContentKind.Macros;
        bases.Select(ProjectSymbolBases.ShippedId(SymbolStandard.Iec));
        bases.Symbols.Should().HaveCount(StarterMacros.All.Count);
        bases.Delete(new[] { StarterMacros.StartStop }).Should().BeFalse();
        bases.CopyTo(id, new[] { StarterMacros.StartStop }).Should().BeTrue(bases.Status);
        vm.IsStarterMacro(StarterMacros.StartStop).Should().BeFalse("la copie de la base la remplace dans la liste");
    }

    [Fact]
    public void A_block_takes_the_user_symbols_it_needs_to_the_other_base()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var personal = vm.UserBases.Single(b => b.IsPersonal);
        var mine = UserSymbolFactory.Copy(Iec.Value.Find(Breaker)!, _ => false) with { Key = "user.maison", Name = "Maison" };
        vm.SymbolBases.Store(personal).Save(mine, false).Should().BeNull();
        vm.RefreshUserSymbols();
        Draw(vm, symbol: "user.maison");
        vm.Registry.Execute("block.create", new BlockCreateArgs("Départ"));
        var bases = new SymbolBasesViewModel(vm) { Kind = BaseContentKind.Blocks };
        var id = Create(bases, "Pompes").Id;
        bases.Select(ProjectSymbolBases.Personal);
        bases.CopyTo(id, new[] { "Départ" }).Should().BeTrue(bases.Status);
        vm.SymbolBases.Store(vm.UserBases.Single(b => b.Id == id)).List().Should().ContainSingle(d => d.Key == "user.maison");
    }

    [Fact]
    public void Inserting_from_an_inactive_base_activates_it_first()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        Draw(vm);
        var bases = new SymbolBasesViewModel(vm) { Kind = BaseContentKind.Blocks };
        var id = Create(bases, "Pompes").Id;
        vm.Registry.Execute("block.create", new BlockCreateArgs("Cadre"));
        bases.SetActive(id, false);

        bases.Select(id);
        bases.Insert("Cadre");
        bases.Selected.IsActive.Should().BeTrue();
        vm.ActiveFolio!.Tool.Should().BeOfType<LammeCAD.Application.Tools.PasteTool>();
    }

    [Fact]
    public void The_window_switches_between_symbols_blocks_and_macros() => StaHost.Run(() =>
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        Draw(vm);
        vm.Registry.Execute("block.create", new BlockCreateArgs("Cadre"));
        var w = new SymbolBasesWindow(new SymbolBasesViewModel(vm)) { ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000 };
        w.Show();
        try
        {
            w.Kinds.Children.OfType<RadioButton>().Should().HaveCount(3);
            ((RadioButton)w.Kinds.Children[1]).IsChecked = true;
            w.SymbolList.Items.OfType<BaseSymbolRow>().Select(r => r.Name).Should().Equal("Cadre");
            ((BaseSymbolRow)w.SymbolList.Items[0]!).Thumbnail.Should().NotBeNull();
            ((RadioButton)w.Kinds.Children[1]).IsChecked.Should().BeTrue();
            ((RadioButton)w.Kinds.Children[2]).IsChecked = true;
            w.SymbolList.Items.Count.Should().Be(0);
        }
        finally { w.Close(); }
        return true;
    });
}
