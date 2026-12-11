using LammeCAD.Application.Localization;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>folio.appearance</c> (tests, macros) : palette, cartouche du projet (nul = inchangé) et couleurs imposées par clé <c>theme.*</c>
/// (« #RRGGBB », « aucune » ; vide ou « défaut » = couleur de la palette). <see cref="Cover"/> : modèle de page de garde (nul = inchangé).
/// </summary>
public sealed record FolioAppearanceArgs(string Preset, string? TitleBlock = null, IReadOnlyDictionary<string, string>? Colors = null, string? Cover = null);

/// <summary>Apparence du dossier : palette de couleurs du cadre et du cartouche, chaque couleur modifiable, et choix du cartouche du projet.</summary>
public sealed partial class MainViewModel
{
    private void RegisterFolioAppearanceCommands()
    {
        Reg("folio.appearance", "Apparence des folios (couleurs, cartouche)…", "Insertion", "F-13", null,
            p => Guard(() => SetFolioAppearance(p as FolioAppearanceArgs)), _ => Doc.Info != null);
        RegisterEndFolioCustomizationCommands();
    }

    private void SetFolioAppearance(FolioAppearanceArgs? given)
    {
        var info = Doc.Info ?? throw new InvalidOperationException(Text.Get("folioapp.err.noproject"));
        var args = given ?? AskFolioAppearance(info);
        if (args == null) return;
        var preset = DrawingThemes.Find(args.Preset) ?? throw new ArgumentException(Text.Format("folioapp.err.preset", args.Preset));
        var m = info.Settings.With(DrawingThemes.PresetKey, preset.Id);
        foreach (var (key, _) in DrawingThemes.ColorKeys) m = m.Without(key);
        foreach (var (key, raw) in args.Colors ?? new Dictionary<string, string>())
        {
            if (!DrawingThemes.ColorKeys.Any(k => k.Key == key)) throw new ArgumentException(Text.Format("folioapp.err.key", key));
            var v = (raw ?? "").Trim();
            if (v.Length == 0 || v.Equals(Text.Get("folioapp.color.default"), StringComparison.OrdinalIgnoreCase)) continue;
            var c = DrawingThemes.ParseColor(v) ?? throw new ArgumentException(Text.Format("folioapp.err.color", v, key));
            if (c != DrawingThemes.Get(preset, key)) m = m.With(key, DrawingThemes.FormatColor(c));   // seule une couleur différente de la palette est retenue
        }
        if (args.TitleBlock is { } tb)
        {
            var t = TitleBlocks.Find(tb, PrintSvc.Definitions) ?? throw new ArgumentException(Text.Format("p14.l4b.unknown", tb));
            m = m.With(TitleBlocks.SettingTemplate, t.Id);
        }
        if (args.Cover is { } cv)
        {
            var t = TitleBlocks.Find(cv, PrintSvc.Definitions) ?? throw new ArgumentException(Text.Format("p14.l4b.unknown", cv));
            m = t.Id == TitleBlocks.Cover.Id && !info.Settings.ContainsKey(TitleBlocks.SettingCover) ? m : m.With(TitleBlocks.SettingCover, t.Id);
        }
        if (m == info.Settings) return;
        using (var tx = Doc.Begin(Text.Get("cmd.folio.appearance")))
        {
            tx.Update(info with { Settings = m });
            tx.Commit();
        }
        foreach (var f in Folios) f.RaiseRedraw();
        Log(Text.Format("folioapp.done", preset.Id, ProjectTitleBlockId(Doc.Info)));
    }

    private string ProjectTitleBlockId(ProjectInfo? info) =>
        (TitleBlocks.Find(info != null && info.Settings.TryGetValue(TitleBlocks.SettingTemplate, out var v) ? v : null, PrintSvc.Definitions) ?? TitleBlocks.Fallback).Id;

    /// <summary>Formulaire : palette, cartouche, puis chaque couleur (valeur actuelle affichée ; laisser la valeur de la palette = pas de surcharge).</summary>
    private FolioAppearanceArgs? AskFolioAppearance(ProjectInfo info)
    {
        var current = DrawingThemes.Of(info);
        string preset = current.Id;
        var presets = DrawingThemes.Presets.Select(p => p.Id).ToList();
        var tbs = TitleBlockIds();
        string tb = ProjectTitleBlockId(info);
        var covers = CoverIds();
        string cover = TitleBlocks.CoverOf(info, PrintSvc.Definitions).Id;
        var colors = DrawingThemes.ColorKeys.ToDictionary(k => k.Key, k => DrawingThemes.FormatColor(DrawingThemes.Get(current, k.Key)));
        var fields = new List<FormField>
        {
            new(Text.Get("folioapp.preset"), () => preset, v => preset = v, presets),
            new(Text.Get("folioapp.titleblock"), () => tb, v => tb = v, tbs),
            new(Text.Get("folioapp.cover"), () => cover, v => cover = v, covers),
        };
        foreach (var (key, _) in DrawingThemes.ColorKeys)
            fields.Add(new FormField(Text.Get("folioapp.color." + key[DrawingThemes.KeyPrefix.Length..]), () => colors[key], v => colors[key] = v));
        string? Check()
        {
            if (!presets.Contains(preset)) return Text.Format("folioapp.err.preset", preset);
            if (!tbs.Contains(tb)) return Text.Format("p14.l4b.unknown", tb);
            if (!covers.Contains(cover)) return Text.Format("p14.l4b.unknown", cover);
            foreach (var (key, v) in colors)
                if (v.Trim().Length > 0 && !v.Trim().Equals(Text.Get("folioapp.color.default"), StringComparison.OrdinalIgnoreCase) && DrawingThemes.ParseColor(v) == null)
                    return Text.Format("folioapp.err.color", v, key);
            return null;
        }
        if (!Ui.EditForm(Text.Get("folioapp.title"), fields, Check)) return null;
        // Palette changée : les couleurs laissées telles quelles (celles de l'ancienne palette) suivent la nouvelle.
        if (preset != current.Id)
            foreach (var (key, _) in DrawingThemes.ColorKeys)
                if (DrawingThemes.ParseColor(colors[key]) == DrawingThemes.Get(current, key)) colors[key] = "";
        return new FolioAppearanceArgs(preset, tb, colors, cover);
    }

    /// <summary>Modèles proposés pour la page de garde : intégrés puis définitions du projet.</summary>
    private List<string> CoverIds() => TitleBlocks.Covers.Select(t => t.Id).Concat(PrintSvc.Definitions.Select(d => d.Template.Id)).ToList();
}
