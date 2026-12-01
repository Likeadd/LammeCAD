# ADR-0012 — Import de listes, exports (listes, PDF, DXF) et impression

**Statut** : accepté · **Date** : 2026-11-18 · **Module** : F-14 (parties [CRITIQUE] : import qui écrit dans le document, écriture du catalogue, export DXF) · Spec : `docs/specs/phase-10-import-export-impression.md`

## Contexte
Il faut importer des listes tabulaires (équipements, bornes, câbles, articles) venant de tableurs **non fiables**, exporter le projet vers des formats ouverts (listes Excel/CSV, PDF des folios, DXF 2D) et imprimer (papier, marges, échelle, pagination, cartouche). L'existant : lecteur borné `TabularReader` et créations en masse P5 appelés **directement par l'UI**, neutralisation anti-formule `SpreadsheetText` (P6), règle d'arrondi `ReportValue.Of` (P6), édition en masse par plan `BulkEdit` (P6), cartouche codé en dur dans `SceneRenderer`, aucun export vectoriel des folios. Contraintes inchangées : Domain sans dépendance, entités immuables, modifications par `Transaction` (ADR-0003), plans purs (ADR-0005/0006/0007), aucune donnée ni format propriétaire.

## Décisions
1. **Formats ouverts seulement.** Lecture : CSV, `.xlsx` (OOXML). Écriture : CSV, `.xlsx`, PDF (ISO 32000), DXF ASCII R12 (référence publiée). **Interdit** : lire ou écrire les projets, bibliothèques, cartouches ou formats d'un autre logiciel de CAO électrique, ou tout format non publiquement documenté. Colonnes, libellés et cartouches sont propres à LammeCAD.
2. **Import = plan pur, puis une transaction.** `ImportPlanner` (Domain) transforme une `TabularTable` neutre en `ImportPlan` (une ligne de fichier ↔ un `ImportRow`, messages à codes fermés et gravité fixe). `ImportService` (Application) lit le fichier **une seule fois**, garde la table en mémoire, rejoue le plan sur cette table quand l'utilisateur change colonnes/mode/politique, et applique **exactement** ce qui a été prévisualisé dans **une** `Transaction` (une étape d'annulation). Plan confronté à un document plus récent : refusé (`StalePlanException`, règle P6).
3. **Un schéma d'échange unique** (`ExchangeSchema`) sert à l'export **et** à l'import : un fichier exporté puis réimporté donne zéro changement. Les en-têtes P5 restent des alias.
4. **Correspondance** : `Identifiant` (Id) d'abord, sinon clé naturelle (repère d'équipement P4, bornier + numéro, repère de câble, référence d'article pliée). Clé dupliquée dans le fichier ou ambiguë dans le projet : erreur, jamais de choix arbitraire. **Jamais de suppression** ; **cellule vide = inchangé** (aucun jeton d'effacement). Créations à Id dérivés d'une graine par aperçu → plan indépendant de l'ordre des lignes.
5. **Règles de modification partagées** : les champs déjà couverts par l'édition en masse (repère, description, article, localisation, attributs) passent par `BulkEdit` (nouvelle entrée `PlanCells`, `Plan` en devient un cas particulier) : verrous, repères ambigus et avertissements identiques à P6. Toute entité produite est validée par `Error()` et l'intégrité du document **sur l'état résultant** (permet l'échange de deux numéros de borne).
6. **Politique par défaut « tout ou rien »** ; « ignorer les lignes en erreur » est un choix explicite de l'aperçu. Une erreur de fichier ou d'en-tête bloque toujours.
7. **Articles hors historique** (écart P6 maintenu) : une transaction SQLite du `.vlib`, péremption contrôlée article par article, copie `.vlib.bak` atomique avant écriture, mention « non annulable » dans l'aperçu. Champs absents du tableur conservés.
8. **Entrées non fiables** : limites existantes de `TabularReader` conservées, plus ≤ 1 000 000 cellules, refus des chemins ZIP absolus/`..`, DTD/entités jamais résolues, formules Excel refusées (jamais évaluées, valeur en cache ignorée), textes en NFC, refus des contrôles C0/C1, bidi et largeur nulle, nombres Excel convertis sans exposant, encodage et séparateur détectés **affichés et forçables**, repli Windows-1252 signalé.
9. **Arrondi** : règle P6 étendue à l'import — une valeur importée vaut ce qu'afficherait sa cellule exportée (mm, m, mm², kg : 3 décimales, avertissement si l'arrondi change la valeur). **L'argent n'est jamais arrondi** à l'import (≤ 6 décimales, sinon erreur) ; nouveau `FieldKind.UnitPrice` exact pour l'export des prix unitaires (le centime reste la règle des totaux de nomenclature).
10. **Neutralisation réversible** (amende ADR-0007 § 13 h) : `Neutralize` préfixe aussi un texte qui commence par `'` ; `Restore` (Domain) en est l'inverse exact et remplace `TabularReader.Unquote`. Propriété : `Restore(Neutralize(x)) = x`.
11. **Projection papier unique** `FolioDrawing` (Domain) : primitives en mm papier (traits, arcs, cercles, polylignes, textes mono-ligne, calques), construites depuis les entités et les résultats calculés fournis (potentiels, renvois, implantation). Elle alimente PDF, DXF, impression et aperçu. Les calculs de placement privés de `SceneRenderer` sont extraits (`DrawPlacement`) et partagés : l'écran garde son chemin optimisé (cache, lots) mais ne peut plus diverger sur les positions ; un test d'équivalence raster borne l'écart (≤ 0,5 % de pixels).
12. **PDF vectoriel par Skia** (`SKDocument.CreatePdf`, couche Rendering, écrit dans un flux fourni) ; l'Infrastructure fournit l'écriture atomique ; aucune image tramée, aucun JavaScript, lien ni fichier joint.
13. **DXF ASCII R12** écrit par LammeCAD (aucune bibliothèque tierce) : Y retourné, arcs réorientés, couleurs ACI 1–9, types de ligne propres, polices référencées par nom, texte hors Windows-1252 en `\U+XXXX`. **Sûreté** : toute valeur est mono-ligne, contrôles supprimés, `%` et `\` échappés, nombres invariants sans exposant → aucun texte utilisateur ne peut injecter de code de groupe. Sortie déterministe octet pour octet. Un fichier par folio, noms assainis (réservés Windows, traversée, collisions).
14. **Mise en page pure** (`PrintLayout`, Domain) : formats ISO 216 / ANSI, orientation, marges, échelle ajuster / réduire seulement / fixe, tuiles avec recouvrement, pagination, sélection de folios par plages ; réglages persistés dans `ProjectInfo.Settings` (`print.*`) par une transaction (une étape d'annulation), comme les réglages de vérification P9.
15. **Cartouche déclaratif** (`TitleBlockTemplate`) : deux modèles intégrés ; `Standard` reproduit au pixel près le cartouche actuel. Champs issus du projet, du folio et de saisies `titleblock.*` ; jamais l'horloge système (sorties déterministes).
16. **Impression vectorielle WPF** (`DocumentPaginator` peignant `FolioDrawing`) plutôt qu'une trame à 300 dpi (A0 ≈ 250 Mo par page).
17. **Couches** : les ports (`ITabularFileReader`, `IArticleCatalogEditor`, `IListExporter`, `IDxfWriter`, `IFolioPdfWriter`, `IAtomicFileWriter`) sont déclarés dans l'Application et implémentés par l'Infrastructure et le Rendering ; l'UI compose. Les commandes P5 `terminal.import`/`cable.import` passent désormais par `ImportService`.

## Conséquences
- Nouveaux espaces de noms Domain : `Exchange`, `Drawing`, `Printing`. `SceneRenderer` refactoré sur `DrawPlacement`/`TitleBlocks` sous garde des images de référence existantes.
- Exports P6–P9 : un texte commençant par `'` reçoit un second `'` (seul changement visible).
- Le DXF perd les épaisseurs de trait et les couleurs hors 9 teintes de base (R12) ; signalé dans le rapport d'export.
- PDF : la police système Arial est incorporée (sous-ensemble). À vérifier avant diffusion commerciale ; alternative : police libre embarquée.
- Écritures du catalogue toujours hors annulation ; la sauvegarde `.vlib.bak` n'est conservée que pour le dernier import.
- `IoCommentImporter` (P5) reste appelé par l'UI (hors refonte P10, écart documenté).

## Alternatives écartées
- Appliquer l'import ligne par ligne (n transactions) : annulation inutilisable et état partiel en cas d'erreur.
- Rapprochement « intelligent » (repère proche, casse) : décisions silencieuses, contraire à ADR-0006 § 8.
- Relire le fichier au moment d'appliquer : ce qui est appliqué pourrait différer de l'aperçu.
- DXF R2000+ : épaisseurs et couleurs vraies, mais handles, dictionnaires et objets obligatoires ; écriture et test bien plus lourds. Révisable (arbitrage).
- Bibliothèque DXF tierce : licence et surface d'attaque à évaluer pour un sous-ensemble simple.
- Export DXF par blocs de symboles : géométrie de bloc + attributs à synchroniser ; reporté.
- PDF par QuestPDF avec image tramée du folio : non vectoriel, fichiers lourds, textes non sélectionnables.
- Deuxième moteur de dessin indépendant de `SceneRenderer` sans placement partagé : divergence inévitable des positions entre écran et papier.
