using System.Reflection;

namespace LammeCAD.Application.Help;

public static class AboutInfo
{
    /// <summary>Version de l'assemblage (sans suffixe de métadonnées de build).</summary>
    public static string VersionOf(Assembly a)
    {
        var v = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? a.GetName().Version?.ToString() ?? "?";
        var plus = v.IndexOf('+');
        return plus < 0 ? v : v[..plus];
    }
}
