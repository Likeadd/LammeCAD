using LammeCAD.Domain.Symbols;

namespace LammeCAD.TestSupport;

/// <summary>Vrais symboles du dépôt (assets/symbols/iec : _reference.json + relay_*.json) pour les tests d'intégration.</summary>
internal static class RealSymbols
{
    public const string Coil = "iec.coil.contactor", ContactNo = "iec.contact.no", ContactNc = "iec.contact.nc",
        Power3P = "iec.contact.power3p", OffPageOut = "iec.flag.offpage_out", OffPageIn = "iec.term.flag_in", RelayCoil = "iec.relay.coil_aux", RelayNo = "iec.relay.contact_no";

    public static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    public static InMemorySymbolCatalog Catalog()
    {
        var dir = Path.Combine(Root(), "assets", "symbols", "iec");
        var files = new[] { Path.Combine(dir, "_reference.json"), Path.Combine(dir, "term_c.json") }.Concat(Directory.GetFiles(dir, "relay_*.json").Order(StringComparer.Ordinal));
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in files)
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols) catalog.Add(s);
        return catalog;
    }

    /// <summary>Toute la bibliothèque IEC du dépôt (macros de départ, spec 20).</summary>
    public static InMemorySymbolCatalog FullIec()
    {
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in Directory.GetFiles(Path.Combine(Root(), "assets", "symbols", "iec"), "*.json").Order(StringComparer.Ordinal))
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols) catalog.Add(s);
        return catalog;
    }
}
