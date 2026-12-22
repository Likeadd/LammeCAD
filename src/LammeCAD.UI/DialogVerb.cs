using LammeCAD.Application.Localization;

namespace LammeCAD.UI;

/// <summary>
/// Libellé du bouton de validation d'une boîte : l'action annoncée par son titre (« Supprimer le calque » : « Supprimer »).
/// Un titre qui n'est pas une action (« Propriétés du câble… ») donne « Appliquer ».
/// </summary>
internal static class DialogVerb
{
    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Affecter", "Ajouter", "Aller", "Apparier", "Appliquer", "Calculer", "Choisir", "Créer", "Déplacer", "Désigner", "Dupliquer", "Enregistrer", "Envoyer",
        "Exporter", "Générer", "Insérer", "Lier", "Modifier", "Ponter", "Poser", "Raccorder", "Rattacher", "Rechercher", "Remplacer", "Renommer", "Renuméroter",
        "Réordonner", "Répéter", "Retirer", "Revenir", "Supprimer",
        "Add", "Apply", "Assign", "Attach", "Bridge", "Calculate", "Choose", "Connect", "Create", "Delete", "Designate", "Duplicate", "Edit", "Export", "Find",
        "Generate", "Go", "Insert", "Link", "Mate", "Move", "Place", "Remove", "Rename", "Renumber", "Reorder", "Repeat", "Replace", "Save", "Search", "Send",
    };

    private static readonly HashSet<string> New = new(StringComparer.OrdinalIgnoreCase) { "Nouveau", "Nouvel", "Nouvelle", "New" };

    public static string For(string title)
    {
        if (title == Text.Get("cloud.signin.title")) return Text.Get("dialog.verb.signin");
        if (title == Text.Get("cmd.edit.find.replace")) return title.TrimEnd('…');
        var first = title.Split(new[] { ' ', '…' }, 2)[0];
        if (New.Contains(first)) return Text.Get("dialog.verb.create");
        return Verbs.Contains(first) ? first : Text.Get("dialog.verb.apply");
    }
}
