using System.Windows.Markup;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI;

/// <summary>Extension XAML : <c>{local:T cle}</c> = chaîne localisée de <see cref="Text.Current"/> (évaluée au chargement de la fenêtre, langue fixée au démarrage).</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Text.Get(Key);
}
