using LammeCAD.Domain.Symbols;

// Usage : SymbolCheck <fichier.json|dossier> [...]   — code de sortie 0 = tout est valide.
var files = new List<string>();
foreach (var a in args)
{
    if (Directory.Exists(a)) files.AddRange(Directory.GetFiles(a, "*.json", SearchOption.AllDirectories));
    else files.Add(a);
}
if (files.Count == 0) { Console.Error.WriteLine("Usage : SymbolCheck <fichier|dossier> ..."); return 2; }

var all = new List<SymbolDefinition>();
int bad = 0;
foreach (var f in files.OrderBy(x => x))
{
    try
    {
        var lib = SymbolJson.ParseLibrary(File.ReadAllText(f));
        var errs = SymbolValidator.ValidateLibrary(lib.Symbols);
        Console.WriteLine($"{(errs.Count == 0 ? "OK  " : "KO  ")} {Path.GetFileName(f)} : {lib.Symbols.Count} symboles, {errs.Count} erreur(s)");
        foreach (var e in errs.Take(40)) Console.WriteLine("     " + e);
        bad += errs.Count;
        all.AddRange(lib.Symbols);
    }
    catch (Exception ex) { Console.WriteLine($"KO   {Path.GetFileName(f)} : JSON illisible — {ex.Message}"); bad++; }
}
var dup = all.GroupBy(s => s.Key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
foreach (var d in dup) { Console.WriteLine($"KO   clé en double entre fichiers : {d}"); bad++; }
Console.WriteLine($"TOTAL : {all.Count} symboles, {bad} erreur(s)");
return bad == 0 ? 0 : 1;
