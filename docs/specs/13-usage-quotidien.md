# Spec P12 — Usage quotidien (édition de base, composants et fils)

Statut : spec architecte, 2026-11-19. Références : `docs/PARITY.md` (F-02 à F-06, lignes « à faire »/« partiel »), ADR-0003 (undo par `ChangeSet`), ADR-0004 (potentiels), ADR-0005 (repérage), ADR-0006 (bornes, câbles), spec 11 (registre, i18n).
Décisions transverses de cette spec à consigner en **ADR-0016 « Presse-papiers et collage »** (rédigé par Opus en tête de L1, avant tout code).

## 1. Lots

| Lot | Objet | Modèle | Vérifiable ici |
|---|---|---|---|
| L1-a | Presse-papiers (format, sérialisation, remappage, repérage au collage) **[CRITIQUE]** | Opus | oui (Domain/Application.Tests) |
| L1-b | Couper/copier/coller/coller en place/dupliquer, pivoter, miroir, renommer, inverser la sélection, grille, accrochage, règles | Sonnet sous spec ; rotation/miroir avec fils élastiques : Opus | oui ; règles : PNG |
| L1-c | Remplacer un symbole / un composant **[CRITIQUE]** ; rechercher et remplacer | Opus (remplacement) ; Sonnet (rechercher/remplacer) | oui |
| L2-a | Propriétés et attributs du composant, `cable.properties`, couleur de fil, « Aller à » lié | Sonnet sous spec | oui (ViewModels) ; fenêtres non affichées |
| L2-b | `component.tag.assign`, repère manuel de fil, coupure de fil **[CRITIQUE]** ; tracé ; longueur indicative | Opus | oui |

Règles communes : un lot = un commit ; `dotnet build LammeCAD.slnx -warnaserror` = 0 avertissement et tous les tests verts ; images de référence inchangées octet pour octet ; titres de commandes en fr + en (ressources, test de parité P11) ; chaque ligne PARITY touchée passe à « fait »/« partiel » avec le nom du test ; écarts dans `docs/PROGRESS.md` (ligne P12). Les lots **[CRITIQUE]** sont relus par un `reviewer` qui ne les a pas écrits ; le commit suivant intègre la revue (`docs/reviews/review-p12-*.md`). L1-a précède L1-b et L1-c ; L2-b précède L2-a pour les fichiers de commandes UI partagés (pas deux agents sur un même fichier).

## 2. Invariants communs (testés dans chaque lot)

- **I1 Une opération = une transaction** nommée (nom fr affiché dans l'historique) ; `Undo` restaure l'état exact (égalité de l'ensemble des entités), `Redo` l'état après. Une opération refusée ou annulée (Échap, erreur de validation, presse-papiers illisible) ne laisse **aucun** `ChangeSet` et ne modifie ni le document ni le presse-papiers.
- **I2 Potentiels calculés** : aucune opération n'écrit de potentiel ni ne copie d'identité de potentiel ; `PotentialService` recalcule depuis `Changed`. Test type : après l'opération, résultat du moteur sur le document ≡ résultat du moteur sur un document rechargé depuis le même ensemble d'entités.
- **I3 Repères uniques** : après toute opération, aucun repère d'équipement en double introduit par l'opération (règle `TaggingService.RenameComponent`), aucun numéro de fil verrouillé partagé par deux potentiels introduit par l'opération.
- **I4 Couches** : formats, plans, remappage, recherche, longueur = fonctions pures en **Domain** ; services et commandes en **Application** ; accès au presse-papiers Windows derrière un port `IClipboardPort` (Application) implémenté en **UI** (WPF `Clipboard`) ; aperçus et surbrillances en **Rendering** (hors document, hors undo).
- **I5 Contenu généré** (`GeneratedContent.IsGenerated`) : jamais copié, renommé, remplacé ni modifié par ces commandes (refus explicite avec message).
- **I6 Raccourcis** : aucun raccourci par défaut en double dans le registre (test sur `CommandRegistry.All` normalisé).

## 3. L1-a Presse-papiers **[CRITIQUE]**

### 3.1 Contenu (`Domain/Clipboard/ClipboardFragment`)
`record ClipboardFragment(int Version, ValueList<FolioEntity> Items, ValueList<Component> Components, Point2 Anchor, double SourceGridSpacing, string SourceProject)`.
- `Items` : entités de folio sélectionnées (`GraphicShape`, `TextItem`, `SymbolInstance`, `Wire`), hors contenu généré. `Components` : composants référencés par les symboles copiés (données seulement).
- **Non copiés** (v1) : `Folio`, `ProjectInfo`, bornes, borniers, câbles, âmes, automates, implantation, potentiels. Le nombre de liens logiques perdus (`Terminal.Levels[].Symbol`, `CableCore.From/To/Wire`, `IoPoint`) est rendu dans le résultat du collage et affiché en barre d'état.
- `Anchor` = coin bas-gauche de l'enveloppe de la sélection, accroché à la grille source. `SourceProject` = identifiant du `ProjectInfo` (sert seulement à un avertissement inter-projets).

### 3.2 Sérialisation et entrée non fiable
- Format Windows enregistré : **`LammeCAD.Fragment.v1`** (UTF-8, JSON `DomainJson.Options`, enveloppe `{ "format": "lammecad.fragment", "version": 1, ... }`). En complément, `CF_UNICODETEXT` = liste des repères et textes copiés (une ligne chacun), jamais relue.
- Lecture (`ClipboardCodec.TryDecode(ReadOnlySpan<byte>) → Result<ClipboardFragment, string>`), refus **intégral** (rien n'est collé) si : taille > **4 Mio** ; profondeur JSON > 32 ; `format`/`version` absents ou version ≠ 1 (version supérieure : message « fragment d'une version plus récente ») ; > **5 000** entités ou > 2 000 composants ; chaîne > 4 096 caractères ; nombre non fini ou |coordonnée| > 10⁶ mm ; id en double ; type non autorisé (§ 3.1) ; référence interne pendante autre que `ComponentId` (remise à nul). Jamais d'exception brute : toute `JsonException`/`InvalidDataException` devient un refus avec message.
- Le fragment remappé est validé par `ProjectDocument.ValidateWhole` sur le document + fragment **avant** la transaction ; échec = refus, document inchangé.
- Presse-papiers interne : la dernière copie est aussi gardée en mémoire (même objet décodé) ; si le contenu Windows porte le même jeton (`Guid` dans l'enveloppe), le collage utilise la copie interne.

### 3.3 Remappage (`ClipboardFragment.Instantiate(target, folioId, offset, rotation, idFactory)`, pur)
Nouveaux `EntityId` pour tout ; `FolioId` = folio cible ; `ComponentId` remappé vers le **nouveau** composant ; `ZOrder` conservé relatif, décalé au-dessus du maximum du folio cible ; calque conservé s'il existe, sinon « 0 ». Fils : `Number = null`, `NumberLocked = false` (numérotés par `wire.number.auto`, I2). Couleur et type de fil conservés.

### 3.4 Repérage au collage (décision)
- Les symboles collés forment **toujours de nouveaux équipements** : jamais rattachés à un composant existant du document cible (un contact copié seul devient un équipement distinct, pas un contact de plus de la bobine d'origine).
- Repère conservé s'il est **libre** dans le document cible (cas couper-coller, collage inter-projets) ; sinon (**conflit**, cas copier-coller dans le même projet) le repère est recalculé par `TaggingService.PlanTags(renumberExisting: true, symbols collés)` **dans la même transaction** (transaction imbriquée fusionnée, ADR-0003). Verrou de repère : levé sur les équipements renumérotés, conservé sinon. Si le gabarit ne produit pas de repère (pas de compteur), repère vidé + avertissement.
- Les conflits sont listés dans le résultat (`ancien → nouveau`).

### 3.5 Critères d'acceptation L1-a
A1 aller-retour encode/décode sans perte (FsCheck sur fragments aléatoires valides). A2 chaque cas de refus de § 3.2 a son test, document et pile undo inchangés. A3 fuzz : 10 000 mutations d'octets d'un fragment valide → aucun crash, refus ou fragment valide. A4 copier une bobine K1 + 2 contacts puis coller dans le même projet → 1 nouveau composant, repère ≠ K1, 3 symboles rattachés, K1 inchangé ; undo → document identique. A5 couper-coller K1 → repère K1 conservé. A6 coller sur un fil existant : le moteur fusionne les potentiels touchés (attendu géométrique), aucun potentiel stocké (I2).

## 4. L1-b Commandes d'édition

| Commande | Id | Raccourci | Couche | Règles / critères d'acceptation |
|---|---|---|---|---|
| Couper | `edit.cut` | Ctrl+X | App + UI | Écrit le presse-papiers **puis** supprime la sélection en 1 transaction « Couper » ; si l'écriture échoue, rien n'est supprimé. Test : port en échec → document inchangé. |
| Copier | `edit.copy` | Ctrl+C | App + UI | Aucun changement du document (pas de `ChangeSet`, `Revision` inchangée). |
| Coller | `edit.paste` | Ctrl+V | App (outil `PasteTool`) | Outil : fantôme suivant le curseur (ancre accrochée), R/Maj+R pivote, M miroir, clic = 1 transaction « Coller », Échap = rien. Sélection = entités collées. |
| Coller en place | `edit.paste.in.place` | Ctrl+Maj+V | App | Mêmes coordonnées sur le folio actif ; avertissement (non bloquant) si hors feuille ou si superposition exacte d'entités du même type. |
| Dupliquer | `edit.duplicate` | Ctrl+D | App | Copie + collage décalé de 2 pas de grille (x et y) en **une** transaction ; presse-papiers **non** modifié. Règles § 3.3-3.4. |
| Pivoter | `edit.rotate` (`component.rotate`) | R | Domain + App | +90° (horaire) autour du centre de l'enveloppe accroché à la grille. Hors outil actif uniquement (R reste `ToolKey.Rotate` dans un outil). |
| Pivoter (sens inverse) | `edit.rotate.ccw` | Maj+R | idem | −90°. 4 × R ≡ identité (égalité des entités, test). |
| Miroir | `edit.mirror` | M | Domain + App | Miroir horizontal autour de l'axe vertical du centre. Ajout `EntityEdit.MirrorAcross(x)` : symboles = bascule `Mirror` + position ; textes = position seule (jamais d'écriture inversée) ; formes/arcs = géométrie. 2 × M ≡ identité. |
| Renommer | `edit.rename` | F2 | App | Contextuel : 1 équipement → `TaggingService.RenameComponent` (refus si pris) ; 1 texte → édition du texte ; 1 fil → `wire.number.manual` ; rien de sélectionné → `folio.rename`. `folio.rename` perd son raccourci F2 (I6). |
| Inverser la sélection | `edit.select.invert` | Ctrl+Maj+I | App | Folio actif, entités sélectionnables (calques visibles, hors généré). Pas de transaction. Inverser 2 fois ≡ sélection initiale. |
| Afficher la grille | `view.grid.toggle` | F7 | UI + Rendering | État de vue (préférences utilisateur), **pas** dans le document ni l'undo. PNG : grille absente quand désactivée. |
| Accrochage grille | `view.snap.toggle` | F9 | App (`Snapper`) | Désactive l'accrochage **grille** seulement ; broches, extrémités et orthogonalité des fils restent actives (sinon connexions impossibles). Barre d'état : « ACCR. » actif/inactif. |
| Règles graduées | `view.rulers.toggle` | Ctrl+R | Rendering | Règles haut/gauche en mm du folio, graduées selon le zoom ; état de vue. Test PNG. Reportable dans PROGRESS si L1-b déborde. |

**Fils élastiques (rotation, miroir, remplacement)** : `SelectTool.RubberBand` est généralisé d'une translation unique à un déplacement **par extrémité** (`Func<Point2, Point2?>` : position de broche avant → après). Un fil non sélectionné dont une extrémité est sur une broche déplacée est reroutée orthogonalement (segment en L) ; si impossible, l'extrémité reste et la déconnexion est comptée dans le résultat. Critère : pivoter un symbole relié par 2 fils non sélectionnés → partition des potentiels inchangée (comparaison des ensembles de membres).

## 5. L1-c Remplacement, recherche

### 5.1 Remplacer un symbole `symbol.replace` **[CRITIQUE]** (pas de raccourci ; menu contextuel)
- Conserve `Id`, `Position`, `Rotation`, `Mirror`, `Tag`, `ComponentId`, `Layer`, `ZOrder` ; `Attributes` fusionnés (clés de l'ancien conservées). Seul `SymbolKey` change → les `SymbolLink` des bornes/âmes restent valides par Id.
- Correspondance des broches **par nom** de broche. Broche raccordée (fil, `SymbolLink` de borne ou d'âme) absente du nouveau symbole → **refus** listant les broches ; option explicite « remplacer quand même » qui détache ces liens dans la même transaction et les liste. Broches déplacées → fils élastiques (§ 4).
- Refus si le rôle change de famille (`DeviceModel.IsDeviceRole` différent) alors que `ComponentId` est renseigné.
- Critères : remplacer un contact NO par un NF de même brochage → fils, repère, composant et références croisées recalculées ; undo exact ; broche manquante → refus sans `ChangeSet`.

### 5.2 Remplacer un composant `component.replace`
Remplace en masse une clé de symbole par une autre sur une **portée** (sélection, folio actif, projet), chaque occurrence selon § 5.1 ; plan pur d'abord (occurrences + refus), puis application en **une** transaction ; occurrences refusées listées, jamais appliquées partiellement en silence.

### 5.3 Rechercher et remplacer `edit.find.replace` (Ctrl+H) ; Rechercher `edit.find` (Ctrl+F)
- Champs : textes (`TextItem.Text`), repères d'équipement, numéros de fil, valeurs d'attributs (symboles, composants), titres de folio. Options : casse, mot entier, expression régulière (`RegexOptions.NonBacktracking`, délai 200 ms, motif ≤ 500 caractères).
- **Plan pur** (`Domain/Navigation/FindReplace.Plan` → réutilise `BulkEditChange`/`BulkEditPlan`) affiché en aperçu (ligne : folio, élément, avant → après, refus). Refus par ligne : repère en double (I3), contenu généré (I5), valeur vide pour un repère. Lignes verrouillées incluses mais marquées.
- Application : plan **périmé** (`IsStale`) → refus et recalcul demandé ; sinon 1 transaction « Rechercher et remplacer ». Les repères passent par la propagation `SetTag` (toutes les représentations).
- Critères : 3 textes + 1 repère → 1 étape d'undo ; motif pathologique `(a+)+$` sur 10 000 « a » → réponse < 1 s ; remplacement produisant un doublon de repère → ligne refusée, autres appliquées.

## 6. L2-a Composants, câbles, navigation

| Commande | Id | Raccourci | Couche | Règles / critères |
|---|---|---|---|---|
| Propriétés du composant | `component.edit.properties` | Alt+Entrée | App + UI | Fenêtre : repère (règles de `RenameComponent`), code fonction, article (catalogue, `component.article.assign`), aspects IEC 81346 : fonction « = », emplacement « + », produit « − » via les clés existantes de `TaggingService.SetAspect` (aucun nouveau champ Domain). Multi-sélection : valeurs divergentes « (divers) », seuls les champs modifiés sont écrits. OK = 1 transaction ; Annuler = aucune. |
| Modifier les attributs | `component.attribute.edit` | — | App + UI | Grille clé/valeur (composant et symboles) : clé non vide ≤ 64 caractères, sans caractère de contrôle, unique ; valeur ≤ 4 096 ; clés d'aspect réservées (modifiables seulement par les propriétés). 1 transaction. |
| Couleur de fil | `wire.color.assign` | — | Domain + App | Nouveau champ `Wire.Color` (code IEC 60757 : BK BN RD OG YE GN BU VT GY WH PK TQ GNYE ; table avec `source` + `// À VALIDER par un électricien/BE avant usage réel`) ; défaut "" ; anciens fichiers lus sans le champ (test de rechargement). Portée : fils sélectionnés, option « tout le potentiel ». GNYE sur un potentiel non PE → avertissement (règle de vérification). |
| Propriétés du câble | `cable.properties` | — | App + UI | Repère unique, référence, type, nb d'âmes ≥ âmes affectées (sinon refus), section > 0 finie, âme PE, longueur ≥ 0 m finie, origine/destination ; avertissements `CableCheck` affichés ; 1 transaction. |
| Aller à l'élément lié | `window.goto.related` | Ctrl+Maj+G | Domain + App | Depuis la sélection (symbole, borne, câble, élément d'implantation) : liste schéma (représentations du même équipement) ↔ bornier (bornes dont un `SymbolLink` vise le symbole) ↔ implantation (`LayoutItem.Target` = composant ou bornier). Fonction pure à côté de `GoToResolver` ; navigation sans transaction. Cible unique → ouverture directe ; aucune → message. |

## 7. L2-b Repérage et fils **[CRITIQUE]** (sauf tracé et longueur)

| Commande | Id | Raccourci | Règles / critères |
|---|---|---|---|
| Affecter un repère | `component.tag.assign` | — | Dialogue : repère existant ou nouveau → `TaggingService.AssignToComponent` (1 transaction ; composants orphelins supprimés dans la même). Critère : rattacher un contact à K1 → références croisées de K1 incluent le contact ; undo restaure l'ancien composant. |
| Repère manuel de fil | `wire.number.manual` | — | Le numéro est porté par le **potentiel** : écrit `Number` + `NumberLocked = true` sur **tous** les fils du potentiel du fil désigné (1 transaction). Numéro déjà verrouillé sur un autre potentiel → refus (I3). Valeur vide → numéro effacé et verrou levé (retour à l'automatique). `wire.number.auto` ne modifie jamais un numéro verrouillé (test). |
| Couper un fil | `wire.break` | — (outil, clic sur le fil) | Clic : le fil est scindé en 2 `Wire` au point accroché ; extrémités communes → **même potentiel** (partition identique, test) ; 1re partie garde `Id`, numéro, verrou, couleur ; 2e partie : nouvel Id, mêmes valeurs. Maj+clic : coupure avec **écart** d'un pas de grille → 2 potentiels recalculés ; 2e partie : `Number = null`, verrou levé (pas de numéro dupliqué, I3). `CableCore.Wire` reste sur la 1re partie (signalé). Point sur une extrémité ou un coude → refus. |
| Tracer un fil | `wire.trace` | — | Surbrillance de tous les membres du potentiel du fil désigné, tous folios, + liste (folio, élément) ; état de vue Rendering, Échap efface ; aucune transaction. Critère PNG : membres en couleur de surbrillance, autres inchangés. |
| Longueur des fils | `wire.length.calc` | — | Estimation **indicative**, jamais stockée (recalculée comme les potentiels). Par ligne de la liste de connexions (`ConnectionLists`) : si les deux extrémités ont un `LayoutItem` dans la même enveloppe, L = distance de Manhattan entre centres + 2 × réserve (défaut 150 mm, réglage projet) ; sinon « non calculable » avec motif. En-tête de rapport : hypothèses + bandeau « indicatif, non conforme » (`CalcDisclaimer`). Test doré calculé à la main sur 3 lignes. |

## 8. Reports décidés (hors P12)
Copie des objets logiques (borniers, câbles, automates) avec leurs liens ; collage dans le presse-papiers d'autres logiciels (DXF/EMF) ; tracé de bus ; fils en T qui suivent (PROGRESS P3) ; couleur de fil rendue dans le trait (lisibilité thème sombre à décider).

## 9. Décisions ouvertes (utilisateur)
1. ~~Copier un contact seul : nouvel équipement (choix de cette spec) ou contact supplémentaire du composant d'origine (option « garder le lien ») ?~~ **Tranché (2026-11-19)** : nouvel équipement (repère libre gardé, sinon renuméroté), jamais lié au composant d'origine (ADR-0016 § 6).
2. ~~Raccourcis F7/F9 (grille/accrochage) et Ctrl+R (règles) : conventions acceptées ?~~ **Tranché (2026-11-19)** : acceptés, aucun conflit dans le registre ; F2 passe à `edit.rename` (ADR-0016 § 8).
3. Réserve par extrémité pour la longueur indicative (150 mm proposé) et prise en compte des goulottes (non prévue).

## 10. Décisions du builder (L1)
- Calques : aucune table de calques n'existe ; au collage le nom est conservé, un nom vide devient « 0 ».
- Remplacement de symbole : « attributs fusionnés » = attributs de l'instance conservés tels quels (les valeurs par défaut restent portées par la définition).
- Collage en conflit de repère : repère provisoire unique avant `PlanTags` dans la même transaction (sinon l'équipement collé rejoindrait l'existant par son repère).
- Couper : les composants laissés sans représentation (et non visés par un élément d'implantation) sont supprimés dans la même transaction (A5).
- Pivoter / miroir : l'enveloppe prend le point d'insertion des textes, pas leur boîte (le texte garde son sens de lecture au miroir).
- F2 sur un fil : exécute `wire.number.manual` s'il est enregistré (L2-b), sinon message.
- Aperçus (`edit.find.replace`, refus de `component.replace`) : boîte de confirmation de 30 lignes, pas de fenêtre dédiée.

## 11. Décisions du builder (L2)
- `Wire.Color` : champ JSON optionnel (défaut « ») ; aucune migration SQLite (schéma de tables inchangé, `user_version` 2) ; anciens fichiers lus sans le champ ; valeur non canonique (hors table, `null`) refusée à l'ouverture comme toute entité invalide. L'ajout change l'empreinte canonique des ensembles contenant des fils (`RevisionPayload.Hash`) : références `g1-check.json`, `g3-diff.json` régénérées (empreintes et nouvelle règle seulement) ; les révisions déjà stockées restent vérifiées sur leurs octets.
- Règle de vérification : `cable.wire-protective-color` (avertissement, potentiels requis).
- `wire.number.manual` : seul un numéro **verrouillé** ailleurs est refusé ; numéro identique non verrouillé ailleurs accepté (la numérotation automatique le réattribue). Longueur ≤ 64, sans caractère de contrôle.
- `wire.break` avec écart : la 2e partie commence un pas plus loin sur le segment coupé ; si la place manque en aval, la 1re partie finit un pas plus tôt ; segment trop court des deux côtés → refus.
- `wire.trace` : liste au journal (pas de panneau dédié) ; surbrillance dans le calque d'interaction (jamais dans l'image en cache).
- `wire.length.calc` : lignes des listes de raccordement des borniers et composants (chaque paire de broches une fois) ; extrémité = équipement ou bornier ; non calculable aussi si l'élément est placé plusieurs fois, d'encombrement inconnu, ou si les deux extrémités sont sur des faces différentes ; réserve hors [0, 10 000] mm refusée.
- `component.edit.properties` : repère modifiable pour un seul équipement à la fois ; code fonction porté par le composant (équipement sans composant → refus, affecter d'abord un repère) ; article saisi (plan d'édition en masse, avertissements du catalogue), pas de sélecteur.
- `component.attribute.edit` : clés réservées = fonction, emplacement, verrou de repère, article ; valeur vide = attribut retiré.
- `window.goto.related` : plusieurs cibles → choix dans une liste (formulaire) ; une borne est ouverte comme objet logique (panneau Propriétés).
- Raccourci « Alt+Entrée » : `Gestures` nomme désormais la touche Entrée « Enter » (Key.Return ≡ Key.Enter).
