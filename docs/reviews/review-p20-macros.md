# Revue P20/a — Macros (commit 0a4906c) [CRITIQUE]

Relecteur indépendant, 2026-11-29. Périmètre : `MacroCodec`, `MacroRules`, `MacroService` (Create/Insert), `StarterMacros`, `LibraryFileStore`/`BlockLibraryStore`/`MacroLibraryStore`, UI (panneau, glisser-déposer, Ctrl+Maj+M), tests.

Vérifications faites :
- `dotnet build LammeCAD.slnx -warnaserror --artifacts-path artifacts/_rev20` : 0 avertissement, 0 erreur.
- Tests ciblés (`Macro|Block|Epure`) : Domain 104/104, Application 57/57, Infrastructure 31/31, Rendering 7/7, UI 91/92 (1 ignoré). Tout passe.
- Banc hostile hors dépôt (projet console jetable, macro de départ encodée puis mutée en JSON) : 22 mutations de la partie logique, injection de variables, fusion de bornier, gabarit de repère tiré, réglages invalides, double insertion + annulation/rétablissement, rotation + miroir.

Résultats positifs confirmés par le banc : refus propre (message, aucun `ChangeSet`) pour `Levels` nul, niveau nul, `StripId`/`CableId` nuls, broche nulle, références hors macro, `Kind` hors énumération, connecteur apparié à lui-même, réglages de repérage invalides ; aucune exception ne s’échappe. Annulation et rétablissement d’une 2e insertion (bornier fusionné, renumérotation des bornes, numérotation des fils) : instantanés identiques. Aucune réinjection par variable (`{{ART_Q}}` saisi comme valeur reste littéral : remplacement en une passe). Extraction `LibraryFileStore` fidèle au code d’origine (diff ligne à ligne : mêmes clés de messages, même écriture atomique, même index).

## Bloquant
Aucun.

## Important

### I1. Repères incohérents : « -X1 », « -W1 » avec tiret, « K1 », « Q1 », « S1 », « M1 » sans tiret (constat visuel a)
- `src/LammeCAD.Application/Macros/StarterMacros.cs:214` (`Tag = "-X1"`), `:219`, `:235` (`Tag = "-W?"`) ; `src/LammeCAD.Domain/Macros/Macro.cs:159-171` (`NextFreeTag` garde le préfixe littéral) ; `MacroService.cs:185-201`, `:238-247`.
- Scénario : projet neuf (gabarit par défaut `{L}{N}`, `TagSettings.cs:42-48`). Les équipements passent par `TagEngine` → « K1 » ; borniers et câbles gardent le préfixe écrit dans la macro → « -X1 », « -W1 ». Avec `tag.template = -{L}{N}`, le banc donne « -K1, -M1, -Q1, -S1, -S2 » et « -X1 » : cohérent dans ce seul cas. Le test `MacroServiceTests.cs:107,116,122` fige l’incohérence.
- Correctif : dériver le préfixe des borniers et câbles des règles du projet (lettre « X » / « W » passée par `TagSettings.MapLetter` et le littéral de tête du gabarit effectif), ou écrire « X? » / « W? » dans les macros de départ et appliquer ce préfixe à l’insertion. Adapter les tests pour vérifier la cohérence avec le gabarit, au lieu de « -X1 » codé en dur.

### I2. Section de câble : le texte suit la variable, le câble garde 2,5 mm² (constat d)
- `StarterMacros.cs:232` (texte `4G{{SECTION}} mm²`) contre `:235` (`CrossSection = 2.5` en dur) ; `Macro.cs:146` (seules les chaînes du câble passent par les variables).
- Scénario (banc) : insertion avec `SECTION = 16`. Le folio affiche « 4G16 mm² », alors que `Cable.CrossSection` vaut 2,5. La liste des câbles, la nomenclature et tout calcul de section partent d’une valeur que le folio contredit. De plus, le texte du câble n’affiche pas le repère « -W1 » : le câble logique est invisible sur le folio.
- Correctif : soit retirer `SECTION` et afficher la section réelle par un libellé lié au câble (repère + type + `4G2,5`, généré depuis l’entité, comme les autres annotations calculées), soit convertir la valeur à l’insertion (`double.TryParse` en culture fr/invariant, borne > 0, sinon refus) et l’écrire dans `CrossSection`. Le texte doit inclure le repère du câble. Ajouter un test : SECTION = 16 ⇒ `CrossSection == 16` et texte cohérent.

### I3. Repères de borniers et de câbles venus d’un fichier : caractères de contrôle, de format et U+2060 acceptés
- `src/LammeCAD.Domain/Macros/MacroCodec.cs:229-257` (`ValidateLogic` vérifie la nullité, pas le contenu) ; `Scan` (`:184-205`) ne borne que la longueur.
- Scénario (banc) : un `.vmacro` avec un bornier `-X<U+202E>1<U+0007>` (inversion bidi + BEL), `<U+2060>macro<U+2060>0` ou un câble `<U+2060>x` est décodé, importé puis inséré (ok=True). Le fragment refuse U+2060 dans un repère (`ClipboardCodec.cs:141-158`) et les variables refusent contrôle et format (`Macro.cs:43-51`), mais la partie logique contourne ces deux règles. Conséquences : repères visuellement identiques mais distincts (fusion de bornier contournée, doublons invisibles), caractère réservé aux repères provisoires présent dans le projet.
- Correctif : dans `ValidateLogic`, refuser `MacroRules.IsForbidden` dans `Tag`, `Location`, `Description`, `FirstNumber`, `Number`, `ArticleRef`, `Reference`, `Type`, `Color`, `Marking`, les noms de niveau, ponts, cavaliers et les clés/valeurs d’`Attributes`. Refuser aussi un repère de plus de `TaggingService.MaxTagLength`. Ajouter ces cas aux tests hostiles.

### I4. Bornier de la macro fusionné dans un connecteur existant de même repère
- `MacroService.cs:190` (comparaison sur le seul repère).
- Scénario (banc) : le projet contient un connecteur mâle « -X1 » (`Kind = Connector`). L’insertion du départ direct range les 3 bornes de passage dans ce connecteur (ok=True, 1 seul bornier, `Kind = Connector`), sans avertissement.
- Correctif : ne fusionner que si `Kind` (et `Gender`) sont égaux. Sinon, nouveau bornier au prochain repère libre, avec un avertissement dans `PasteResult.Warnings`. Ajouter un test.

### I5. Numéros de fils posés sur les points de jonction (constat b)
- `StarterMacros.cs:254-259` : fils `(x,30)-(x,40)` et `(x,60)-(x,70)`. Les dérivations d’auto-maintien `(x,35)…` et `…(x,65)` y arrivent exactement au milieu. `src/LammeCAD.Domain/Drawing/DrawPlacement.cs:71-85` place le numéro au milieu du plus long segment, donc sur le point de jonction (« 11 », « 12 », « 20 », « 21 » du PNG). Le même placement sert au rendu papier/PDF.
- Correctif (macro) : déplacer la dérivation hors du milieu du fil, par exemple un fil 30-45 avec la dérivation à 35. Couper le fil au nœud ne suffit pas : chaque morceau de 5 mm porte alors son numéro à 2,5 mm de la jonction. Correctif (général, préférable) : dans `DrawPlacement.WireNumber`, décaler le libellé quand un point de jonction ou l’extrémité d’un autre fil tombe à moins d’une hauteur de texte du milieu (au tiers du segment, ou du côté opposé). Ajouter un test de rendu : aucun numéro à moins de 1,5 mm d’une jonction.

### I6. Tests qui ne prouvent pas ce que la spec demande
- `tests/LammeCAD.Rendering.Tests/MacroRenderTests.cs:57-58` : la seule assertion du PNG est « plus de 500 pixels encrés » par zone. Aucun des constats a, b ou d n’aurait été détecté.
- `tests/LammeCAD.Domain.Tests/Macros/MacroCodecTests.cs:129-154` : les 10 000 mutations d’octets cassent presque toujours le JSON. Aucune mutation structurelle (null, mauvais type, énumération hors domaine, chaînes interdites) n’atteint `ValidateLogic`. I3 passe donc à travers.
- `MacroServiceTests.cs:107,116,122,144` figent « K1 » / « -X1 » / « -W1 » (I1).
- Correctif : fuzz structurel par `JsonNode` (valeurs nulles, types croisés, énumérations hors domaine, chaînes à caractères interdits, sur chaque champ de la logique) avec un contrôle « aucune exception et, si accepté, `Insert` réussit ou refuse sans `ChangeSet` ». Ajouter des assertions sémantiques au test de rendu (repères attendus, distance numéro/jonction, texte du câble).

## Mineur

- M1. Bornier commun « -X1 » aux deux départs (constat c) : **voulu**. La macro de départ porte le repère littéral « -X1 » (`StarterMacros.cs:214`) et la spec § 4.4 fait rejoindre les bornes au bornier existant (numéros 4-6 à la suite, test `Two_insertions_never_collide_and_terminals_continue_in_the_same_strip`). C’est défendable (un bornier puissance par armoire), mais les numéros de borne n’apparaissent pas sur le folio : on ne distingue pas X1:1-3 de X1:4-6. Proposition : afficher le numéro de borne à côté du symbole, ou utiliser « X? » si l’intention est un bornier par départ. Documenter le choix dans `docs/user/fr/macros.md`.
- M2. `CoreCount` et `Index` non recoupés : `MacroCodec.cs:247,253`. Câble à 1 000 âmes déclarées pour 4 âmes réelles, âme d’indice 99 sur un câble à 4 âmes : acceptés (banc). Correctif : `Index ≤ CoreCount`, indices uniques par câble.
- M3. « -KM? » devient « K1 » : la lettre vient de la définition du symbole, le « KM » de la macro est perdu (`MacroService.cs:162-167`). C’est conforme à `TagEngine`, mais la spec cite « -KM? » comme si la lettre était gardée. À préciser dans la spec ou dans la doc utilisateur.
- M4. Fantôme de pose non substitué : `MainViewModel.Macros.cs:164-166`. L’outil reçoit le fragment brut et affiche « {{DEPART}} » et « {{PUISSANCE}} kW » pendant la pose. Correctif : passer à `PasteTool` le fragment de `MacroRules.ApplyVariables(macro, values)`.
- M5. Vignettes : `MacroLibraryViewModel.cs:120`. Chaque vignette appelle `MacroStore.Load`, puis `Find`, puis `List()`, ce qui rebalaye le dossier. Avec N macros : N balayages (O(N²) `FileInfo`) sur le fil d’interface, et `Refresh` à chaque frappe de recherche (`:67`). La clé de cache (`:117`) ignore le contenu : un fichier remplacé hors de l’application avec la même date de création garde une vignette périmée. Correctif : charger par `FileName` depuis l’entrée listée, clé de cache = nom + taille + date d’écriture.
- M6. `LibraryFileStore.Export(T item, …)` (`LibraryFileStore.cs:239-247`) n’applique pas la relecture préalable faite par `Write` (`:255`). Une macro en mémoire invalide pourrait être exportée. Correctif : même contrôle `_f.Decode(bytes)` avant `WriteAtomic`.
- M7. Glisser-déposer : `FolioViewModel.BeginMacroDrag` relit la bibliothèque (balayage + décodage) à chaque entrée du curseur sur le canevas et journalise une erreur à chaque échec. Correctif : résoudre la macro une fois au début du glisser (ou la mettre en cache par nom pendant le glisser).
- M8. `autoNumberWires` numérote aussi les fils sans numéro **hors macro** dans la même étape d’annulation (banc : un fil isolé préexistant reçoit « 14 »). Le comportement est identique à `WireTool.cs:121` et conforme à la spec § 4.6, mais il mérite une mention dans la doc utilisateur.
- M9. Composants sans symbole de la macro (`MacroService.cs:169-175`) : avec `RenumberTags = true`, leur repère est conservé s’il est libre, à l’inverse de la règle « tous les équipements reçoivent les prochains repères libres ». Cas marginal, à aligner ou documenter.

## Vérifié conforme
- Une seule transaction : les `Apply` imbriqués (repérage, fils) sont fusionnés. Un refus (réglages invalides, entité invalide) ne laisse aucun `ChangeSet` (`undoDelta = 0`, `entDelta = 0`).
- Bobine, pôles et contact auxiliaire reçoivent le même repère (K1/K2), y compris pour une macro sans `Component` (groupe par repère) insérée deux fois.
- Potentiels : aucun fil non raccordé après insertion simple, double, ou tournée + miroir. La partition géométrique est identique au dessin manuel (test existant).
- Écriture atomique et absence de régression des blocs : code identique, tests `Block*` verts.
- Ctrl+Maj+M : seule occurrence dans `src`, aucun conflit avec « M » (miroir) ni les touches d’outil.

## Traité / non traité (correctifs fix(p20/c), 2026-11-29)

| Point | État | Correctif et test |
|---|---|---|
| I1 préfixes | traité | Borniers et câbles : lettre et numéro lus dans le repère de la macro, repère rendu par le gabarit effectif du projet (`MacroRules.LogicalTag`/`NextLogicalTag`, lettre traduite par `MapLetter`, « - » en IEC 81346). Projet **neuf** au schéma séquentiel : gabarit « -{L}{N} » écrit dans le projet (`TagSettings.NewProjectTemplate`, `MainViewModel.NewProjectDocument`) ; projets existants inchangés (clé absente = « {L}{N} ») ; documenté dans `reperage.md` et `macros.md`. M3 : lettres de la macro conservées en code fonction si elles prolongent la lettre du symbole (K → KM), hors ANSI et lettre traduite. Tests : `MacroServiceTests.Strips_and_cables_follow_the_same_template_as_the_devices`, `MacroCodecTests.Logical_tags_follow_the_project_rules`, `MacroCommandsUiTests.Insert_with_values_poses_the_macro_in_one_click_and_one_undo_step` (-Q1, -KM1, -X1, -W1). |
| I2 câble | traité | Attribut `macro.crossSection` (variable `{{SECTION}}`) converti (virgule/point, > 0, ≤ 1000) dans `Cable.CrossSection`, invalide = refus ; jeton `{{@CABLE}}` remplacé par le libellé généré depuis l'entité (repère + type + désignation). Test : `Section_variable_sets_the_cable_cross_section_and_its_generated_label`. Limite : libellé figé à la pose (pas d'annotation vivante). |
| I3 caractères interdits | traité | `ValidateLogic` : `MacroRules.IsForbidden` sur tous les textes de la logique (repères, localisation, description, numéros, articles, références, types, couleurs, marquages, niveaux, ponts, cavaliers, broches, clés et valeurs d'attributs), repères ≤ 64, énumérations définies. Tests : `Logic_text_with_control_or_format_characters_is_refused`, `Long_tags_out_of_range_enums_and_inconsistent_core_indices_are_refused`, fuzz structurel `MacroServiceTests.Structural_mutations_of_the_logic_are_refused_or_insert_cleanly` (JsonNode : nul, types croisés, énumérations, chaînes interdites sur chaque champ ; accepté ⇒ insertion réussie ou refus sans ChangeSet). |
| I4 fusion de bornier | traité | Fusion seulement si `Kind` et `Gender` égaux, sinon repère libre suivant + avertissement. Test : `Terminals_never_join_a_connector_of_the_same_tag`. |
| I5 numéros de fil | traité | `DrawPlacement.WireNumber(w, WireNodes)` : glisse au 3/10, 7/10, 2/10, 8/10 si un nœud (extrémité de fil) est à moins de 3 mm du milieu ; même calcul écran (`SceneRenderer`, cache par révision) et papier (`FolioDrawingBuilder`). Dérivations des macros de départ hors du milieu des fils. Tests : `WireNumberPlacementTests`, `MacroRenderTests` (aucun numéro à moins de 1,5 mm d'une jonction). |
| I6 tests | traité | Test de rendu sémantique (repères, X1:1…6, libellés de câble, section, distance numéro/jonction) + fuzz structurel ci-dessus ; tests mis à jour pour la cohérence des repères. |
| M1 numéros de bornes | traité | `DrawPlacement.TerminalLabels` : symbole de borne lié = « -X1:1 » s'il porte le repère, sinon « :2 » (écran et papier). Bornier commun -X1 voulu, documenté. Test : `WireNumberPlacementTests.Linked_terminal_symbols_show_the_full_designation_once_and_the_number_on_the_others`. |
| M2 âmes | traité | Indice ≤ `CoreCount` et unique par câble. |
| M3 lettre KM | traité | Voir I1. |
| M4 fantôme | traité | Fragment de l'outil = variables appliquées. Non couvert par un test (le fantôme ne dessine que des encombrements). |
| M5 vignettes | traité | `LibraryEntry` porte taille + date ; macros décodées mises en cache par fichier ; clé de vignette = nom + version du fichier + thème. |
| M6 export | traité | `LibraryFileStore.Export(T, path)` relit avant d'écrire. |
| M7 glisser | traité | Macro résolue par le cache ; échec silencieux pendant le survol. |
| M8 numérotation hors macro | documenté | Mention dans `macros.md` (même comportement que l'outil Fil). |
| M9 composants sans symbole | documenté | Repère conservé s'il est libre (documenté dans `macros.md`). |
| — numéro « 13 » sous le tableau de contacts d'une bobine | non traité | Le placement des numéros ne tient pas compte du tableau de renvois des bobines ; hors périmètre de la revue. |
