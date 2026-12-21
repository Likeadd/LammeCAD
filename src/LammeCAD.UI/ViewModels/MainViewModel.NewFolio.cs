using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;

namespace LammeCAD.UI.ViewModels;

/// <summary>Type proposé par « Nouveau folio » : folio de dessin (<see cref="Kind"/>) ou folio généré de fin de dossier (<see cref="EndKind"/>).</summary>
public sealed record NewFolioType(string Id, string Icon, FolioKind? Kind, EndFolioKind? EndKind)
{
    public bool Generated => EndKind != null;
    public string Title => Text.Get("newfolio.type." + Id);
    public string Hint => Text.Get("newfolio.hint." + Id);
}

/// <summary>Paramètre de <c>folio.add</c> (macros, tests) : identifiant de type (<see cref="NewFolioForm.Types"/>), nom (nul = nom par défaut), insertion après le folio actif.</summary>
public sealed record NewFolioArgs(string Type, string? Name = null, bool AfterActive = false);

/// <summary>Contenu du dialogue « Nouveau folio » ; la création elle-même reste dans le modèle de vue.</summary>
public sealed class NewFolioForm
{
    public static readonly IReadOnlyList<NewFolioType> Types = new NewFolioType[]
    {
        new("Multiwire", "draw.wire", FolioKind.Multiwire, null),
        new("SingleLine", "draw.line", FolioKind.SingleLine, null),
        new("Synoptic", "power.boards", FolioKind.Synoptic, null),
        new("Layout", "rail.layout", FolioKind.Layout, null),
        new("Plc", "rail.plcs", FolioKind.Plc, null),
        new("Fluid", "wire.trace", FolioKind.Fluid, null),
        new("Other", "shell.file", FolioKind.Other, null),
        new("Cover", "shell.book", null, EndFolioKind.Cover),
        new("Summary", "explorer.view.folios", null, EndFolioKind.Summary),
        new("Bom", "report.bom", null, EndFolioKind.Bom),
        new("TerminalPlan", "rail.terminals", null, EndFolioKind.TerminalPlan),
        new("Cables", "rail.cables", null, EndFolioKind.Cables),
        new("Wires", "report.connections", null, EndFolioKind.Wires),
    };

    public static NewFolioType? Find(string id) => Types.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    public string Type { get; set; } = "Multiwire";
    public string Name { get; set; } = "";
    public bool AfterActive { get; set; }
    /// <summary>Nom proposé (folio suivant) : laissé tel quel, le folio prend le nom par défaut de son numéro réel.</summary>
    public string DefaultName { get; init; } = "";
    /// <summary>Faux sans folio actif : l'insertion se fait en fin de projet.</summary>
    public bool CanInsertAfter { get; init; }

    public bool IsGenerated => Find(Type)?.Generated == true;

    public string? Validate()
    {
        if (Find(Type) == null) return Text.Format("newfolio.err.type", Type);
        if (!IsGenerated && Name.Trim().Length == 0) return Text.Get("newfolio.err.name");
        return null;
    }

    public NewFolioArgs ToArgs() => new(Type, Name.Trim() == DefaultName || IsGenerated ? null : Name.Trim(), AfterActive && CanInsertAfter);
}

public partial class MainViewModel
{
    /// <summary>
    /// « Nouveau folio » : dialogue de choix du type (folio de dessin ou folio généré), ou paramètre <see cref="NewFolioArgs"/> / identifiant de type.
    /// Sans dialogue fourni par l'interface, un schéma multifilaire est ajouté en fin de projet.
    /// </summary>
    private void AddFolio(object? p)
    {
        NewFolioArgs args;
        if (p is NewFolioArgs given) args = given;
        else if (p is string type) args = new NewFolioArgs(type);
        else
        {
            var form = new NewFolioForm { DefaultName = Text.Format("mvm-commands.033", NextFolioNumber()), CanInsertAfter = ActiveFolio != null };
            form.Name = form.DefaultName;
            var answer = Ui.AskNewFolio(form);
            if (answer == false) return;
            args = answer == true ? form.ToArgs() : new NewFolioArgs(nameof(FolioKind.Multiwire));
        }
        if (NewFolioForm.Find(args.Type) is null) { Report(Text.Format("newfolio.err.type", args.Type)); Registry.MarkFailed(); return; }
        CreateFolio(args);
    }

    /// <summary>Folio modèle à barres de potentiel, créé en fin de projet en une étape d'annulation ; il devient le folio actif.</summary>
    private void AddRailFolio(LammeCAD.Domain.Drawing.RailPreset preset)
    {
        int n = NextFolioNumber();
        var name = Text.Get(preset == LammeCAD.Domain.Drawing.RailPreset.Power ? "folio.rails.power" : "folio.rails.control");
        var folio = LammeCAD.Domain.Projects.ProjectDefaults.NewFolio(Doc.Info, EntityId.New(), name, n) with { Kind = FolioKind.Multiwire };
        var titleBlock = LammeCAD.Domain.Drawing.DrawingZone.Of(folio, LammeCAD.Domain.Drawing.TitleBlocks.Resolve(Doc.Info, folio, Doc.All<TitleBlockDefinition>().ToList())).TitleBlock;
        using (var tx = Doc.Begin(Text.Get("cmd.folio.add." + (preset == LammeCAD.Domain.Drawing.RailPreset.Power ? "power" : "control"))))
        {
            tx.Add(folio);
            foreach (var e in LammeCAD.Domain.Drawing.PotentialRails.Build(preset, folio, titleBlock, EntityId.New)) tx.Add(e);
            tx.Commit();
        }
        if (Folios.FirstOrDefault(f => f.FolioId == folio.Id) is { } vm) ActiveFolio = vm;
    }

    private int NextFolioNumber() => Doc.Folios.Select(f => f.Number).DefaultIfEmpty(0).Max() + 1;

    private void CreateFolio(NewFolioArgs args)
    {
        var type = NewFolioForm.Find(args.Type) ?? throw new ArgumentException(Text.Format("newfolio.err.type", args.Type));
        EntityId? after = args.AfterActive && ActiveFolio != null ? ActiveFolio.FolioId : null;
        if (type.EndKind is { } end)
        {
            GenerateEndFolios(new EndFolioRequest(new HashSet<EndFolioKind> { end }, After: after), update: false);
            return;
        }
        var name = string.IsNullOrWhiteSpace(args.Name) ? null : args.Name.Trim();
        if (after is { } reference)
        {
            FolioSvc.Insert(reference, after: true, name, type.Kind!.Value);
            return;
        }
        int n = NextFolioNumber();
        using var tx = Doc.Begin(Text.Get("mvm-commands.034"));
        tx.Add(LammeCAD.Domain.Projects.ProjectDefaults.NewFolio(Doc.Info, EntityId.New(), name ?? Text.Format("mvm-commands.033", n), n) with { Kind = type.Kind!.Value });
        tx.Commit();
    }
}
