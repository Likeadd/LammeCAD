using System.Diagnostics;
using ACadSharp;
using ACadSharp.IO;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;

namespace LammeCAD.Infrastructure.Import;

/// <summary>
/// Passage d'un dessin <c>.dwg</c> au DXF ASCII et retour (bibliothèque ACadSharp, MIT, ADR-0024). Le reste de l'application ne connaît que le DXF :
/// un <c>.dwg</c> suit donc le lecteur borné <see cref="LammeCAD.Domain.Exchange.Dxf.DxfReader"/>, avec les mêmes limites et le même rapport.
/// Entrée non fiable : la bibliothèque ne borne ni sa mémoire ni sa durée sur un fichier abîmé. L'application la fait donc travailler dans un processus à part
/// (<see cref="HostExecutable"/>), à mémoire plafonnée et arrêté au bout de <see cref="ReadTimeout"/> : le projet ouvert ne risque rien.
/// </summary>
public static class DwgConverter
{
    /// <summary>Premier argument du processus de conversion ; suivent le <c>.dwg</c> à lire et le DXF à écrire.</summary>
    public const string ChildArgument = "--convert-dwg";

    /// <summary>Version écrite : 2010 (<c>AC1024</c>), textes Unicode, lue par les logiciels de dessin courants.</summary>
    private const ACadVersion WrittenVersion = ACadVersion.AC1024;

    private const int ExitDone = 0, ExitTooBig = 3, ExitUnreadable = 4;

    /// <summary>Plafond de mémoire du processus de conversion (1 Gio, en hexadécimal comme l'attend le runtime .NET).</summary>
    private const string ChildHeapLimit = "40000000";

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Exécutable relancé avec <see cref="ChildArgument"/> pour chaque lecture ; nul : lecture dans le processus courant (tests).</summary>
    public static string? HostExecutable { get; set; }

    /// <summary>Signature d'un <c>.dwg</c> (<c>AC10</c> suivi de la version).</summary>
    public static bool IsDwg(ReadOnlySpan<byte> head) => head.StartsWith("AC10"u8);

    /// <summary>DXF ASCII équivalent. Fichier abîmé, trop complexe ou trop grand une fois converti : <see cref="ImportException"/>.</summary>
    public static byte[] ToDxf(byte[] dwg)
    {
        ArgumentNullException.ThrowIfNull(dwg);
        return HostExecutable is { } host ? ConvertApart(host, dwg) : Convert(dwg);
    }

    /// <summary>Point d'entrée du processus de conversion : code de sortie, ou nul si <paramref name="args"/> ne demande pas de conversion.</summary>
    public static int? RunChild(IReadOnlyList<string> args)
    {
        if (args.Count != 3 || args[0] != ChildArgument) return null;
        try
        {
            File.WriteAllBytes(args[2], Convert(File.ReadAllBytes(args[1])));
            return ExitDone;
        }
        catch (ImportException ex) { return ex.Code == TooBig().Code ? ExitTooBig : ExitUnreadable; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ExitUnreadable; }
    }

    private static byte[] ConvertApart(string host, byte[] dwg)
    {
        var folder = Directory.CreateTempSubdirectory("lammecad-dwg-").FullName;
        try
        {
            string source = Path.Combine(folder, "source.dwg"), result = Path.Combine(folder, "result.dxf");
            File.WriteAllBytes(source, dwg);
            var start = new ProcessStartInfo(host) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder };
            foreach (var a in new[] { ChildArgument, source, result }) start.ArgumentList.Add(a);
            start.Environment["DOTNET_GCHeapHardLimit"] = ChildHeapLimit;
            using var child = Process.Start(start) ?? throw new IOException("lecture du fichier DWG impossible à lancer");
            if (!child.WaitForExit(ReadTimeout))
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
                throw Unreadable();
            }
            if (child.ExitCode == ExitTooBig) throw TooBig();
            if (child.ExitCode != ExitDone) throw Unreadable();   // y compris un arrêt brutal faute de mémoire
            return File.ReadAllBytes(result);
        }
        catch (System.ComponentModel.Win32Exception ex) { throw new IOException("lecture du fichier DWG impossible à lancer : " + ex.Message, ex); }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* dossier temporaire : nettoyé par Windows */ }
        }
    }

    private static byte[] Convert(byte[] dwg)
    {
        try
        {
            using var input = new MemoryStream(dwg, writable: false);
            // Au premier objet illisible, refus : mieux qu'un dessin silencieusement incomplet.
            var document = DwgReader.Read(input, new DwgReaderConfiguration { Failsafe = false });
            using var output = new BoundedStream(DxfLimits.MaxFileBytes);
            DxfWriter.Write(output, document, binary: false);
            return output.ToArray();
        }
        catch (ImportException) { throw; }
        catch (Exception) { throw Unreadable(); }   // la bibliothèque lève des types variés sur un fichier abîmé (index, conversion, mémoire…)
    }

    /// <summary>Convertit un DXF écrit par LammeCAD (entrée sûre). Panne de la bibliothèque : <see cref="IOException"/>.</summary>
    public static byte[] FromDxf(byte[] dxf)
    {
        ArgumentNullException.ThrowIfNull(dxf);
        try
        {
            using var input = new MemoryStream(dxf, writable: false);
            var document = ACadSharp.IO.DxfReader.Read(input);
            RestoreCenters(document, dxf);
            document.CreateDefaults();   // un DXF R12 ne déclare ni styles de cote ni présentations, obligatoires en DWG
            document.Header.Version = WrittenVersion;
            document.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Millimeters;
            using var output = new MemoryStream();
            DwgWriter.Write(output, document, new DwgWriterConfiguration { CloseStream = false });
            return output.ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new IOException("conversion en DWG impossible : exportez en DXF", ex);
        }
    }

    /// <summary>
    /// ACadSharp 3.8.67 perd le centre des cercles et des arcs d'un DXF R12 (tous à l'origine) : on le reprend de notre propre lecture, dans l'ordre du fichier.
    /// </summary>
    private static void RestoreCenters(CadDocument document, byte[] dxf)
    {
        var model = LammeCAD.Domain.Exchange.Dxf.DxfReader.Read(dxf);
        var centers = model.Value?.Entities.Where(e => e is DxfCircle or DxfArc).Select(e => e is DxfArc a ? a.C : ((DxfCircle)e).C).ToList() ?? new List<DxfPoint>();
        var circles = document.Entities.OfType<ACadSharp.Entities.Circle>().ToList();   // un arc est un cercle partiel dans la bibliothèque
        if (circles.Count != centers.Count) throw new InvalidDataException("cercles et arcs non retrouvés");
        for (int i = 0; i < circles.Count; i++) circles[i].Center = new CSMath.XYZ(centers[i].X, centers[i].Y, 0);
    }

    private static ImportException Unreadable() =>
        new("fichier DWG illisible, protégé ou trop complexe : enregistrez-le en DXF dans votre logiciel de dessin, puis importez-le", 0, "file.dwg.read");

    private static ImportException TooBig() =>
        new($"dessin de plus de {DxfLimits.MaxFileBytes / (1024 * 1024)} Mio une fois converti en DXF : refusé", 0, "file.too-big");

    /// <summary>Tampon mémoire qui refuse de grossir au-delà de la borne (un petit fichier compressé peut produire un DXF énorme).</summary>
    private sealed class BoundedStream(long max) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }

        private void Check(int count)
        {
            if (Position + count > max) throw TooBig();
        }
    }
}
