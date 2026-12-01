using System.Text.Json.Serialization;

namespace LammeCAD.Application.Appearance;

/// <summary>
/// Choix de thème d'interface ; <see cref="System"/> suit Windows (contraste élevé d'abord, puis thème d'application).
/// <see cref="Monochrome"/> (noir et blanc) est hors du cycle de <c>view.theme.toggle</c>. Écrit en chaîne dans le JSON (ordre : ajouts en fin).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemeMode { Light, Dark, HighContrast, System, Monochrome }
