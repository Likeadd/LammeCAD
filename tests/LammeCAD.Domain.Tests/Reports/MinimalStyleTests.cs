using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>Style F « minimal » : cartouche intégré et mise en page des folios générés (garde, liste des folios, nomenclature) d'un projet avec palette.</summary>
public class MinimalStyleTests
{
    private sealed class EmptySource : IEndFolioSource
    {
        private static ReportTable Empty(string key) => new(key, key, ReportSource.Bom, default, default, default, default);
        public ReportTable Bom(IReadOnlyList<Entity> entities) => Empty("bom");
        public ReportTable Cables(IReadOnlyList<Entity> entities) => Empty("cables");
        public ConnectionReport Connections(IReadOnlyList<Entity> entities) => ConnectionLists.Build(entities, new InMemorySymbolCatalog(), PotentialResult.Empty);
    }

    private static ProjectInfo Info(string? preset) => new()
    {
        Id = EntityId.New(), Name = "Poste de relevage", Client = "Société Exemple", Job = "AF-2026-014",
        Settings = preset == null ? ValueMap.Empty : ValueMap.Empty.With(DrawingThemes.PresetKey, preset),
        Revisions = new ValueList<DrawingRevision>(new[] { new DrawingRevision("B", "2026-11-01", "AD", "Mise à jour", ValueMap.Empty) }),
    };

    private static Folio F(int n) => new() { Id = EntityId.New(), Name = $"F{n}", Number = n, Title = $"Titre {n}" };

    private static EndFolioOptions Dossier() =>
        new() { Kinds = new HashSet<EndFolioKind> { EndFolioKind.Cover, EndFolioKind.Summary }, Renumber = true, Today = "2026-12-06" };

    private static List<Entity> Generate(ProjectInfo info)
    {
        var entities = new List<Entity> { info, F(1), F(2) };
        return EndFolioGenerator.Plan(entities, Dossier(), new EmptySource()).Plan.ApplyTo(entities).ToList();
    }

    [Fact]
    public void Minimal_title_block_is_the_new_default_and_has_no_outline()
    {
        TitleBlocks.Default.Should().Be(TitleBlocks.Minimal);
        TitleBlocks.BuiltIns[0].Should().Be(TitleBlocks.Minimal);
        TitleBlocks.Minimal.Outline.Should().BeFalse();
        (TitleBlocks.Minimal.Width, TitleBlocks.Minimal.Height).Should().Be((180, 28));
        TitleBlocks.Validate(TitleBlocks.Minimal with { Id = "copie-f" }).Should().BeEmpty();
        var th = DrawingThemes.Find("turquoise")!;
        var info = Info("turquoise");
        var items = TitleBlocks.Draw(TitleBlocks.Minimal, TitleBlocks.Fields(info, F(5), 13), 420, 297, theme: th);
        items.OfType<DrawPolyline>().Should().ContainSingle().Which.Filled.Should().BeTrue("seul le liseré d'accent, pas de cadre");
        items.OfType<DrawLine>().Should().BeEmpty();
        items.OfType<DrawText>().Single(t => t.Text == "5").Color.Should().Be(th.Accent);
        items.OfType<DrawText>().Should().Contain(t => t.Text == "folio / 13");
    }

    [Fact]
    public void Codec_keeps_the_outline_flag_and_an_old_file_keeps_its_outline()
    {
        var back = TitleBlocks.TryDecode(TitleBlocks.Encode(TitleBlocks.Minimal with { Id = "f" }));
        back.IsOk.Should().BeTrue();
        back.Value!.Outline.Should().BeFalse();
        var legacy = """{"format":"lammecad.titleblock","version":1,"template":{"Id":"old","Width":100,"Height":20,"RightOffset":10,"BottomOffset":10,"Lines":[],"Cells":[]}}""";
        TitleBlocks.TryDecode(System.Text.Encoding.UTF8.GetBytes(legacy)).Value!.Outline.Should().BeTrue();
    }

    [Fact]
    public void Project_with_a_palette_gets_minimal_generated_folios()
    {
        var info = Info("violet");
        var th = DrawingThemes.Of(info);
        DrawingThemes.IsStyled(info).Should().BeTrue();
        var after = Generate(info);
        var summary = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        var shapes = after.OfType<GraphicShape>().Where(s => s.FolioId == summary.Id).ToList();
        shapes.Should().Contain(s => s.Stroke.Color == th.Accent && s.Stroke.Width >= 1, "liseré d'accent");
        shapes.Where(s => s.Kind == ShapeKind.Line).Should().NotContain(s => s.Points[0].X == s.Points[1].X, "aucun trait vertical");
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == summary.Id).ToList();
        texts.Should().Contain(t => t.Color == th.Accent, "en-têtes en couleur d'accent");
        texts.Should().Contain(t => t.Height == 5.5);

        // page de garde : aucune entité générée, dessinée par son modèle (personnalisable) avec les valeurs du projet
        var cover = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "cover");
        after.OfType<FolioEntity>().Should().NotContain(e => e.FolioId == cover.Id);
        cover.Properties[EndFolioMarks.DateKey].Should().Be("2026-12-06");
        var template = TitleBlocks.Resolve(info, cover, Array.Empty<TitleBlockDefinition>());
        template.Should().Be(TitleBlocks.Cover);
        var drawn = TitleBlocks.Draw(template, TitleBlocks.Fields(info, cover, 3), cover.Width, cover.Height, theme: th).OfType<DrawText>().ToList();
        drawn.Should().Contain(t => t.Text == "Poste de relevage" && t.Height == 14);
        drawn.Should().Contain(t => t.Text == "B" && t.Color == th.Accent, "indice en grand dans la couleur d'accent");
        drawn.Should().Contain(t => t.Text == "2026-12-06", "date du dossier");
        drawn.Should().NotContain(t => t.Text == "ADRESSE", "libellé masqué : pas d'adresse dans le projet");
        drawn.Should().Contain(t => t.Text == "CLIENT");
    }

    [Fact]
    public void Cover_template_is_valid_scaled_and_only_its_small_title_block_is_kept_out()
    {
        TitleBlocks.Validate(TitleBlocks.Cover with { Id = "ma-garde" }).Should().BeEmpty();
        TitleBlocks.IsBuiltInId("garde-minimal").Should().BeTrue();
        TitleBlocks.BuiltIns.Should().NotContain(TitleBlocks.Cover, "les cartouches proposés aux folios restent des cartouches");
        var a3 = DrawingZone.TitleBlockBounds(TitleBlocks.Cover, 420, 297);
        a3.Should().Be(new Rect2(225, 254, 180, 28), "seul le petit cartouche est interdit au dessin");
        TitleBlocks.Scale(TitleBlocks.Cover, 420, 297).Should().Be(1);
        TitleBlocks.Scale(TitleBlocks.Minimal, 297, 210).Should().Be(1, "un cartouche ordinaire n'est jamais réduit");
        double s = TitleBlocks.Scale(TitleBlocks.Cover, 297, 210);
        s.Should().BeApproximately(180.0 / 267, 1e-9);
        var a4 = TitleBlocks.Draw(TitleBlocks.Cover, TitleBlocks.Fields(Info("vert"), F(1), 1), 297, 210, theme: DrawingThemes.Green);
        a4.OfType<DrawText>().Should().OnlyContain(t => t.Position.X <= 297 - 15 + 0.01 && t.Position.Y <= 210 - 15 + 0.01);
        a4.OfType<DrawText>().Where(t => t.Text == "Poste de relevage").Max(t => t.Height).Should().BeApproximately(14 * s, 1e-9);
    }

    [Fact]
    public void Show_if_and_multi_line_cells_and_codec_defaults()
    {
        var t = new TitleBlockTemplate("essai", 100, 40, 0, 0, ValueList<LammeCAD.Domain.Geometry.Rect2>.Empty, ValueList.Of(
            new TitleBlockCell(new LammeCAD.Domain.Geometry.Rect2(0, 5, 0, 0), "Adresse", "", 2, false, TextAnchor.BottomLeft, 0, "", "project.address"),
            new TitleBlockCell(new LammeCAD.Domain.Geometry.Rect2(0, 10, 0, 0), "", "project.description", 2, false, TextAnchor.BottomLeft, 12, "", "", 3)));
        TitleBlocks.Validate(t).Should().BeEmpty();
        var info = Info(null) with { Settings = ValueMap.Empty.With("project.description", "Poste de relevage des eaux pluviales avec deux pompes") };
        var texts = TitleBlocks.Draw(t, TitleBlocks.Fields(info, F(1), 1), 100, 40).OfType<DrawText>().ToList();
        texts.Should().NotContain(x => x.Text == "Adresse");
        texts.Select(x => x.Text).Should().Equal("Poste de", "relevage des", "eaux pluvia…");
        texts.Select(x => x.Position.Y).Should().BeInAscendingOrder();
        TitleBlocks.Validate(t with { Cells = ValueList.Of(t.Cells[0] with { ShowIf = "pas.un.champ" }) }).Should().ContainSingle(e => e.Contains("conditionnel"));
        TitleBlocks.Validate(t with { Cells = ValueList.Of(t.Cells[1] with { MaxLines = 0 }) }).Should().ContainSingle(e => e.Contains("lignes"));
        TitleBlocks.Validate(t with { KeepOut = new LammeCAD.Domain.Geometry.Rect2(90, 30, 20, 20) }).Should().ContainSingle(e => e.Contains("zone interdite"));
        var back = TitleBlocks.TryDecode(TitleBlocks.Encode(TitleBlocks.Cover with { Id = "copie" }));
        back.Value.Should().Be(TitleBlocks.Cover with { Id = "copie" });
        var legacy = """{"format":"lammecad.titleblock","version":2,"template":{"Id":"old","Width":100,"Height":20,"RightOffset":10,"BottomOffset":10,"Lines":[],"Cells":[{"Box":{"X":1,"Y":5,"Width":0,"Height":0},"Label":"L","Field":"","TextHeight":2,"Bold":false,"Anchor":"BottomLeft","MaxChars":0}]}}""";
        var old = TitleBlocks.TryDecode(System.Text.Encoding.UTF8.GetBytes(legacy)).Value!;
        (old.Cells[0].ShowIf, old.Cells[0].MaxLines, old.EffectiveKeepOut).Should().Be(("", 1, new LammeCAD.Domain.Geometry.Rect2(0, 0, 100, 20)));
    }

    [Fact]
    public void Hand_edits_additions_and_deletions_survive_regeneration_until_reset()
    {
        var info = Info("vert");
        var entities = Generate(info);
        var summary = entities.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        summary.Properties.Should().ContainKey(EndFolioMarks.ItemsKey);
        var texts = entities.OfType<TextItem>().Where(t => t.FolioId == summary.Id).OrderBy(t => t.Id.Value).ToList();
        var edited = texts.First(t => t.Text == "Titre 1");
        var deleted = texts.First(t => t.Text == "Titre 2");
        var mine = new TextItem { Id = EntityId.New(), FolioId = summary.Id, Text = "Note du bureau d'études", Position = new LammeCAD.Domain.Geometry.Point2(50, 200) };
        entities = entities.Select(e => e.Id == edited.Id ? edited with { Text = "Titre retouché", Height = 4 } : e).Where(e => e.Id != deleted.Id).Append(mine).ToList();

        EndFolioGenerator.FindModified(entities).Should().BeEmpty("retouches et ajouts ne bloquent plus la régénération");
        var (ed, del) = EndFolioGenerator.Retouches(summary, entities);
        (ed.Count, del).Should().Be((1, 1));
        var result = EndFolioGenerator.Plan(entities, Dossier(), new EmptySource());
        result.IsRefused.Should().BeFalse();
        var again = result.Plan.ApplyTo(entities).ToList();
        again.OfType<TextItem>().Should().Contain(t => t.Id == edited.Id && t.Text == "Titre retouché" && t.Height == 4, "retouche conservée");
        again.OfType<TextItem>().Should().NotContain(t => t.Id == deleted.Id, "suppression conservée");
        again.Should().Contain(mine, "ajout conservé");
        EndFolioGenerator.Plan(again, Dossier(), new EmptySource()).Plan.IsEmpty.Should().BeTrue("idempotent avec retouches");

        // rétablir : la retouche et la suppression sont oubliées, la régénération recrée le contenu généré (l'ajout reste)
        var folio = again.OfType<Folio>().Single(f => f.Id == summary.Id);
        var (reset, remove) = EndFolioGenerator.ResetRetouches(folio, again);
        remove.Should().Equal(edited.Id);
        var cleared = again.Where(e => !remove.Contains(e.Id)).Select(e => e.Id == reset.Id ? reset : e).ToList();
        var restored = EndFolioGenerator.Plan(cleared, Dossier(), new EmptySource()).Plan.ApplyTo(cleared).ToList();
        restored.OfType<TextItem>().Should().Contain(t => t.Id == edited.Id && t.Text == "Titre 1");
        restored.OfType<TextItem>().Should().Contain(t => t.Id == deleted.Id && t.Text == "Titre 2");
        restored.Should().Contain(mine);
    }

    [Fact]
    public void Summary_columns_and_title_follow_the_project_settings()
    {
        var info = Info("vert") with
        {
            Settings = ValueMap.Empty.With(DrawingThemes.PresetKey, "vert")
                .With(EndFolioGenerator.ColumnsSetting("summary"), "designation=Titre du folio, number, inconnue, number")
                .With(EndFolioGenerator.TitleSetting("summary"), "Sommaire"),
        };
        EndFolioGenerator.ColumnsOf(info, "summary").Should().Equal(("designation", "Titre du folio"), ("number", (string?)null));
        EndFolioGenerator.ColumnsOf(Info(null), "bom").Select(c => c.Key).Should().Equal("tags", "folio", "designation", "reference", "manufacturer", "quantity");
        var after = Generate(info);
        var summary = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        summary.Title.Should().StartWith("Sommaire");
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == summary.Id).ToList();
        texts.Should().Contain(t => t.Text == "TITRE DU FOLIO");
        texts.Should().Contain(t => t.Text == "N° FOLIO");
        texts.Should().NotContain(t => t.Text == "SECTION");
    }

    [Fact]
    public void Project_without_palette_keeps_the_original_generated_layout()
    {
        DrawingThemes.IsStyled(Info(null)).Should().BeFalse();
        DrawingThemes.IsStyled(Info("inconnue")).Should().BeFalse();
        var after = Generate(Info(null));
        var summary = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        after.OfType<GraphicShape>().Where(s => s.FolioId == summary.Id).Should().Contain(s => s.Kind == ShapeKind.Line && s.Points[0].X == s.Points[1].X, "grille d'origine");
        after.OfType<TextItem>().Should().OnlyContain(t => t.Color == 0xFF000000);
    }

    [Fact]
    public void Generated_cover_summary_and_bom_have_no_reference_grid_in_a_styled_project()
    {
        var info = Info("vert");
        var after = Generate(info);
        foreach (var f in after.OfType<Folio>().Where(EndFolioMarks.IsEndGenerated))
        {
            var frame = DrawPlacement.Frame(f, info);
            frame.Should().ContainSingle("un seul rectangle, sans colonnes ni rangées");
            frame.OfType<DrawText>().Should().BeEmpty();
        }
        var drawn = after.OfType<Folio>().First(f => !EndFolioMarks.IsEndGenerated(f));
        DrawPlacement.Frame(drawn, info).OfType<DrawText>().Should().NotBeEmpty("les folios de schéma gardent leurs repères");
        var legacy = Info(null);
        var legacyCover = Generate(legacy).OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "cover");
        DrawPlacement.Frame(legacyCover, legacy).OfType<DrawText>().Should().NotBeEmpty("projet sans palette : cadre d'origine");
    }

    [Fact]
    public void Regeneration_is_idempotent_in_minimal_style()
    {
        var info = Info("bleu");
        var once = Generate(info);
        EndFolioGenerator.Plan(once, Dossier(), new EmptySource()).Plan.IsEmpty.Should().BeTrue();
    }
}
