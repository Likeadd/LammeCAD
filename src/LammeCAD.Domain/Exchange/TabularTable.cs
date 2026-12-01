namespace LammeCAD.Domain.Exchange;

/// <summary>Ligne lue d'un fichier tabulaire. <see cref="Line"/> = numéro de ligne du fichier (1 = en-tête).</summary>
public sealed record TabularLine(int Line, ValueList<string> Cells);

/// <summary>Provenance d'une table : fichier, format, encodage et séparateur détectés (affichés et forçables dans l'aperçu).</summary>
public sealed record TabularSource(string FileName, string Format, string Encoding, char? Delimiter, string? Sheet, ValueList<ImportMessage> ReadMessages);

/// <summary>Table neutre produite par l'Infrastructure : cellules déjà restaurées (<c>SpreadsheetText.Restore</c>), jamais rognées.</summary>
public sealed record TabularTable(ValueList<string> Header, ValueList<TabularLine> Rows, TabularSource Source);

public enum ImportSeverity { Error, Warning, Info }

/// <summary>Message d'import. <see cref="Column"/> vide = ligne entière ; <see cref="Line"/> 0 = fichier.</summary>
public sealed record ImportMessage(int Line, string Column, ImportSeverity Severity, string Code, string Text);
