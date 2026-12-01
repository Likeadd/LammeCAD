using LammeCAD.Application.Blocks;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Blocks;
using LammeCAD.Infrastructure.Blocks;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>block.create</c> (tests, scripts) : nom, catégorie, description ; <see cref="Overwrite"/> remplace un bloc de même nom sans question.</summary>
public sealed record BlockCreateArgs(string Name, string Category = "", string Description = "", bool Overwrite = false);

/// <summary>Paramètre de <c>block.insert</c> : nom du bloc de la bibliothèque (sans paramètre, la fenêtre de la bibliothèque s'ouvre).</summary>
public sealed record BlockInsertArgs(string Name);

/// <summary>Action de <c>block.library</c>.</summary>
public enum BlockLibraryAction { Rename, Delete, Import, Export }

/// <summary>
/// Paramètre de <c>block.library</c> : <see cref="Target"/> = nouveau nom (renommer) ou chemin du fichier (importer, exporter) ; vide = demandé à l'utilisateur.
/// <see cref="Confirmed"/> : suppression sans question.
/// </summary>
public sealed record BlockLibraryArgs(BlockLibraryAction Action, string Name = "", string Target = "", bool Confirmed = false);

/// <summary>Blocs réutilisables (spec P14 L4-c, menu « Insertion », F-13) : création depuis la sélection, bibliothèque utilisateur, insertion.</summary>
public sealed partial class MainViewModel
{
    private BlockLibraryStore? _blockStore;
    private BlockService? _blockSvc;
    private LammeCAD.Application.Clipboard.ClipboardService? _blockSvcFor;

    /// <summary>Ouvre la fenêtre de la bibliothèque (<c>true</c> : mode insertion) ; nul = aucune fenêtre (tests).</summary>
    public Action<MainViewModel, bool>? BlockWindowOpener { get; set; } = BlockWindows.Show;

    /// <summary>Bibliothèque de blocs de l'utilisateur ; les fichiers omis sont journalisés dans le panneau Résultats.</summary>
    public BlockLibraryStore BlockStore => _blockStore ??= new BlockLibraryStore(_opt.BlocksDirectory, Log);

    /// <summary>Service des blocs du document courant (suit le <see cref="ClipboardSvc"/> recréé à chaque changement de document).</summary>
    public BlockService BlockSvc
    {
        get
        {
            if (_blockSvc == null || !ReferenceEquals(_blockSvcFor, ClipboardSvc))
            {
                _blockSvc = new BlockService(Doc, ClipboardSvc);
                _blockSvcFor = ClipboardSvc;
            }
            return _blockSvc;
        }
    }

    private void RegisterBlockCommands()
    {
        const string I = "Insertion", M = "F-13";
        Reg("block.create", "Créer un bloc", I, M, null, p => CreateBlock(p as BlockCreateArgs), HasSelection, sep: true);
        Reg("block.insert", "Insérer un bloc", I, M, null, p => InsertBlock(p as BlockInsertArgs), HasFolio);
        Reg("block.library", "Bibliothèque de blocs", I, M, null, p => BlockLibrary(p as BlockLibraryArgs));
    }

    private void CreateBlock(BlockCreateArgs? given)
    {
        var f = ActiveFolio!;
        var args = given;
        if (args == null)
        {
            string name = "", category = "", description = "";
            var fields = new List<FormField>
            {
                new(Text.Get("p14.l4c.create.name"), () => name, v => name = v.Trim()),
                new(Text.Get("p14.l4c.create.category"), () => category, v => category = v.Trim()),
                new(Text.Get("p14.l4c.create.description"), () => description, v => description = v.Trim()),
            };
            if (!Ui.EditForm(Text.Get("cmd.block.create"), fields, () => BlockCodec.ValidateHeader(new BlockHeader(name, description, category, DateTimeOffset.UtcNow)))) return;
            args = new BlockCreateArgs(name, category, description);
        }
        var header = new BlockHeader(args.Name.Trim(), args.Description.Trim(), args.Category.Trim(), DateTimeOffset.UtcNow);
        var r = BlockSvc.Create(f.FolioId, f.Selection.Ids.ToList(), header);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var block = r.Value!;
        bool exists = BlockStore.List().Any(e => string.Equals(e.Header.Name, header.Name, StringComparison.OrdinalIgnoreCase));
        if (exists && !args.Overwrite && !Ui.AskYesNo(Text.Format("p14.l4c.create.replace", header.Name), warning: true)) return;
        if (BlockStore.Save(block, overwrite: exists) is { } err) { Refuse(err); return; }
        Log(Text.Format("p14.l4c.create.done", header.Name, block.Fragment.Items.Count));
        if (BlockSvc.LostLinks(block) is > 0 and var lost) Log(Text.Format("p14.l4c.create.lostlinks", lost));
    }

    private void InsertBlock(BlockInsertArgs? args)
    {
        if (args == null) { BlockWindowOpener?.Invoke(this, true); return; }
        var r = BlockStore.Load(args.Name);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var block = r.Value!;
        var f = ActiveFolio!;
        f.SetTool(new PasteTool(f.Context, ClipboardSvc, block.Fragment, ReportPaste, BlockService.InsertionName(block)));
        Log(Text.Format("p14.l4c.insert.hint", block.Header.Name));
    }

    private void BlockLibrary(BlockLibraryArgs? args)
    {
        if (args == null) { BlockWindowOpener?.Invoke(this, false); return; }
        switch (args.Action)
        {
            case BlockLibraryAction.Rename:
            {
                var target = args.Target.Length > 0 ? args.Target : Ui.PromptText(Text.Get("p14.l4c.library.rename.title"), Text.Get("p14.l4c.library.rename.label"), args.Name);
                if (string.IsNullOrWhiteSpace(target)) return;
                if (BlockStore.Rename(args.Name, target.Trim()) is { } err) Refuse(err);
                else Log(Text.Format("p14.l4c.library.renamed", args.Name, target.Trim()));
                break;
            }
            case BlockLibraryAction.Delete:
            {
                if (!args.Confirmed && !Ui.AskYesNo(Text.Format("p14.l4c.library.delete.confirm", args.Name), warning: true)) return;
                if (BlockStore.Delete(args.Name) is { } err) Refuse(err);
                else Log(Text.Format("p14.l4c.library.deleted", args.Name));
                break;
            }
            case BlockLibraryAction.Import:
            {
                var path = args.Target.Length > 0 ? args.Target : Ui.PickOpenFile(Text.Get("p14.l4c.filter"), Text.Get("p14.l4c.library.import.title"));
                if (string.IsNullOrEmpty(path)) return;
                var r = BlockStore.Import(path);
                if (!r.IsOk) Refuse(Text.Format("p14.l4c.library.import.refused", r.Error!));
                else Log(Text.Format("p14.l4c.library.imported", r.Value!.Header.Name));
                break;
            }
            case BlockLibraryAction.Export:
            {
                var path = args.Target.Length > 0 ? args.Target : Ui.PickSaveFile(Text.Get("p14.l4c.filter"), Text.Get("p14.l4c.library.export.title"), BlockLibraryStore.Extension, args.Name);
                if (string.IsNullOrEmpty(path)) return;
                if (BlockStore.Export(args.Name, path) is { } err) Refuse(err);
                else Log(Text.Format("p14.l4c.library.exported", args.Name, path));
                break;
            }
        }
    }
}
