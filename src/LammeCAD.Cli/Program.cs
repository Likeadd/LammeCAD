using System.Text;
using LammeCAD.Cli;

// stdout et stderr en UTF-8 sans BOM, fins de ligne « \n » : sortie reproductible d'une machine à l'autre.
var utf8 = new UTF8Encoding(false);
using var stdout = new StreamWriter(Console.OpenStandardOutput(), utf8, 1 << 16) { NewLine = "\n", AutoFlush = false };
using var stderr = new StreamWriter(Console.OpenStandardError(), utf8, 1 << 12) { NewLine = "\n", AutoFlush = true };
var code = CliApp.Run(args, stdout, stderr, CliEnvironment.FromProcess());
stdout.Flush();
return code;
