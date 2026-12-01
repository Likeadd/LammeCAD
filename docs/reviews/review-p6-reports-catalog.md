# Revue phase 6 — nomenclature, rapports, base d'articles, navigation

**Date** : 2026-11-13 · **Relecteur** : agent `reviewer` indépendant (n'a écrit aucun des fichiers relus) · **Références** : ADR-0007, `docs/specs/phase-6.md`
**Périmètre** : `src/LammeCAD.Domain/{Catalog,Reports,Navigation}/**`, `tests/LammeCAD.Domain.Tests/{Catalog,Reports,Navigation}/**` (+ lecture de `Terminals/GeneratedFolios.cs`, `Tagging/Devices.cs`, `SingleLine/SingleLineGenerator.cs`, `Application/Documents/ProjectDocument.cs` pour les interactions).

**Méthode** : lecture intégrale, recalcul manuel des valeurs dorées, exécution des tests existants (90/90 verts, filtre `Tests.Reports|Tests.Articles|Tests.Navigation`), puis sondes jetables dans `artifacts/review-p6/probe/` (`Program.cs`, exécutable contre `LammeCAD.Domain.dll` du 2026-11-12 09:10 ; `dotnet bin/Debug/net8.0/probe.dll json|fold|bom|plan|perf|big`). Chaque scénario ci-dessous marqué **[sonde]** a été reproduit ; les autres sont déduits de la lecture.

**Bilan** : 0 bloquant · 10 majeurs · 19 mineurs.
Aucun point n'est classé bloquant : les valeurs dorées sont justes, les invariants de totaux tiennent en décimal exact et aucun plan n'écrit dans le document. Les majeurs M1 à M4 faussent toutefois silencieusement une quantité ou un rapport sur des saisies plausibles et devraient être corrigés avant de brancher l'Application/UI.

---

## Bloquant

Néant.

## Majeur

### M1 — Double comptage d'un équipement dont les symboles portent le même article écrit différemment
`src/LammeCAD.Domain/Catalog/ProjectArticles.cs:253-256` (`ChannelLinker.DeviceArticles`)
Les attributs `article` des membres sont dédoublonnés par **texte** (`Trim`, ordinal), alors que l'identité d'un article est la clé pliée (ADR-0007 § 2).
**[sonde]** Équipement K5 sans composant, bobine `article = "CT-09"`, contact `article = "ct-09"` → nomenclature `CT-09 × 2, SUP-1 × 2` (attendu 1 et 1). Idem avec `"CT-09"` et `"CT-09;"`, ou `"CT-09"` et `"1*CT-09"`.
Le test `Symbol_attributes_count_once_per_device_and_component_reference_prevails` ne couvre que deux textes strictement identiques.
**Correction** : analyser chaque texte puis dédoublonner les **entrées** par clé pliée au niveau de l'équipement (même clé sur plusieurs membres = une occurrence ; quantités différentes : garder la plus grande et signaler un conflit). Ajouter le cas casse/espaces/`;` aux tests.

### M2 — Les symboles des folios générés (`gen.*`) sont comptés comme équipements
`src/LammeCAD.Domain/Reports/ReportSources.cs:131-184` (Components, Symbols), `Bom.cs:70-88`, `Navigation/GoToResolver.cs:51`
Aucun collecteur ne filtre le calque `gen.*`. Or `SingleLineGenerator.cs:83-90` pose de vrais `SymbolInstance` (rôles `generic`/`protection`/`source`, repère vide, `tagLocked`) sur `gen.sld.<tableau>`.
**[sonde]** Projet doré + 2 symboles `Layer = "gen.sld.x"` : « Symboles non repérés » passe de 0 à 2 lignes, « Liste des composants » de 5 à 7, et si l'un porte `article = CT-09` la nomenclature passe de 3 à 4. Après génération d'un unifilaire, le rapport « non repérés » est donc rempli de jeux de barres et de protections qui existent déjà comme circuits ; le compteur `symbols` du rapport Folios les inclut aussi.
**Correction** : un prédicat unique (`Layer.StartsWith("gen.")`, à placer à côté de `PageBuilder`) appliqué dans `ReportContext` (vue filtrée des entités dessinées servant à `DeviceModel`, Symbols, Wires, compteurs de folios) et dans `GoToResolver` selon le besoin ; test doré avec un folio unifilaire généré.

### M3 — Édition en masse du repère : verrou contourné et équipement scindé
`src/LammeCAD.Domain/Navigation/BulkEdit.cs:80-89, 112-116`
a) `Locked` ne regarde que l'entité cible, alors que `Device.Locked` (`Tagging/Devices.cs:111`) est vrai si le composant **ou l'un des symboles** est verrouillé. **[sonde]** K1 dont le contact porte `tagLocked = true` : `DeviceModel` dit verrouillé, `BulkEdit.Plan(tag = "K9")` via le composant ou via la bobine → 1 changement, 0 rejet. De plus `attr.tagLocked = ""` est accepté sur une entité verrouillée (**[sonde]** 1 changement) : le verrou s'enlève par le même outil.
b) Équipement sans composant regroupé par repère (bobine + contact « K5 ») : la ligne de l'explorateur a pour entité principale le plus petit Id de symbole ; renommer cette ligne ne renomme qu'un symbole. **[sonde]** après application : deux équipements `K5, K7` (contact orphelin). Sélectionner les deux symboles → les deux rejetés `AmbiguousTag`. Il n'existe donc aucun moyen de renommer un tel équipement.
**Correction** : résoudre la ligne en équipement (`DeviceModel.DeviceOf`) : verrou = `Device.Locked` ; cible = composant, sinon **tous** les membres du groupe (un changement par membre, comptés comme un seul objet pour l'ambiguïté). Refuser `attr.tagLocked` (ou le soumettre à une confirmation côté Application).

### M4 — `ArticleRefText.Format` n'est pas l'inverse de `Parse` : la canonicalisation altère des quantités
`src/LammeCAD.Domain/Catalog/Article.cs:109-132`, utilisé par `ProjectArticles.cs:154-158`
a) Format `"0.######"` : **[sonde]** `"0.0000001*a"` (valide, n > 0) → plan `"0*A"`, qui est ensuite **mal formé** (`errors = 1`) : l'article sort de la nomenclature. `"1.23456789*a"` → `"1.234568*A"` (quantité modifiée sans le dire).
b) `IndexOf('*')` prend le premier `*` et la référence peut en contenir : `"1*3*A"` est lu (1 × « 3*A ») puis réécrit `"3*A"`, relu 3 × « A ». Même ambiguïté pour une référence de catalogue contenant `*` ou `;` : **[sonde]** remplacement explicite vers l'article `"3*X;Y"` (accepté par `ArticleValidator`) → texte relu `3 × X` et `1 × Y`.
La spec annonce `Parse(Format(x)) = x` ; le test `Reference_text_round_trips_through_format` n'essaie que 2 décimales.
**Correction** : formater avec `"0.############################"` (ou `G29`) ; refuser `*` et `;` dans une référence, dans `ArticleRefText.Parse` **et** `ArticleValidator.Error` (référence, accessoire, remplacement) ; propriété FsCheck d'aller-retour sur des quantités décimales arbitraires de ]0, 1e6].

### M5 — `ArticleUpdatePlanner` non idempotent avec des remplacements explicites
`src/LammeCAD.Domain/Catalog/ProjectArticles.cs:166-170`
La cible explicite est rendue telle quelle, sans appliquer ensuite la règle « obsolète → chaîne ».
**[sonde]** `{A → B}`, B obsolète remplacé par C : plan 1 `A → B`, replanification avec les mêmes arguments `B → C` (invariant 4 de la spec violé). `{A → C, C → A}` : oscille `C, A, C…` à chaque exécution.
**Correction** : après la cible explicite, poursuivre la chaîne d'obsolescence depuis elle ; résoudre la table de remplacements jusqu'au point fixe avec détection de cycle (`ReplacementCycle`) ; test « replanifier = vide » avec `replacements`.

### M6 — Entrées non fiables : exceptions autres que `JsonException`, et chaîne Unicode invalide qui casse tous les moteurs
`src/LammeCAD.Domain/Catalog/ArticleJson.cs:85` ; `Catalog/Article.cs:64` (`CatalogText.Fold`)
a) `StrictJson.CheckUniqueKeys` appelle `r.GetString()` hors de tout `try` : **[sonde]** un nom de propriété `"x\ud800"` dans `lammecad-articles/1` ou `lammecad-report/1` lève `InvalidOperationException` (« Cannot read incomplete UTF-16… »), pas `JsonException`. Un importateur qui n'attrape que `JsonException` (contrat documenté) plante.
b) `string.Normalize` lève `ArgumentException` sur un substitut isolé. **[sonde]** un seul `Component.ArticleRef = "\uD800"` (ou un repère `"K\uD800"`) fait échouer `BomBuilder.Build`, `ObsoleteArticleDetector.Detect`, le rapport Composants (`InvalidOperationException: Failed to compare`), le constructeur de `GoToResolver`, `BulkEdit.Plan` ; `GoToResolver.Resolve("\uD800")` plante sur une simple saisie/collage. Les valeurs issues de JSON sont filtrées par System.Text.Json, mais pas celles venant de l'UI, d'un import DXF/Excel ou d'un collage.
**Correction** : dans `CheckUniqueKeys`, envelopper la boucle (`catch (InvalidOperationException e) → JsonException`) ; dans `Fold`, neutraliser l'entrée invalide (`s.IsNormalized()` protégé, ou remplacer les substituts isolés par U+FFFD avant `Normalize`). Ajouter les deux cas aux théories « hostiles ».

### M7 — `ChannelLinker.Link` : allocation non bornée pilotée par le catalogue (déni de service)
`src/LammeCAD.Domain/Catalog/ProjectArticles.cs:222-227, 237`
Emplacements = ⌈quantité⌉ (≤ 1 024) × canaux (≤ 256) × `Count` (≤ 1 024), soit jusqu'à 268 millions de tuples par entrée, tous matérialisés puis recopiés dans `Free`. `Link` est appelé par le rapport d'erreurs (`ReportSources.cs:364`).
**[sonde]** article valide à 8 canaux × 1 024, composant `"1024*H"` : 8,4 M d'emplacements, ~3 s, plusieurs centaines de Mio ; au maximum admis par le validateur (× 32) : mémoire épuisée. Un catalogue importé suffit, avec une référence `1024*…` dans le projet.
**Correction** : ne pas matérialiser : compteur d'emplacements libres par (article, canal) ; borner le total par équipement (p. ex. 4 096, au-delà anomalie) ; `Free` agrégé avec un nombre.

### M8 — Texte des montants : la somme des lignes affichées diffère du total affiché
`src/LammeCAD.Domain/Reports/ReportModel.cs:99-104`, `Bom.cs:133`
`TotalPrice = Price × q` garde toutes les décimales ; le texte arrondit chaque cellule à 2 décimales. **[sonde]** trois articles à 0,333 : lignes « 0.33 + 0.33 + 0.33 », total « 1.00 ». L'invariant « total = Σ lignes » n'est vrai que sur `Number`, alors que le folio de rapport et les exports n'impriment que `Text`. Fréquent avec les prix au mètre (2,105 × 12,5).
**Correction** : arrondir le prix total de **ligne** à la précision monétaire (`Math.Round(price × q, 2, MidpointRounding.AwayFromZero)`) dans `BomBuilder.Aggregate`, le total restant la somme de ces valeurs ; documenter la règle dans la spec § Lignes.

### M9 — Débordement `decimal` non maîtrisé dans la nomenclature
`src/LammeCAD.Domain/Reports/Bom.cs:61, 127, 133` ; `Bom.Total:29` ; `ReportEngine.cs:90`
Le texte de référence n'a pas de longueur maximale et `Cable.Length` n'est borné que par ≥ 0 (`ProjectDocument.cs:362`). **[sonde]** un câble `Reference = "1000000*CAB;" × 100`, `Length = 1e12`, article au mètre à 1e9 → `OverflowException` dans `BomBuilder.Build` et `ReportEngine.Run`. Un seul objet rend la nomenclature impossible à produire.
**Correction** : borner la quantité cumulée d'une occurrence et d'une ligne (saturation + anomalie `InvalidArticleRef`/drapeau `Error`), ou calculer les agrégats en `try`/saturation ; borner la longueur du texte de référence (p. ex. 2 000) dans `ArticleRefText.Parse`.

### M10 — Plans appliqués sur un état plus récent : écrasement silencieux
`src/LammeCAD.Domain/Catalog/ProjectArticles.cs:115-122` ; `Navigation/BulkEdit.cs:34-41`
`Apply` écrit `New` sans vérifier que la valeur courante vaut encore `Old`. **[sonde]** plan calculé (`b → C`), l'utilisateur saisit `A` entre-temps, `ApplyTo` → `C`. Une entité supprimée entre-temps est ignorée sans signal (**[sonde]** aucun rejet). `ApplyTo` matérialise par ailleurs une liste et ne dit pas quels changements ont réellement été appliqués.
**Correction** : `Apply` compare `Read(e)` à `Old` et lève (ou `ApplyTo` rend la liste des changements périmés) ; l'Application applique dans une seule transaction et annule si un changement est périmé. À spécifier avant d'écrire les commandes `library.update` / édition en masse.

## Mineur

1. **Limite de 200 000 articles appliquée après désérialisation** — `ArticleJson.cs:43-47`. **[sonde]** 30,6 M de caractères, 1,7 M d'articles `{"reference":"A"}` : rejet correct mais après 2,4 s et ~750 Mio de pic (plus la copie UTF-8 de `CheckUniqueKeys:72`). Compter les éléments de `articles` dans le pré-passage `Utf8JsonReader` et rejeter au 200 001ᵉ.
2. **Références contenant des caractères invisibles ou réduites à des marques** — `Article.cs:61-76`. **[sonde]** `"CT-09​"` ≠ `"CT-09"` (article « inconnu » indiscernable à l'écran) ; référence `"́"` acceptée avec une clé **vide** ; `U+2010` ≠ `-`. Retirer la catégorie `Format` dans `Fold`, refuser une clé vide dans `ArticleValidator` et `ArticleRefText.Parse`.
3. **Collisions de pliage assumées mais non testées** — « RELAIS-É » et « RELAIS-E » sont refusés ensemble à l'import (**[sonde]** `ArgumentException`), `ı`/`i`, `µ`/`μ` fusionnent. Conforme à l'ADR ; à écrire dans la spec et couvrir par un test, car l'import d'un catalogue réel peut échouer sur ce motif.
4. **Injection de formules** — une référence `=cmd|' /C calc'!A0`, une désignation `@SUM(1+1)` sont acceptées (**[sonde]**) et arrivent telles quelles dans `ReportValue.Text` ; l'export tableur/CSV de `ReportTable` n'existe pas encore (seul `Infrastructure/Import/TabularReader.cs` référence le sujet). À porter comme exigence testée de l'exporteur (préfixe `'` pour `= + - @ \t \r`), y compris pour les repères et attributs du projet.
5. **URL de fiche technique** — `ArticleCatalog.cs:126` : `https://a:b@hôte/…` et une URL contenant un espace sont acceptées (**[sonde]**). Refuser `UserInfo` non vide ; `file:`, `javascript:` et chemins UNC sont bien refusés.
6. **Énumérations combinées en texte** — `"source": "Bom, Wires"` est lu comme la valeur 3 (`Wires`) (**[sonde]**, rejet seulement parce que le champ est inconnu). Vérifier que le texte lu est un nom exact (`Enum.GetNames`).
7. **Total « Quantité » de la nomenclature prédéfinie** — `ReportTemplates.cs:19` additionne mètres et pièces (**[sonde]** doré : 22,5). Retirer l'agrégat ou regrouper par unité.
8. **Article d'un symbole de borne lié ignoré** — `Bom.cs:81-88` : si la `Terminal` n'a pas d'`ArticleRef`, l'attribut `article` du symbole lié n'est compté nulle part (**[sonde]** 0 ligne), alors que le détecteur le contrôle. Repli sur l'attribut du symbole, ou anomalie. Même silence pour une borne dont le bornier est absent (**[sonde]** 0 ligne).
9. **`BulkEdit` écrit des valeurs sans effet** — `attr.article` sur un composant crée un attribut ignoré (**[sonde]** `ArticleRef = CT-09`, `attr = TB-2.5`) ; `description`/`location` d'un symbole rattaché ne sont pas redirigées vers le composant alors que les rapports lisent d'abord le composant. Rediriger ou rejeter `NotEditable`.
10. **Avertissement « repère déjà utilisé » limité au même type** — `BulkEdit.cs:93` : donner à M1 (symbole) le repère du composant K1 ne prévient pas (**[sonde]** 0 avertissement) alors que `DeviceModel` fusionnera le symbole dans K1. Comparer aux repères d'équipements. Les rejets `AmbiguousTag` portent en outre l'Id de la cible redirigée et non celui de la ligne.
11. **Folio de rapport : titre et contenu utilisateur** — `ReportFolioGenerator.cs:31` : tout titre commençant par « Rapport » est réécrit (**[sonde]** « Rapport validé par le client » écrasé) ; un texte ajouté par l'utilisateur sur le calque `gen.report.*` est supprimé (**[sonde]**, conforme à ADR-0006 mais à signaler dans l'UI). Resserrer le motif (`"Rapport … — page n/m"`, comme l'unifilaire).
12. **Folio de rapport : lisibilité** — `ReportFolioGenerator.cs:44-52, 73-81` : largeurs calculées sans les totaux ni sous-totaux, nombres tronqués (**[sonde]** 31 colonnes : « 7… », « 4… ») ; libellé de groupe et sous-total de la colonne 0 superposés, pas de libellé « Total » quand la colonne 0 est agrégée (**[sonde]** 4 positions en double) ; titre et clé de groupe jamais tronqués ; en-tête de groupe possible en dernière ligne de page. Ne jamais tronquer un nombre (réduire les colonnes texte), inclure totaux/sous-totaux dans les largeurs.
13. **Rapport « Folios » inséré en folio** — il se cite lui-même : **[sonde]** 1ʳᵉ insertion +14, 2ᵉ exécution +4/~8, stable à la 3ᵉ. Convergent mais la commande n'est pas idempotente en une passe ; exclure les folios du même propriétaire ou itérer jusqu'au point fixe côté Application.
14. **`GoToResolver.Resolve` (préfixe)** — `GoToResolver.cs:113-115` : la coupe à 50 se fait dans l'ordre des clés avant le tri annoncé (nature, folio…) ; au-delà de 50 correspondances le résultat n'est pas « les 50 premiers » de cet ordre. Un équipement dont l'ancre est sur un folio absent est introuvable même si d'autres membres sont dessinés. Les repères en double et les repères ne différant que par la casse sont, eux, tous rendus (correct).
15. **Instantané périmé indétectable** — `GoToResolver`, `DataExplorerModel` : rien ne permet à l'appelant de vérifier que l'index correspond au document courant (cibles et `Bounds` périmés). Exposer un jeton de version fourni à la construction. `InMemoryArticleCatalog` (`SortedDictionary`, `All` = vue vivante) n'est pas sûr si un `Upsert` survient pendant un rapport en arrière-plan : à documenter.
16. **Complexité** — `ReportRecord.With` (`ReportSources.cs:31-35`) est quadratique sur un signal à très nombreux membres ; `DataExplorerModel.Locate` recalcule les six vues par appel (**[sonde]** 17 ms à 5 000 symboles, acceptable). Mesures à 5 000 symboles et **20 000** articles : nomenclature 46 ms, rapport nomenclature 116 ms, recherche 48-81 ms, erreurs 90 ms, lecture du catalogue (11 Mio) 312 ms. Le test de performance ne couvre que 2 000 articles.
17. **Tri des attributs numériques** — `ReportEngine.cs:96-102` : une colonne `attr.*` est toujours du texte, donc « 1.5 » < « 1.25 » en ordre naturel. Documenter ou tenter une lecture décimale quand les deux textes sont des nombres. `attr. ` (nom blanc) est accepté par `ReportFields.IsValid` (**[sonde]**) mais refusé par `BulkEdit.IsField`.
18. **Segments de repère** — `ReportContext.cs:68-76` : tout `+`/`=` du repère est pris pour un aspect (« DC+1 » → localisation « 1 »). N'accepter le segment qu'en tête de repère ou après un autre segment.
19. **Devise absente** des modèles `Bom`/`ReportTable` et d'`IArticleCatalog` : comparer deux nomenclatures issues de catalogues de devises différentes ne lève rien.

## Tests qui ne testent pas ce qu'ils annoncent

- `ReportEngineTests.Every_template_runs_on_the_golden_project` (ligne 28) : `t.Rows.All(...)` est vrai sur une collection vide. **[sonde]** sur le projet doré : `io = 0` et `untagged = 0` lignes ; ces deux modèles ne sont donc pas vérifiés par cette assertion (le remplacement d'`OnlyContain` a rendu le contrôle vide de sens pour eux ; les neuf autres ont de 1 à 22 lignes). Ajouter un automate et un symbole non repéré au projet de ce test et exiger `Rows.Should().NotBeEmpty()` pour chaque modèle.
- `Reference_text_round_trips_through_format` : ne détecte pas M4 (2 décimales seulement).
- `Symbol_attributes_count_once_per_device…` : ne détecte pas M1 (textes identiques).
- `Update_plan_…_is_idempotent` : idempotence testée sans `replacements` (M5).
- `Bulk_edit_tag_rules` : verrou testé sur le composant seulement (M3).
- `ReportPerformanceTests` : 2 000 articles ; pas de mesure de `Locate`, ni de lecture de fichier.
- Théories « hostiles » : aucun cas de substitut isolé, de référence `=…`, ni de dépassement du nombre d'articles.

## Vérifié et trouvé correct

- **Nomenclature dorée recalculée à la main** : CT-09 3 × 25,40 = 76,20 ; SUP-1 3 × 5 = 15 ; MPCB-10 48 ; TB-2.5 2 × 0,85 = 1,70 ; CAB-3G2.5 12,5 × 2,10 = 26,25 ; REF-INCONNUE sans prix → **167,15**, une ligne sans prix. **Comparaison** : −25,40 (K3) − 5 (SUP-1) + 51 (MPCB-10N) + 0 (M1 inconnu) = **20,60** = différence des totaux.
- Prix inconnu : cellule vide, jamais 0 ; `Bom.Total` = Σ des prix connus ; totaux et sous-totaux = Σ des `Number` en décimal exact ; `BomDiff.DeltaTotal` = Σ des écarts (lignes identiques omises d'écart nul).
- `Component.ArticleRef` non blanc prévaut sur les attributs des membres ; composant sans symbole compté ; symbole de borne lié non recompté ; accessoires sur un seul niveau (aucune récursion, cycle A↔B sans boucle) ; câble au mètre = n × longueur arrondie au mm, longueur non finie → 0.
- Quantités : `x*`, `0*`, `-1*`, `2000000*`, `1e3*`, `+2*`, `1,5*`, `1 000*`, chiffres non ASCII, `A*`, `*A` → rejetées avec erreur (**[sonde]**).
- Filtres d'occurrence appliqués avant regroupement et non réappliqués après ; les autres filtres portent sur les lignes.
- Parseurs : taille vérifiée avant toute lecture ; profondeur 100 → `JsonException` ; propriétés en double (casse ignorée) ; `NaN`, `1e400`, `1e40`, nombre en texte, énumération entière, `null` sur tout champ texte/liste/carte (**[sonde]** : `characteristics`, `articles`, `symbolKeys`, `channels`, `accessories`, `currency`, `key` à `null`), date invalide, tableau à la racine, JSON tronqué, `$type` ignoré ; URL `file:`, `javascript:`, UNC refusées.
- Moteur : champs inconnus refusés (`ArgumentException` / `JsonException`) ; tri stable (`OrderBy`) avec départage ordinal, groupes contigus ; regroupement vide géré ; déterminisme et invariance par permutation (propriétés FsCheck vertes) ; catalogue ou potentiels absents sans exception.
- `ReportFolioGenerator` : ne crée que des `TextItem`/`GraphicShape` (jamais comptés par les rapports) ; replanification vide après application ; folio généré portant du contenu utilisateur d'un autre calque conservé ; numéro, révision et titre saisi (hors motif, cf. mineur 11) conservés ; ordre du plan compatible avec `ProjectDocument` (contenu retiré avant les folios, folios ajoutés avant leur contenu, `FolioId` et type stables pour un Id dérivé).
- Plans : `ArticleUpdatePlanner` et `BulkEdit` sont purs (aucune écriture ; le document d'entrée est inchangé) ; un plan = liste plate applicable en une transaction, donc annulable en une étape ; chaîne d'obsolescence, boucle, cible inconnue et remplacement manquant signalés ; texte mal formé laissé intact.
- `GoToResolver` : immuable après construction (lecture concurrente sûre) ; `DataExplorerModel` : cache paresseux non thread-safe, documenté comme tel (un modèle par instantané) ; entrées vides, > 200 caractères, `/N`, `/N.C` hors cadre correctes.
- Performance : tous les seuils de la spec tenus, y compris avec 20 000 articles (voir mineur 16).

## Suites données

**Date** : 2026-11-13 · **Par** : architecte (auteur du module, pas le relecteur). Spec `docs/specs/phase-6.md` et ADR-0007 § 13 mis à jour. Tests de non-régression : `tests/LammeCAD.Domain.Tests/Catalog/CatalogReviewTests.cs`, `Reports/ReportReviewTests.cs`, `Navigation/NavigationReviewTests.cs` (scénarios de la revue repris).

| Point | Suite | Correction |
|---|---|---|
| M1 | corrigé | `ChannelLinker.DeviceArticles` dédoublonne les **entrées** par clé pliée (somme dans un membre, maximum entre membres, `ArticleConflict` si quantités différentes) ; casse, espaces, `;`, `1*`, caractère invisible testés. |
| M2 | corrigé | `Reports/GeneratedContent` (prédicat unique `gen.*`, folios générés) appliqué dans `ReportContext` (toutes sources, compteurs Folios, non repérés, explorateur), `GoToResolver`, détecteur, planificateur, `ChannelLinker`, `BulkEdit`. Folios générés non listés par le rapport Folios. Test doré avec folio unifilaire généré. |
| M3 | corrigé | Ligne résolue en équipement : verrou = `Device.Locked` ; groupe par repère sans composant renommé en entier ; `attr.tagLocked` et `attr.article` réservés (`ArgumentException`). Nouveau paramètre facultatif `symbols` de `BulkEdit.Plan`. |
| M4 | corrigé | `*`, `;`, clé vide, substitut isolé interdits dans une référence (`ArticleRefText.Parse` et `ArticleValidator`) ; `Format` sans perte (28 décimales), lève sur une entrée non représentable ; propriété FsCheck aller-retour ; texte > 2 000 refusé ; quantité fractionnaire d'un article à la pièce signalée (`QuantityOutOfRange`), jamais arrondie. |
| M5 | corrigé | Fonction de transition unique (explicite puis obsolescence) jusqu'au point fixe, cycle détecté ; propriété FsCheck « replanifier = vide » avec `replacements`. Effet de bord accepté : une chaîne qui atteint une référence remplacée explicitement par une cible inconnue le signale aussi. |
| M6 | corrigé | `StrictJson` convertit toute erreur de lecture en `JsonException` (pré-passage et désérialisation) ; `CatalogText.Fold` remplace les substituts isolés par U+FFFD. Nomenclature, rapports, « Aller à », édition en masse testés avec `"\uD800"`. |
| M7 | corrigé | Compteurs par (entrée, canal), aucun emplacement matérialisé ; `ChannelSlot.Count` ; > 4 096 emplacements signalé. Test au maximum du validateur (1e6 × 256 × 1 024) < 1 s. |
| M8 | corrigé | Règle unique : `ReportValue.Of` arrondit le nombre à la précision affichée ; prix total de ligne arrondi au centime dans `BomBuilder.Aggregate`. Spec § Lignes et § Texte. |
| M9 | corrigé | Quantité de ligne saturée à 1e9 → `BomLine.Error`, ligne non chiffrée, drapeau `Error` ; longueur de câble > 1e9 m → occurrence en erreur ; texte de référence ≤ 2 000. |
| M10 | corrigé | `Stale`/`IsStale` sur `ArticleUpdatePlan` et `BulkEditPlan` ; `Apply`/`ApplyTo` lèvent `InvalidOperationException` sur un plan périmé ou une entité supprimée. |
| m1 | corrigé | Éléments du tableau `articles` comptés dans le pré-passage (rejet au 200 001ᵉ). |
| m2 | corrigé | `Fold` retire la catégorie Format et ramène les tirets Unicode à « - » ; clé vide refusée. |
| m3 | corrigé | Spec complétée ; test (É/E refusés ensemble, µ/μ fusionnent). Constat différent pour `ı` : `ToUpperInvariant` ne le change pas, il reste distinct de `I` (testé). |
| m4 | corrigé (Domain) | `SpreadsheetText.Neutralize` + tests ; l'appel par l'exporteur Infrastructure reste à écrire avec l'export (hors périmètre). |
| m5 | corrigé | URL avec `UserInfo` ou espace refusée. |
| m6 | corrigé | `StrictEnumConverter` : nom exact seulement (casse ignorée) ; `"Bom, Wires"` refusé. |
| m7 | corrigé | Agrégat de quantité retiré du modèle Nomenclature. |
| m8 | corrigé | Repli sur l'attribut du symbole lié ; borne sans bornier comptée (`?:n`). |
| m9 | corrigé | `description`/`location` redirigés vers le composant ; `attr.article` réservé. |
| m10 | corrigé | Comparaison aux repères d'équipements et composants ; rejets portant l'Id de la ligne. |
| m11 | corrigé / justifié | Motif exact « Rapport … — page n/m ». Suppression du texte utilisateur sur `gen.report.*` conservée (ADR-0006 § 11) : signalement à faire dans l'UI. |
| m12 | corrigé | Totaux et sous-totaux dans les largeurs, nombres jamais tronqués, ligne « Sous-total » séparée, libellé dans la première colonne sans agrégat, titre de groupe jamais en fin de page, titre et clés ajustés. |
| m13 | corrigé | Folios générés exclus du rapport Folios : idempotent en une passe (testé). |
| m14 | corrigé | Préfixe : collecte complète, tri, coupe ; équipement atteint par un autre membre si l'ancre est hors folio. |
| m15 | corrigé | `Version` (jeton fourni) sur `GoToResolver` et `DataExplorerModel` ; non-thread-safety d'`InMemoryArticleCatalog` documentée. |
| m16 | corrigé | `ReportRecord.With` en O(1) ; vues par défaut de `Locate` en cache ; test de performance à 20 000 articles avec `Locate`. Lecture de fichier non mesurée (Infrastructure). |
| m17 | corrigé | Tri numérique des textes décimaux limité aux colonnes `attr.*` (ordre total) : un n° de fil « 1.10 » garde l'ordre naturel ; `attr. ` refusé partout. |
| m18 | corrigé | Segments lus seulement dans un repère commençant par `=`, `+` ou `-`. |
| m19 | corrigé en partie | `IArticleCatalog.Currency` (membre par défaut), `Bom.Currency`, `BomComparer` refuse deux devises différentes. Refusé pour `ReportTable` : le rendu connaît le catalogue utilisé ; à ajouter si un export doit être autoporteur. |
| Tests vides | corrigé | `Every_template_runs_on_the_golden_project` exige `Rows` non vide pour les 11 modèles (projet enrichi : automate, symbole non repéré, renvoi) ; tests d'aller-retour, d'idempotence, de verrou et théories hostiles étendus (substitut isolé, formule, dépassement du nombre d'articles). |

**Changements d'API publique** : `ArticleIssueKind.ArticleConflict`, `.QuantityOutOfRange` ; `ArticleRefText.MaxText`, `.Quantity` ; `ArticleUpdatePlan.Stale/IsStale`, `ApplyTo` → `IReadOnlyList<Entity>` et lève sur plan périmé ; `ChannelSlot.Count` ; `ChannelLinker.MaxSlotsPerDevice`, `DeviceArticles(Device, out conflicts)` ; `IArticleCatalog.Currency` (défaut « ») ; `InMemoryArticleCatalog(…, currency)` ; `BomOccurrence.Error`, `BomLine.Error`, `Bom.Currency`, `BomBuilder.MaxLineQuantity/MaxCableLength` ; `ReportValue.Digits` (et `Of` arrondit) ; `ReportFields.IsAttributeField` ; `GeneratedContent`, `SpreadsheetText` ; `BulkEditPlan.Stale/IsStale`, `ApplyTo` → `IReadOnlyList<Entity>` ; `BulkEdit.ReservedAttributes`, `Plan(…, symbols)` ; `GoToResolver(…, version)`, `DataExplorerModel.Build(…, version)`, `.Version`. Modèle `ReportTemplates.Bom` sans total des quantités.
