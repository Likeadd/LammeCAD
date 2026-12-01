using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;

namespace LammeCAD.Application.Plc;

/// <summary>
/// Modèles d'automate disponibles (fichiers <c>lammecad-plc/1</c> déjà lus). Le chargement depuis un dossier relève de l'Infrastructure ;
/// <see cref="Generic"/> est le jeu générique en mémoire (aucune donnée de constructeur) utilisé tant qu'aucun fichier n'est fourni.
/// </summary>
public sealed class PlcTemplateLibrary
{
    private readonly List<PlcTemplateFile> _files = new();

    public IReadOnlyList<PlcTemplateFile> Files => _files;

    /// <summary>Ajoute un fichier ; une famille déjà présente est remplacée.</summary>
    public void Add(PlcTemplateFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _files.RemoveAll(f => string.Equals(f.Family, file.Family, StringComparison.Ordinal));
        _files.Add(file);
    }

    public PlcTemplateFile? FindFamily(string family) => _files.FirstOrDefault(f => string.Equals(f.Family, family, StringComparison.Ordinal));

    public PlcModuleTemplate? Find(string family, string key) => FindFamily(family)?.Find(key);

    public static PlcTemplateLibrary Generic()
    {
        var lib = new PlcTemplateLibrary();
        lib.Add(new PlcTemplateFile
        {
            Family = "Automate modulaire générique", Manufacturer = "Générique",
            Modules = ValueList.Of(
                new PlcModuleTemplate { Key = "gen.di16", Name = "16 entrées TOR 24 V CC", Blocks = ValueList.Of(new IoBlock(IoType.DI, 16)) },
                new PlcModuleTemplate { Key = "gen.do16", Name = "16 sorties TOR 24 V CC", Blocks = ValueList.Of(new IoBlock(IoType.DO, 16)) },
                new PlcModuleTemplate { Key = "gen.mix", Name = "8 DI / 8 DO", Blocks = ValueList.Of(new IoBlock(IoType.DI, 8), new IoBlock(IoType.DO, 8)) },
                new PlcModuleTemplate { Key = "gen.ai4", Name = "4 entrées analogiques", Blocks = ValueList.Of(new IoBlock(IoType.AI, 4)) }),
        });
        return lib;
    }
}
