using System.Text;

namespace LammeCAD.Application.Help;

/// <summary>Composant livré sans être un paquet NuGet : moteur natif, police, runtime.</summary>
/// <param name="Name">Nom affiché.</param>
/// <param name="Version">Version ; « {0} » : celle du paquet <paramref name="Carrier"/>.</param>
/// <param name="License">Intitulé de la licence.</param>
/// <param name="Copyright">Titulaires des droits.</param>
/// <param name="Carrier">Paquet livré qui l'apporte (nul : apporté par la publication autonome .NET).</param>
/// <param name="Files">Textes de licence, voir <see cref="ThirdPartyNotices.Generate"/>.</param>
public sealed record NativeComponent(string Name, string Version, string License, string Copyright, string? Carrier, params string[] Files)
{
    /// <summary>Version affichée ; échec explicite si le paquet porteur n'est plus livré.</summary>
    internal string ShownVersion(IReadOnlyList<ShippedPackage> shipped) => Carrier == null ? Version : string.Format(System.Globalization.CultureInfo.InvariantCulture, Version,
        (shipped.FirstOrDefault(p => p.Id.Equals(Carrier, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"composant natif {Name} : le paquet {Carrier} n'est plus livré, mettre la table à jour")).Version);
}

/// <summary>
/// Génère <c>THIRD-PARTY-NOTICES.txt</c> : composants livrés (nom, version, droits) et texte complet de leurs licences, chaque texte une seule fois.
/// Licence, fichier ou version inconnus : échec explicite.
/// </summary>
public static class ThirdPartyNotices
{
    public const string FileName = "THIRD-PARTY-NOTICES.txt";
    /// <summary>Version du runtime .NET dont les textes sont dans <c>build/licenses</c> ; <c>build/publish.ps1</c> signale une version publiée différente.</summary>
    public const string DotNetRuntimeVersion = "8.0.33";

    private const string Ms = "Copyright (c) .NET Foundation and Contributors. All rights reserved.";

    // À revérifier à chaque mise à jour de paquet (la table n'est pas un avis juridique).
    public static readonly IReadOnlyList<NativeComponent> Natives = new NativeComponent[]
    {
        new(".NET Runtime (win-x64)", DotNetRuntimeVersion, "MIT", Ms, null, "repo:dotnet-runtime-LICENSE.txt", "repo:dotnet-runtime-THIRD-PARTY-NOTICES.txt"),
        new("Windows Desktop Runtime / WPF (win-x64)", DotNetRuntimeVersion, "MIT", Ms, null, "repo:dotnet-runtime-LICENSE.txt"),
        new("Binaires Windows du runtime sous licence Microsoft : coreclr.dll, Microsoft.DiaSymReader.Native.amd64.dll, PresentationNative_cor3.dll, vcruntime140_cor3.dll, wpfgfx_cor3.dll",
            DotNetRuntimeVersion, "Microsoft .NET Library License", "Copyright (c) Microsoft Corporation. All rights reserved.", null, "repo:dotnet-library-license.txt"),
        new("D3DCompiler_47_cor3.dll (WPF)", DotNetRuntimeVersion, "Windows SDK License : https://learn.microsoft.com/legal/windows-sdk/license", "Copyright (c) Microsoft Corporation. All rights reserved.", null),
        new("SQLite (e_sqlite3.dll)", "3.54.0 (SQLitePCLRaw {0})", "Domaine public (aucune licence requise) : https://www.sqlite.org/copyright.html", "Aucun : code placé dans le domaine public par ses auteurs", "SQLitePCLRaw.lib.e_sqlite3"),
        new("Skia et ses dépendances (libSkiaSharp.dll)", "compilé pour SkiaSharp {0}", "BSD-3-Clause (Skia) ; autres licences dans le texte joint", "Copyright (c) 2011 Google Inc. All rights reserved.",
            "SkiaSharp.NativeAssets.Win32", "pkg:SkiaSharp.NativeAssets.Win32/THIRD-PARTY-NOTICES.txt"),
        new("Skia et ses dépendances (QuestPdfSkia.dll)", "compilé pour QuestPDF {0}", "BSD-3-Clause (Skia) ; autres licences dans les textes joints", "Copyright (c) 2011 Google Inc. All rights reserved.",
            "QuestPDF", new[] { "skia", "emsdk", "expat", "harfbuzz", "icu", "libjpeg-turbo", "libpng", "libwebp", "ninja-build", "wuffs", "zlib" }
                .Select(n => $"pkg:QuestPDF/ExternalDependencyLicenses/{n}.txt").ToArray()),
        new("Police Lato", "fournie par QuestPDF {0}", "SIL OFL 1.1", "Voir l'en-tête du texte joint", "QuestPDF", "pkg:QuestPDF/LatoFont/OFL.txt"),
    };

    /// <param name="shipped">Paquets livrés (<see cref="LicensesDoc.ReadShipped"/>).</param>
    /// <param name="read">Lit un texte : <c>pkg:Paquet/chemin</c> (dossier du paquet à sa version livrée) ou <c>repo:fichier</c> (<c>build/licenses</c>).</param>
    public static string Generate(IReadOnlyList<ShippedPackage> shipped, Func<string, string> read)
    {
        ArgumentNullException.ThrowIfNull(shipped);
        ArgumentNullException.ThrowIfNull(read);
        var texts = new List<(string Text, List<string> Users, string Origin)>();
        int Add(string file, string user)
        {
            var t = read(file).TrimStart('﻿').Replace("\r\n", "\n").Trim('\n', ' ');
            if (t.Length == 0) throw new InvalidOperationException($"texte de licence vide : {file}");
            int i = texts.FindIndex(x => x.Text == t);
            if (i < 0) { texts.Add((t, new(), Origin(file))); i = texts.Count - 1; }
            if (!texts[i].Users.Contains(user)) texts[i].Users.Add(user);
            return i + 1;
        }

        var list = new StringBuilder();
        void Entry(string name, string version, string license, string copyright, IEnumerable<string> files)
        {
            var refs = files.Select(f => "[" + Add(f, name) + "]").Distinct().ToList();
            list.Append($"* {name}\n    Version   : {version}\n    Licence   : {license}\n    Copyright : {copyright}\n");
            if (refs.Count > 0) list.Append($"    Textes    : {string.Join(" ", refs)}\n");
            list.Append('\n');
        }

        foreach (var p in shipped)
        {
            var k = LicensesDoc.Check(p.Id, p.Version, LicensesDoc.Known);
            if (k.Commercial || k.Files.Count == 0 || k.Copyright.Length == 0)
                throw new InvalidOperationException($"mentions incomplètes pour le paquet livré {p.Id} {p.Version} : compléter la table de licences connues");
            Entry(p.Id, p.Version, k.License, k.Copyright, k.Files.Select(f => f.StartsWith("repo:", StringComparison.Ordinal) ? f : $"pkg:{p.Id}/{f}"));
        }
        foreach (var n in Natives)
            Entry(n.Name, n.ShownVersion(shipped), n.License, n.Copyright, n.Files);

        var sb = new StringBuilder();
        sb.Append("LammeCAD - MENTIONS DES COMPOSANTS TIERS / THIRD-PARTY NOTICES\n\n");
        sb.Append("LammeCAD est un logiciel propriétaire. Il contient les composants tiers ci-dessous, qui restent soumis à leurs propres licences.\n");
        sb.Append("LammeCAD is proprietary software. It includes the third-party components listed below, which remain under their own licences.\n\n");
        sb.Append("Fichier généré (ThirdPartyNotices.cs) : ne pas modifier à la main. Les numéros entre crochets renvoient aux textes complets, plus bas.\n\n");
        sb.Append(Rule).Append("COMPOSANTS LIVRÉS / SHIPPED COMPONENTS\n").Append(Rule).Append('\n').Append(list);
        for (int i = 0; i < texts.Count; i++)
        {
            sb.Append(Rule).Append($"[{i + 1}] {string.Join(", ", texts[i].Users)}\nSource du texte : {texts[i].Origin}\n").Append(Rule);
            sb.Append('\n').Append(texts[i].Text).Append("\n\n");
        }
        return sb.ToString();
    }

    private static readonly string Rule = new string('=', 80) + "\n";

    private static string Origin(string file) => file switch
    {
        "repo:MIT.txt" => "texte standard SPDX « MIT » (le paquet ne contient pas de fichier de licence)",
        "repo:Apache-2.0.txt" => "texte standard SPDX « Apache-2.0 » (le paquet ne contient pas de fichier de licence)",
        "repo:dotnet-library-license.txt" => "LICENSE.txt de la distribution .NET pour Windows",
        _ when file.StartsWith("repo:", StringComparison.Ordinal) => $"paquet Microsoft.NETCore.App.Runtime.win-x64 {DotNetRuntimeVersion}",
        _ => "paquet " + file["pkg:".Length..],
    };
}
