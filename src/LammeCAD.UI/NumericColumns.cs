using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;

namespace LammeCAD.UI;

/// <summary>
/// Colonnes de nombres d'une grille : valeurs et en-tête à droite, chiffres de même largeur. Les colonnes sont reconnues à leur contenu,
/// car la plupart des tableaux (rapports, puissance, implantation) ont des colonnes fixées par les données.
/// </summary>
internal static class NumericColumns
{
    /// <summary>Lignes lues par colonne : assez pour juger, borné pour les longs rapports.</summary>
    private const int Sample = 200;

    // nombre entier ou décimal, milliers séparés par une espace, unité courte éventuelle ; « 042 » reste un repère, pas une quantité
    private static readonly Regex Number = new(@"^[-+\u2212]?(?:0|[1-9]\d*|[1-9]\d{0,2}(?:[ \u00A0\u202F]\d{3})+)(?:[.,]\d+)?(?:[ \u00A0\u202F][%°\p{L}²³·/]{1,6})?$", RegexOptions.CultureInvariant);

    internal static bool IsNumber(string? text) => text != null && Number.IsMatch(text.Trim());

    /// <summary>Vrai si toutes les valeurs renseignées sont des nombres (« ? » = valeur inconnue, neutre) et qu'il y en a au moins une.</summary>
    internal static bool AreNumbers(IEnumerable<string?> values)
    {
        bool any = false;
        foreach (var v in values)
        {
            if (string.IsNullOrWhiteSpace(v) || v is "?" or "-" or "—") continue;
            if (!IsNumber(v)) return false;
            any = true;
        }
        return any;
    }

    /// <summary>Suit les lignes et les colonnes de la grille ; plusieurs changements de suite donnent un seul passage, au repos.</summary>
    public static DataGrid Track(DataGrid grid)
    {
        bool queued = false;
        void Queue()
        {
            if (queued) return;
            queued = true;
            grid.Dispatcher.BeginInvoke(() => { queued = false; Align(grid); }, DispatcherPriority.Background);
        }
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => Queue();
        grid.Columns.CollectionChanged += (_, _) => Queue();
        grid.Loaded += (_, _) => Queue();
        return grid;
    }

    internal static void Align(DataGrid grid)
    {
        var rows = grid.Items.Cast<object>().Where(r => r != CollectionView.NewItemPlaceholder).Take(Sample).ToList();
        if (rows.Count == 0) return;
        foreach (var column in grid.Columns.OfType<DataGridTextColumn>())
        {
            if (column.Binding is not Binding { Path.Path: { Length: > 0 } path }) continue;
            Set(grid, column, AreNumbers(rows.Select(r => Value(r, path))));
        }
    }

    private static string? Value(object row, string path)
    {
        int open = path.IndexOf('[');
        var property = TypeDescriptor.GetProperties(row)[open < 0 ? path : path[..open]];
        var value = property?.GetValue(row);
        if (open >= 0)
            value = value is IReadOnlyList<string> cells && int.TryParse(path[(open + 1)..^1], out int i) && i < cells.Count ? cells[i] : null;
        return Convert.ToString(value, System.Globalization.CultureInfo.CurrentCulture);
    }

    private static readonly DependencyProperty NumericProperty = DependencyProperty.RegisterAttached("Numeric", typeof(bool), typeof(NumericColumns), new PropertyMetadata(false));

    internal static bool IsNumeric(DataGridColumn column) => (bool)column.GetValue(NumericProperty);

    internal static void Set(DataGrid grid, DataGridTextColumn column, bool numeric)
    {
        if (IsNumeric(column) == numeric) return;
        column.SetValue(NumericProperty, numeric);
        if (!numeric)
        {
            column.ClearValue(DataGridBoundColumn.ElementStyleProperty);
            column.ClearValue(DataGridColumn.HeaderStyleProperty);
            return;
        }
        var cell = new Style(typeof(TextBlock), column.ElementStyle);
        cell.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        cell.Setters.Add(new Setter(Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular));
        column.ElementStyle = cell;
        var header = new Style(typeof(DataGridColumnHeader), grid.TryFindResource(typeof(DataGridColumnHeader)) as Style);
        header.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
        column.HeaderStyle = header;
    }
}
