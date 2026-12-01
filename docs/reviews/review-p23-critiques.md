# Revue critique P22/P23 (relecture indépendante)

Périmètre : commits `ca52dcc`..`14d2f36` (macros du projet, logo/révisions du cartouche, dossier, dessin rapide, implantation, BMEcat, import E/S, génération de folios, navigation PDF).
Tests ciblés exécutés : Application 82/82, Infrastructure 30/30, Rendering 16/16, Domain 82/82 (tous verts).
Sondes hors dépôt : export PDF avec sections + PDF/A relu par pypdf (strict) et PyMuPDF ; BMEcat à produit unique géant ; aller-retour JSON d'une image.

## Bloquant

Aucun.

## Majeur

### M1. Génération de folios : les lignes refusées à la lecture (formule, valeur d'erreur Excel) disparaissent sans message
- `src/LammeCAD.Application/Generation/FolioGenerationService.cs:97-176` (`Plan`) et `src/LammeCAD.UI/ViewModels/MainViewModel.Generation.cs:27-46`.
- `TabularReader.ReadExcel` (l. 325-345) écarte la ligne et range le motif dans `TabularTable.Source.ReadMessages`. Ni `Plan` ni la commande ne lisent ces messages.
- Scénario : un classeur de 10 départs dont la ligne 7 porte `=1+1` dans « Puissance ». L'aperçu annonce « 9 insérées, 0 erreur », il en est de même après l'application, et le départ 7 manque au schéma sans aucun signal.
- Le test `FolioGenerationUiTests.Excel_file_with_formula_cell_refuses_that_row_and_default_macro_applies` vérifie seulement l'absence du texte, pas qu'un message soit produit.
- Correction : passer `table.Source.ReadMessages` (gravité Error, ligne > 0) dans `GenerationPlan.Messages` (ou les ajouter comme lignes refusées) et les compter dans `Errors`.
- Test : même classeur. Attendre `preview.Errors == 1`, puis un message citant la ligne 3 et « formule ».

### M2. BMEcat : un seul produit est chargé entier en mémoire, sans limite propre
- `src/LammeCAD.Infrastructure/Articles/BmecatReader.cs:102` : `XElement.Load(r.ReadSubtree())`. La seule borne est la taille du fichier (`DefaultMaxBytes` = 2 Gio, valeur utilisée par l'UI, `MainViewModel.CatalogImport.cs:41`).
- Mesure : un fichier de 38 Mio contenant un seul `<PRODUCT>` de 10 M éléments vides donne un pic de 648 Mio (environ x17). Un fichier hostile de 1 à 2 Gio (accepté par la limite) provoque donc une `OutOfMemoryException`, qui n'est pas interceptée (`InvalidDataException` seulement), et le poste se met à saturer. Le commentaire « un seul produit à la fois en mémoire » ne protège pas de ce cas.
- Correction : borner chaque produit avant de l'accepter (nombre de nœuds et de caractères lus dans le sous-arbre, par exemple 1 Mo / 10 000 nœuds), ce qui donne une ligne refusée ou une `InvalidDataException`. Ramener aussi la limite par défaut à une valeur réaliste (200 à 500 Mo).
- Test : un `<PRODUCT>` de 2 M `<a/>` doit renvoyer une ligne refusée ou une `InvalidDataException`, sans dépasser un budget mémoire.

## Mineur

- **m1. Nom d'image tronqué au milieu d'une paire de substitution.** `ImageFormats.Create` (`src/LammeCAD.Domain/Entities/ImageFormats.cs`, `name[..128]`) peut couper une paire. Sonde : 127 « a » suivis de U+1F600. `Check` accepte le nom (finissant en U+D83D isolé), et après sérialisation puis relecture le nom finit en U+FFFD : l'aller-retour n'est pas exact (`Equals` faux). Correction : reculer d'un caractère si `char.IsHighSurrogate(name[127])` (comme `BmecatReader.Truncate`). Test : création avec ce nom puis aller-retour `DomainJson` égal.
- **m2. JPEG refusé au-delà de 64 segments avant le SOF.** `ImageFormats.ScanJpeg` : avec 70 segments APP1 suivis d'un SOF0 valide, on obtient « JPEG illisible : dimensions absentes » (sondé). Un logo issu d'un logiciel de PAO (EXIF/XMP/ICC découpés) peut être refusé à tort. La borne est sûre ; seul le motif est trompeur. Correction : relever la borne (le coût reste linéaire grâce à `MaxBytes`) ou dire « trop de segments ».
- **m3. Empreintes de révision : volume et coût quadratique.** `DrawingRevision.Fingerprints` garde environ 58 octets par folio et par révision dans `ProjectInfo`. Avec 200 révisions, la limite de 16 Mo par entité (`ProjectStore.cs:217`) est atteinte vers 1 450 folios, et l'enregistrement est alors refusé. `NewRevision` et `ModifiedSinceLastRevision` calculent l'empreinte de chaque folio en parcourant toutes les entités (folios x entités). Correction : indexer les entités par folio une fois, ne garder que les empreintes de la dernière révision (ou les stocker hors de `ProjectInfo`).
- **m4. Compatibilité ascendante.** `CurrentVersion` reste à 2 alors que `imageAsset`/`projectMacro` sont ajoutés. Une version antérieure refuse le fichier en « entité illisible » plutôt qu'en « version plus récente ». Elle ignore aussi `ProjectInfo.revisions` (membres inconnus ignorés), donc l'ouvrir puis réenregistrer efface le tableau de révisions sans avertir. Correction : incrémenter le schéma (migration vide) ou écrire une clé `meta` `min_reader`.
- **m5. Contact depuis une bobine : la capacité n'est contrôlée qu'au choix.** `InsertSymbolTool` reste actif après la pose (`_contactOf`). Chaque clic rattache un contact de plus à l'équipement (`AssignToComponent`) sans revérifier `ContactFromCoilService.Available`. Avec une capacité de 1 NO, trois clics posent trois NO. Correction : terminer l'outil après une pose quand `_contactOf` est défini, ou recontrôler `Free` à la pose. Test : capacité 1, deux `PointerDown`, attendre un seul contact.
- **m6. Pose sur fil : la renumérotation des fils est une seconde étape d'annulation.** `InsertSymbolTool.PointerDown` appelle `AutoNumberWires` après `Commit`. Un premier Annuler ne retire que les numéros ; la coupe et le symbole restent. Ce choix est documenté, mais il contredit « une seule étape » de `WireInsertService`. Seule `FormatException` est interceptée : une autre exception remonte après une transaction validée.
- **m7. Signets PDF : `GroupBy` regroupe des folios non contigus.** `PdfFolioExport.Bookmarks` met tous les folios sans section au premier niveau, à la place du premier d'entre eux. Sonde : sections (vide, A, A, B, vide, A) donnent le plan 1, 5, A(2, 3, 6), B(4), qui n'est pas dans l'ordre des pages. C'est latent, car `ExportService` donne toujours une section (`FolioSections.Of`) et trie (`Sorted`). Correction : grouper par séquences contiguës.
- **m8. Échec du patch PDF = échec de tout l'export.** `PdfNavigationPatch.Bad` lève une exception si Skia change de structure (xref en plusieurs sections, `/Annots` déjà présent), et aucune reprise sans navigation n'est faite. Correction : se rabattre sur le PDF simple et avertir.
- **m9. Logo dans l'impression WPF décodé à chaque dessin.** `WpfDrawingPainter.Image` n'a pas de cache : jusqu'à 40 Mpx (160 Mo) sont décodés par page imprimée. Correction : cache par `ImageAsset.Id`, comme dans `DrawingPainter`.

## Points sains (vérifiés)

- `ProjectDocument.ValidateWhole` : plafonds (8 images, 32 macros de 1 Mio au plus), macro décodée et nom identique à l'en-tête, unicité des noms insensible à la casse, image revérifiée (signature, IHDR/SOF, dimensions déclarées = lues), révisions bornées (200 lignes, textes de 200 caractères au plus, sans contrôle). Toute exception devient `InvalidDataException`, donc le fichier est refusé proprement.
- Anciens fichiers : `Revisions` absent donne une liste vide, et une liste vide n'est pas écrite (`WhenWritingDefault`).
- `TitleBlockEditor.SetLogo/RemoveLogo/NewRevision` : une transaction chacune, sans image orpheline ; taille vérifiée avant `ReadAllBytes` côté UI.
- Transactions imbriquées (`Paste allowNested`, `MacroService.Insert`, `AssignToComponent`) : changements partagés avec le parent, rollback en cascade correct (`Transaction.Rollback`).
- `FolioService` : insertion avant/après avec décalage, duplication (collage imbriqué, refus pour un folio généré), déplacement, suppression et renumérotation automatique : chaque opération est une seule transaction.
- `DossierService` : une transaction (`TransactionKey`) ; la mise à jour sans changement n'écrit rien (test).
- `ClipboardService.Repeat` : 1 à 200 copies, pas fini et non nul, conflits de repère analysés copie par copie, une seule transaction.
- `WireInsertService.Split` : coupe dans la transaction de pose ; la moitié nulle est supprimée ; la seconde moitié perd un numéro saisi.
- `LayoutCommands.AutoArrange` : plan calculé avant toute écriture, une transaction, composants implicites créés dans la même transaction ; `RemoveOrphans` passe par `DeleteItems` (une transaction, 0 si rien).
- `BmecatReader` : DTD interdite, aucun résolveur, aucune entité, flux borné (`LimitedStream`), avertissements bornés, URL de fiche http(s) sans `userinfo`.
- `IoCommentImporter` : erreurs de lecture reprises, type DI/DO/AI/AO contrôlé, conflits signalés, aucune voie créée.
- `PdfNavigationPatch` : sonde (6 pages, sections, liens, PDF/A) avec offsets xref exacts, objet visé à chaque entrée, `/Prev` correct, pypdf strict et PyMuPDF sans réparation, signets imbriqués, liens `/F 4` vers la bonne page, titres UTF-16BE.
