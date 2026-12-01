# Revue [CRITIQUE] P14 — L4-c (blocs, 0f86a34) et L4-d (copie, autosave, récupération, secours, espaces, 2a1af01)

Référentiel : spec 15 § 5-6, ADR-0003/0016/0018, CLAUDE.md. Relecteur indépendant, aucun code modifié.

Tests ciblés exécutés (verts) : Infrastructure `BlockLibraryStore|BackupStore|SaveCopy|Recovery` 36/36 ; Domain `BlockCodec` 56/56 ;
Application `BlockService` 24/24 ; UI `BlockCommandsUi|FileCommandsUi|RecoveryListUi|WorkspaceStore` 65/65.
Sonde hors dépôt (projet console jetable référençant `LammeCAD.Infrastructure`) : B1, M1 et M3 reproduits.

Bilan : **1 bloquant, 4 majeurs, 11 mineurs.**

---

## Bloquant

### B1. « Plus tard » ne protège pas les copies de récupération sans fichier : elles sont supprimées à la prochaine fermeture propre
- `src/LammeCAD.Infrastructure/Recovery/AutosaveManager.cs:122` : `FindRecoverable` **adopte** chaque copie sans fichier (`_adoptedUntitled.Add(f)`) dès qu'elle est listée.
- `AutosaveManager.cs:73` : `Discard(null)` supprime toutes les copies adoptées.
- `src/LammeCAD.UI/ViewModels/MainViewModel.Files.cs:167` (« plus tard », ou formulaire annulé) ne relâche rien ; `MainViewModel.Commands.cs:357` (`Shutdown`, `_path == null`), `NewProject`/`Open`/`SaveTo` et `Files.cs:100` (bascule désactivée) appellent `Discard(_path)`.
- Scénario (reproduit) : plantage avec un projet sans fichier, redémarrage, liste de récupération, « plus tard », puis fermeture propre (document neuf, sans chemin) : `Discard(null)` **supprime la copie**. Idem en ouvrant la 2e copie (D6) puis « Nouveau » puis fermeture : la 1re copie (jamais choisie) est perdue. Idem après un simple `file.recovery.list` annulé en cours de session. Sonde : `recoverable=1` puis `copies after later+shutdown=0`.
- Contredit spec § 6.3 (« plus tard (rien supprimé) ») ; le test D6 (`tests/LammeCAD.UI.Tests/RecoveryListUiTests.cs:29`) ne vérifie qu'immédiatement, jamais après `Shutdown`.
- Correction : ne plus adopter dans `FindRecoverable` ; adopter uniquement la copie effectivement **ouverte** (`AutosaveManager.Adopt(entry)` appelé par `OpenRecovery`), ou exposer `Release(entries)` appelé sur « plus tard »/annulation. Tests : « plus tard » puis `vm.Shutdown()` : 2 copies présentes ; ouvrir la 2e, `NewProject`, `Shutdown` : la 1re subsiste.

---

## Majeurs

### M1. Un bloc peut être créé et enregistré (y compris en **remplacement**) alors qu'il est illisible : l'ancien bloc est détruit, le nouveau n'apparaît jamais
- `src/LammeCAD.Application/Blocks/BlockService.cs:399` ne vérifie que la taille de l'enveloppe ; `ClipboardService.CreateFragment` ne contrôle que les nombres d'entités (pas `ClipboardCodec.MaxBytes`, `MaxString`, `MaxCoordinate`, profondeur). `BlockLibraryStore.Write` (`src/LammeCAD.Infrastructure/Blocks/BlockLibraryStore.cs:289-297`) écrit sans relire.
- Scénario (reproduit) : un `TextItem` de 5 000 caractères (ou un fragment de 4,0 à 4,06 Mio, toléré par `BlockCodec.MaxBytes = 4 Mio + 64 Kio` mais refusé par `ClipboardCodec.TryDecode` au-delà de 4 Mio). `block.create` avec « remplacer » : `Save` renvoie succès, `List()` = 0, journal « fichier de bloc ignoré … chaîne de plus de 4096 caractères ». L'ancien bloc de même nom est écrasé : perte silencieuse.
- Correction : dans `BlockLibraryStore.Write` (point unique Save/Rename/Import) **et** `BlockService.Create`, exiger `BlockCodec.TryDecode(bytes).IsOk` avant écriture ; refus = message, destination intacte. Test : contenu refusé par `ClipboardCodec` : `Create`/`Save` refusent, ancien fichier identique octet pour octet.

### M2. Restaurer la sauvegarde la plus ancienne (dossier plein) supprime le fichier restauré
- `src/LammeCAD.UI/ViewModels/MainViewModel.Files.cs:227` crée la sauvegarde de sécurité via `BackupStore.Create`, dont la rotation (`src/LammeCAD.Infrastructure/Persistence/BackupStore.cs:53, 82-86`) supprime la plus ancienne.
- Scénario : `BackupKeep = 10`, 10 sauvegardes ; restaurer la plus ancienne (ou n'importe laquelle avec `keep = 1`) : la sécurité est écrite, la rotation **supprime le fichier restauré**. Son contenu ne survit qu'en mémoire (document « modifié ») ; fermer sans enregistrer ou revenir encore en arrière le perd. Réversible dans un seul sens.
- Correction : `Create(..., protect)` excluant le fichier restauré de la rotation (ou `keep + 1` pour la sauvegarde de sécurité). Test : 10 sauvegardes, keep 10, restaurer la plus ancienne : son fichier existe encore.

### M3. Horloge en retard ou fichier « du futur » : chaque sauvegarde est écrite puis supprimée aussitôt, la restauration devient impossible
- `BackupStore.cs:51-54, 79` : tri sur l'horodatage du nom ; si l'heure courante précède une sauvegarde existante (horloge corrigée, dossier `.backups` copié d'un poste mal réglé, fichier `p.29991231-235959Z.vcad`) et que le dossier est plein, la nouvelle sauvegarde est « la plus ancienne » : `Rotate` la supprime, puis `new FileInfo(target).Length` lève `FileNotFoundException`.
- Reproduit : 2 sauvegardes à 08:00 (keep 2), horloge -1 h : `FileNotFoundException ; files=2`. `file.backup.create` échoue toujours et `file.backup.restore` est bloqué (la sécurité échoue). Pas de perte, fonction morte.
- Correction : ne jamais supprimer le fichier qui vient d'être écrit (l'exclure dans `Rotate`) ; trier éventuellement par (horodatage, date d'écriture). Test avec `FakeClock` reculée.

### M4. `BlockLibraryStore` décode **toute** la bibliothèque à chaque opération (gel UI, bombe de taille agrégée)
- `BlockLibraryStore.cs:164-187` (`List`) lit et décode intégralement jusqu'à `MaxScanned = 10 000` fichiers de 4,06 Mio au plus ; `Load` (`:229-235`), `Save`, `Rename`, `Delete` appellent `List()` ; `src/LammeCAD.UI/BlockWindows.cs:134` appelle `Load` à **chaque** changement de sélection (aperçu), sur le thread UI ; `MainViewModel.Blocks.cs:79` + `Save` = deux balayages par création.
- Scénario : 300 blocs de 200 Kio (usage normal) = 60 Mo de JSON décodés et validés par clic ; dossier piégé de 10 000 fichiers de 4 Mio = environ 40 Gio lus par clic. Borne par fichier présente, borne agrégée absente.
- Correction : cache (chemin, taille, date d'écriture) vers en-tête ; `Load` ne lit que le fichier de l'entrée ; borne agrégée d'octets par balayage (ex. 256 Mio) avec journalisation.

---

## Mineurs

1. `src/LammeCAD.Domain/Blocks/BlockCodec.cs:23,70` : profondeur 32 pour l'enveloppe = 31 pour le fragment, alors que `ClipboardCodec` accepte 32 ; un fragment copiable à la limite donne un bloc illisible (couvert par M1, sinon `MaxDepth = ClipboardCodec.MaxDepth + 1`).
2. `BlockCodec.cs:97` : `createdUtc` sans décalage interprété en heure **locale** (`RoundtripKind`) ; exiger un décalage ou `AssumeUniversal`.
3. `BlockLibraryStore.cs:264-268` : `Delete`/`Rename` d'un nom dont un doublon est masqué : « supprimé » journalisé puis le doublon réapparaît ; au-delà de 1 000 blocs listés, `Save` (`:244-247`) peut créer un second fichier de même nom. Signaler les doublons masqués.
4. `BlockLibraryStore.cs:282-287` + `MainViewModel.Blocks.cs:128` : `Export` avec `Target` scripté remplace n'importe quel fichier sans confirmation ni contrôle d'extension (ex. un `.vcad`). Exiger `.vblock` ou une confirmation.
5. `src/LammeCAD.UI/Workspaces/WorkspaceStore.cs:23-27` : noms réservés incomplets (`CONIN$`, `CONOUT$`, `COM0`, `LPT0`, `COM`/`LPT` suivis d'un chiffre en exposant).
6. `WorkspaceStore.cs:111` : `MaxCharactersFromEntities = 0` signifie « illimité » (sans effet réel, DTD interdite) ; mettre une petite valeur conforme à l'intention.
7. `src/LammeCAD.UI/MainWindow.xaml.cs` (`ApplyLayout`/`Deserialize`) : pas d'appel à `CheckXml` (repose sur les appelants) ; un `last.layout.xml` avec deux `LayoutAnchorable` de même `ContentId` affecte le même contenu à deux panneaux : exception WPF possible **au rendu**, hors du `try`, à chaque démarrage (non vérifié, pas de session graphique). Annuler les `ContentId` déjà utilisés dans le rappel.
8. `MainWindow.xaml.cs` (`ReattachFolios`) : ajoute des `LayoutDocument` à la main alors que `DocumentsSource` est lié à `Folios` (`MainWindow.xaml:39`) ; risque de documents non gérés par la source (onglet orphelin à la fermeture d'un folio). À vérifier par test, ou supprimer si AvalonDock rattache déjà la source.
9. `BackupStore.cs:46` crée le dossier avant le refus « transaction en cours » (dossier vide résiduel) ; `Scan` (`:73-77`) ne capture pas `UnauthorizedAccessException` et `Files.cs:211` appelle `Backups.List` hors `try`.
10. Tests manquants : « plus tard » puis `Shutdown` (B1) ; restauration de la plus ancienne, dossier plein (M2) ; horloge reculée (M3) ; contenu refusé par `ClipboardCodec` à la création (M1) ; nombre de fichiers lus par `Load` (M4). Les tests D2 (BackupStore/SaveCopy), D3, C6, C7, D7 (XML hostile) sont pertinents et non tautologiques ; aucun test ne dépend de `%APPDATA%` réel (`Rig` injecte blocs, ui, réglages, autosave) ; deux tests `BackupStore` utilisent l'horloge système sans dépendre de sa valeur.
11. Écarts documentés dans `docs/PROGRESS.md`, acceptables : `FileWindows.cs` non créé (formulaire `EditForm`), `file.autosave.toggle` sans case cochée, une seule copie au démarrage = question oui/non historique (« non » passe désormais par `DiscardEntry`, correct), paramètre `transactionName` de `PasteTool`.

## Points vérifiés conformes
`SaveCopy` : ni `MarkSaved` ni `Rebind`, refus en transaction, écriture atomique, chemin courant refusé, destination verrouillée refusée (le `.lock` voisin protège aussi contre les alias de chemin). Rotation limitée au motif et postérieure à une écriture réussie (D2/D3). Restauration : `OpenProject` (integrity_check) avant confirmation, verrou d'origine transmis, pile d'annulation vide. Autosave : minuterie UI (pas de concurrence avec `Save`), bascule respectée par `AutosaveNow`, intervalle et `BackupKeep` bornés. Espaces : DTD interdite, résolveur nul, taille vérifiée avant lecture, traversée impossible (`/ \ :` interdits, `.`/`..` refusés par la règle du point final), temporaire supprimé en cas d'échec. Blocs : taille vérifiée avant lecture et analyse, une seule validation du fragment (`ClipboardCodec.TryDecode`, identifiants en double refusés), insertion = `ClipboardService.Paste` (repérage I3, MateId/liens remappés par l'instanciation existante), écriture atomique avec `:` refusé (flux NTFS), noms de fichiers ASCII évitant les noms réservés.

## Traité / non traité
Traité (test d'abord, puis correction) : **B1** (`FindRecoverable` n'adopte plus ; `AutosaveManager.Adopt` appelé par `OpenRecovery` pour la seule copie ouverte), **M1** (`BlockCodec.TryDecode` avant écriture dans `BlockLibraryStore.Write` et dans `BlockService.Create`), **M2** (`BackupStore.Create(..., protect)`, la restauration protège son fichier), **M3** (la rotation ne supprime jamais le fichier qui vient d'être écrit), **M4** (index par fichier taille + date d'écriture, invalidé à l'écriture/suppression, `Load` ne décode que son fichier, borne agrégée 256 Mio par balayage journalisée). Mineurs : 1 (`MaxDepth = ClipboardCodec.MaxDepth + 1`), 2 (`AssumeUniversal`), 4 (`Export` exige `.vblock`), 5 (CONIN$, CONOUT$, COM0, LPT0, COM/LPT en exposant), 6 (`MaxCharactersFromEntities = 1024`).
Non traité : M4 chargement hors thread UI (l'aperçu ne décode plus qu'un fichier, premier balayage seul coûteux ; à faire avec le panneau bibliothèque), mineurs 3 (doublons masqués), 7 et 8 (AvalonDock, pas de session graphique), 9 (dossier résiduel, `Scan`), 10 (tests ajoutés pour B1/M1/M2/M3/M4), 11 (acceptés).
