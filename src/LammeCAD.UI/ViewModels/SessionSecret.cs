using System.Security.Cryptography;
using System.Text;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Jeton de session du compte en ligne, chiffré par Windows (DPAPI, utilisateur courant) dans les réglages : une copie de « settings.json »
/// est inutilisable sur un autre poste ou par un autre utilisateur. Un jeton en clair d'une version antérieure reste lu, puis est réécrit chiffré.
/// </summary>
internal static class SessionSecret
{
    private const string Prefix = "dpapi:";

    public static string Protect(string token) => token.Length == 0 ? ""
        : Prefix + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));

    /// <summary>Jeton en clair ; vide si le contenu est illisible (réglages copiés d'un autre poste) : il faut alors se reconnecter.</summary>
    public static string Unprotect(string stored)
    {
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored[Prefix.Length..]), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; }
    }

    public static bool IsPlain(string stored) => stored.Length > 0 && !stored.StartsWith(Prefix, StringComparison.Ordinal);
}
