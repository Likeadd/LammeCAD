using System.Globalization;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>folio.properties</c> (tests, scripts) : folio et propriétés voulues.</summary>
public sealed record FolioPropertiesArgs(EntityId Folio, FolioProperties Properties);

/// <summary>Paramètre de <c>draw.location.frame</c> : localisation et, faute de sélection, taille du cadre (mm).</summary>
public sealed record LocationFrameArgs(string Location, double Width = 120, double Height = 80);

/// <summary>Paramètre de <c>draw.freebox</c> : lettre de repérage, désignation, taille (mm), nombre de bornes en haut et en bas.</summary>
public sealed record FreeBoxArgs(string Letter, string Label, double Width = 40, double Height = 20, int PinsTop = 2, int PinsBottom = 2);

/// <summary>
/// Propriétés du folio (nom, titre, type, numéro, localisation), cadres de localisation (matériel hors armoire ou coffret) et cases libres
/// (bloc rectangulaire dessiné comme un symbole : repéré, avec bornes, listé comme tout équipement).
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Préfixe des définitions générées pour les cases libres (embarquées dans le projet).</summary>
    public const string FreeBoxPrefix = "user.freebox.";

    private void RegisterLocationCommands()
    {
        const string E = "Édition", I = "Insertion";
        Reg("folio.properties", "Propriétés du folio…", E, "F-20", null, p => Guard(() => EditFolioProperties(p)), HasFolio);
        Reg("draw.location.frame", "Cadre de localisation…", I, "F-02", null, p => Guard(() => LocationFrame(p as LocationFrameArgs)), HasFolio);
        Reg("draw.freebox", "Case libre…", I, "F-03", null, p => Guard(() => FreeBox(p as FreeBoxArgs)), HasFolio);
    }

    /// <summary>Libellé localisé d'un type de folio.</summary>
    internal static string KindLabel(FolioKind k) => Text.Get("enum.FolioKind." + k);

    // ---------- propriétés du folio ----------

    private void EditFolioProperties(object? p)
    {
        if (p is FolioPropertiesArgs given) { Apply(given.Folio, given.Properties); return; }
        var id = FolioParam(p);
        var f = Doc.Get<Folio>(id) ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));
        var (location, function) = FolioSvc.Aspects(id);
        string name = f.Name, title = f.Title, label = f.Properties.TryGetValue(LammeCAD.Domain.Dossier.FolioProps.Label, out var l) ? l : "";
        var kinds = Enum.GetValues<FolioKind>().ToList();
        var kindLabels = kinds.Select(KindLabel).ToList();
        string kind = KindLabel(f.Kind);
        FolioProperties Build() => new(name, title, kinds[Math.Max(0, kindLabels.IndexOf(kind))], label, location, function);
        var fields = new List<FormField>
        {
            new(Text.Get("folioprops.name"), () => name, v => name = v),
            new(Text.Get("folioprops.title"), () => title, v => title = v),
            new(Text.Get("folioprops.kind"), () => kind, v => kind = v, kindLabels),
            new(Text.Get("folioprops.label"), () => label, v => label = v),
            new(Text.Get("folioprops.location"), () => location, v => location = v),
            new(Text.Get("folioprops.function"), () => function, v => function = v),
        };
        string? Check()
        {
            if (!kindLabels.Contains(kind)) return Text.Get("folioprops.err.kind");
            if (name.Trim().Length == 0) return Text.Get("folioprops.err.name");
            try { FolioServiceCheck(location); FolioServiceCheck(function); }
            catch (ArgumentException ex) { return ex.Message; }
            return null;
        }
        if (!Ui.EditForm(Text.Format("folioprops.form", FolioSvc.Numbering.Label(f)), fields, Check)) return;
        Apply(id, Build());

        void Apply(EntityId folio, FolioProperties wanted) =>
            Log(FolioSvc.SetProperties(folio, wanted) ? Text.Format("folioprops.done", wanted.Name.Trim()) : Text.Get("p14.l4a.props.same"));
    }

    private static void FolioServiceCheck(string aspect)
    {
        var v = (aspect ?? "").Trim().TrimStart('+', '=').Trim();
        if (v.Length > 32 || v.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '_' or '-'))) throw new ArgumentException(Text.Format("folioprops.err.aspect", aspect));
    }

    // ---------- cadre de localisation ----------

    /// <summary>Cadre sélectionné seul (pour modifier sa localisation), ou nul.</summary>
    private GraphicShape? SelectedFrame() =>
        ActiveFolio is { Selection.Count: 1 } f && Doc.Get<GraphicShape>(f.Selection.Ids.First()) is { Kind: ShapeKind.Rect } g ? g : null;

    /// <summary>
    /// Un rectangle seul sélectionné : sa localisation est modifiée (vide = redevient simple rectangle). Sinon un cadre trait mixte est posé autour de la
    /// sélection (marge 5 mm), ou au centre de la vue faute de sélection ; les symboles placés dedans prennent sa localisation.
    /// </summary>
    private void LocationFrame(LocationFrameArgs? given)
    {
        var folio = ActiveFolio ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));
        var existing = SelectedFrame();
        string location = given?.Location ?? existing?.Location ?? "";
        string width = (given?.Width ?? 120).ToString(CultureInfo.CurrentCulture), height = (given?.Height ?? 80).ToString(CultureInfo.CurrentCulture);
        if (given == null)
        {
            var fields = new List<FormField> { new(Text.Get("locframe.location"), () => location, v => location = v) };
            bool sized = existing == null && folio.Selection.Count == 0;
            if (sized)
            {
                fields.Add(new(Text.Get("locframe.width"), () => width, v => width = v));
                fields.Add(new(Text.Get("locframe.height"), () => height, v => height = v));
            }
            string? Check()
            {
                try { FolioServiceCheck(location); } catch (ArgumentException ex) { return ex.Message; }
                if (existing == null && location.Trim().TrimStart('+').Length == 0) return Text.Get("locframe.err.empty");
                if (sized && (!TryMm(width, out _) || !TryMm(height, out _))) return Text.Get("locframe.err.size");
                return null;
            }
            if (!Ui.EditForm(Text.Get(existing != null ? "locframe.edit" : "locframe.new"), fields, Check)) return;
        }
        var loc = location.Trim().TrimStart('+').Trim();
        FolioServiceCheck(loc);
        if (existing != null)
        {
            using var tx = Doc.Begin(Text.Get("locframe.tx.edit"));
            tx.Update(existing with
            {
                Location = loc.Length == 0 ? null : loc,
                Stroke = loc.Length == 0 ? existing.Stroke : existing.Stroke with { Dash = DashStyle.DashDot },
            });
            tx.Commit();
            Log(Text.Format("locframe.done.edit", loc.Length == 0 ? "—" : "+" + loc));
            return;
        }
        if (loc.Length == 0) throw new ArgumentException(Text.Get("locframe.err.empty"));
        Rect2 r;
        var bounds = folio.Selection.Ids.Select(id => Index.BoundsOf(id)).Where(b => !b.IsEmpty).ToList();
        if (bounds.Count > 0)
        {
            double x0 = bounds.Min(b => b.X) - 5, y0 = bounds.Min(b => b.Y) - 8, x1 = bounds.Max(b => b.Right) + 5, y1 = bounds.Max(b => b.Bottom) + 5;
            r = new Rect2(x0, y0, x1 - x0, y1 - y0);
        }
        else
        {
            if (!TryMm(width, out var w) || !TryMm(height, out var h)) throw new ArgumentException(Text.Get("locframe.err.size"));
            var c = ViewCenter(folio);
            r = new Rect2(Snap(c.X - (w / 2)), Snap(c.Y - (h / 2)), w, h);
        }
        var frame = new GraphicShape
        {
            Id = EntityId.New(), FolioId = folio.FolioId, Kind = ShapeKind.Rect,
            Points = ValueList.Of(new Point2(r.X, r.Y), new Point2(r.Right, r.Bottom)),
            Stroke = new Stroke(0.35, 0xFF1E5AA8, DashStyle.DashDot), Location = loc,
        };
        using (var tx = Doc.Begin(Text.Get("locframe.tx.new")))
        {
            tx.Add(frame);
            tx.Commit();
        }
        folio.Selection.Set(new[] { frame.Id });
        Log(Text.Format("locframe.done.new", "+" + loc));
    }

    // ---------- case libre ----------

    /// <summary>
    /// Case libre : une définition de symbole est générée (rectangle, désignation, bornes réparties en haut et en bas, lettre de repérage), embarquée
    /// dans le projet, puis posée au centre de la vue. L'instance se comporte comme tout symbole (repère, propriétés, fils, listes).
    /// </summary>
    private void FreeBox(FreeBoxArgs? given)
    {
        var folio = ActiveFolio ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));
        string letter = given?.Letter ?? "A", label = given?.Label ?? Text.Get("freebox.default");
        string width = (given?.Width ?? 40).ToString(CultureInfo.CurrentCulture), height = (given?.Height ?? 20).ToString(CultureInfo.CurrentCulture);
        string top = (given?.PinsTop ?? 2).ToString(CultureInfo.InvariantCulture), bottom = (given?.PinsBottom ?? 2).ToString(CultureInfo.InvariantCulture);
        string? Check()
        {
            var l = letter.Trim().ToUpperInvariant();
            if (l.Length is 0 or > 3 || l.Any(c => !char.IsAsciiLetterUpper(c))) return Text.Get("freebox.err.letter");
            if (label.Trim().Length > 64 || label.Any(char.IsControl)) return Text.Get("freebox.err.label");
            if (!TryMm(width, out var w) || !TryMm(height, out var h) || w < 10 || h < 10) return Text.Get("freebox.err.size");
            if (!int.TryParse(top, out var t) || !int.TryParse(bottom, out var b) || t < 0 || b < 0 || t > 24 || b > 24) return Text.Get("freebox.err.pins");
            if (t * 5 > w || b * 5 > w) return Text.Get("freebox.err.room");
            return null;
        }
        if (given == null)
        {
            var fields = new List<FormField>
            {
                new(Text.Get("freebox.letter"), () => letter, v => letter = v),
                new(Text.Get("freebox.label"), () => label, v => label = v),
                new(Text.Get("freebox.width"), () => width, v => width = v),
                new(Text.Get("freebox.height"), () => height, v => height = v),
                new(Text.Get("freebox.top"), () => top, v => top = v),
                new(Text.Get("freebox.bottom"), () => bottom, v => bottom = v),
            };
            if (!Ui.EditForm(Text.Get("freebox.title"), fields, Check)) return;
        }
        else if (Check() is { } refused) throw new ArgumentException(refused);

        TryMm(width, out var wmm); TryMm(height, out var hmm);
        var def = FreeBoxDefinition(FreeBoxPrefix + Guid.NewGuid().ToString("N")[..12], letter.Trim().ToUpperInvariant(), label.Trim(), Snap(wmm), Snap(hmm), int.Parse(top, CultureInfo.InvariantCulture), int.Parse(bottom, CultureInfo.InvariantCulture));
        // la définition est connue du catalogue AVANT la transaction : l'index du folio la trouve dès l'ajout de l'instance
        Catalog.Set(new LayeredSymbolCatalog(ShippedCatalog, ProjectUserSymbols().Append(def)));
        var c = ViewCenter(folio);
        var symbol = new SymbolInstance { Id = EntityId.New(), FolioId = folio.FolioId, SymbolKey = def.Key, Position = new Point2(Snap(c.X - (def.Bounds().Width / 2)), Snap(c.Y - (def.Bounds().Height / 2))) };
        using (var tx = Doc.Begin(Text.Get("freebox.tx")))
        {
            tx.Add(new EmbeddedSymbol { Id = EntityId.New(), Definition = def });
            tx.Add(symbol);
            tx.Commit();
        }
        folio.Selection.Set(new[] { symbol.Id });
        Log(Text.Format("freebox.done", def.Name));
    }

    /// <summary>Définition d'une case libre : rectangle (0,0)-(w,h), désignation centrée, bornes au pas de 5 mm centrées sur les bords haut et bas.</summary>
    internal static SymbolDefinition FreeBoxDefinition(string key, string letter, string label, double w, double h, int top, int bottom)
    {
        var prims = new List<SymbolPrimitive>
        {
            new() { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(0, 0), new Point2(w, h)) },
        };
        if (label.Length > 0)
        {
            // Le texte de symbole est ancré à gauche : centrage approché (largeur moyenne d'un caractère ≈ 0,6 × hauteur).
            double th = Math.Clamp((w - 2) / (label.Length * 0.6), 1.5, 2.5);
            double x = Math.Max(1, (w - (label.Length * 0.6 * th)) / 2);
            prims.Add(new SymbolPrimitive { Kind = PrimitiveKind.Text, Points = ValueList.Of(new Point2(x, (h / 2) + (th / 2))), Text = label, TextHeight = th });
        }
        var pins = new List<ConnectionPoint>();
        void Row(int n, double y, string prefix)
        {
            double start = (w - ((n - 1) * 5)) / 2;
            start = Math.Round(start / 5) * 5;
            if (start <= 0 || start + ((n - 1) * 5) >= w) start = (w - ((n - 1) * 5)) / 2;
            for (int i = 0; i < n; i++) pins.Add(new ConnectionPoint { Id = prefix + (i + 1).ToString(CultureInfo.InvariantCulture), Label = prefix + (i + 1).ToString(CultureInfo.InvariantCulture), Position = new Point2(start + (i * 5), y) });
        }
        Row(top, 0, "E");
        Row(bottom, h, "S");
        return new SymbolDefinition
        {
            Key = key, Name = Text.Format("freebox.name", label.Length > 0 ? label : letter), Category = Text.Get("freebox.category"), FunctionLetter = letter,
            Role = SymbolRole.Generic, Primitives = prims.ToValueList(), ConnectionPoints = pins.ToValueList(),
        };
    }

    // ---------- outils ----------

    private static bool TryMm(string text, out double mm) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out mm) && double.IsFinite(mm) && mm > 0 && mm <= 2000;

    private static double Snap(double v) => Math.Round(v / 5) * 5;

    /// <summary>Centre de la vue en mm (centre du folio si la vue n'a pas encore de taille).</summary>
    private Point2 ViewCenter(FolioViewModel folio)
    {
        if (folio.ViewWidth > 0 && folio.ViewHeight > 0) return folio.Camera.ViewToWorld(folio.ViewWidth / 2, folio.ViewHeight / 2);
        return Doc.Get<Folio>(folio.FolioId) is { } f ? new Point2(f.Width / 2, f.Height / 2) : new Point2(100, 100);
    }

    /// <summary>Localisation effective d'un symbole et son origine (saisie, cadre, folio, projet), pour l'inspecteur.</summary>
    internal (string Value, LocationSource Source) EffectiveLocation(SymbolInstance sym, string own)
    {
        if (own.Trim().Length > 0) return (own.Trim(), LocationSource.Device);
        var frame = LocationFrames.Find(Doc.EntitiesOf(sym.FolioId).OfType<GraphicShape>(), sym.Position);
        if (frame != null) return (frame.Location!.Trim(), LocationSource.Frame);
        TagSettings s;
        try { s = TagSettings.FromSettings(Doc.Info?.Settings ?? ValueMap.Empty); }
        catch (FormatException) { return ("", LocationSource.None); }
        if (s.FolioLocation(sym.FolioId) is { } fl) return (fl, LocationSource.Folio);
        var (_, project) = s.FolioAspects(sym.FolioId);
        return project.Length > 0 ? (project, LocationSource.Project) : ("", LocationSource.None);
    }
}
