# Spec 20 — Macros (schémas types réutilisables) (P20)

Statut : spec, 2026-11-28. Ligne PROGRESS P2 « macros ». Références : ADR-0003 (undo par `ChangeSet`), ADR-0016 (fragment, repérage au collage), spec 15 § 5 (blocs L4-c), spec 19 (rail).

## 0. Existant réutilisé (ne pas recréer)
| Besoin | Existant réutilisé |
|---|---|
| Contenu dessiné (symboles, fils, textes, formes, composants + articles + propriétés) | `ClipboardFragment` (`Create`, `Instantiate`), validation **unique** par `ClipboardCodec.TryDecode` |
| Sélection → fragment | `ClipboardService.CreateFragment` |
| Repérage | `TaggingService.PlanTags(renumberExisting: true, symboles)` (règles du projet : gabarit, lettres, schéma) ; repère provisoire `U+2060` comme le collage |
| Numérotation des bornes / fils | `TerminalNumbering.Plan`, `TaggingService.PlanWires` (même réglage que l'outil Fil : `draw.wire.autonumber`) |
| Bibliothèque de fichiers | code de `BlockLibraryStore` extrait en `LibraryFileStore<T,THeader>` (générique, comportement inchangé) partagé par blocs et macros |
| Aperçu | rendu Skia du folio (`SceneRenderer`) dans un projet temporaire (`FragmentPreview`, extrait de `BlockPreview`) |
| Pose interactive | `PasteTool` (fantôme, R / Maj+R / M, accrochage grille), nouveau constructeur à délégué de validation |

Les **blocs** (spec 15) restent tels quels (format `lammecad.block` v1 inchangé). Une macro est un bloc enrichi : objets logiques (borniers, bornes, câbles, âmes), variables, point d'insertion, règle de repérage.

## 1. Modèle (Domain, `LammeCAD.Domain/Macros`)
```csharp
public sealed record MacroVariable(string Name, string Label, string Default);
public sealed record MacroHeader(string Name, string Description, string Category, DateTimeOffset CreatedUtc,
    Point2 InsertionPoint, bool RenumberTags, ValueList<MacroVariable> Variables);
public sealed record MacroLogic(ValueList<TerminalStrip> Strips, ValueList<Terminal> Terminals, ValueList<Cable> Cables, ValueList<CableCore> Cores);
public sealed record Macro(MacroHeader Header, ClipboardFragment Fragment, MacroLogic Logic);
```
- `InsertionPoint` : point du fragment (mm, repère du folio source) placé sous le curseur ; accroché à la grille source.
- `RenumberTags` (défaut vrai) : tous les équipements de la macro reçoivent les prochains repères libres du projet.
- `Variables` : ≤ 16 ; nom `[A-Za-z][A-Za-z0-9_]{0,31}` unique (insensible à la casse) ; libellé ≤ 64 ; défaut ≤ 128 ; aucun caractère de contrôle ni de format.
- `Logic` : objets logiques **entièrement** rattachés au contenu : bornier dont au moins une borne a un niveau lié à un symbole de la macro ; bornes liées ; câble dont une âme vise un fil ou un symbole de la macro (toutes ses âmes). Les liens vers l'extérieur de la sélection sont remis à nul. Automates et voies d'E/S : non emportés, comptés (« liens non enregistrés »).

## 2. Format de fichier `.vmacro` (entrée non fiable)
`{ "format": "lammecad.macro", "version": 1, "header": {…}, "fragment": <enveloppe lammecad.fragment complète>, "logic": { "strips": [...], "terminals": [...], "cables": [...], "cores": [...] } }`
- Taille ≤ `ClipboardCodec.MaxBytes + 256 Kio` vérifiée **avant** lecture ; UTF-8 valide ; profondeur JSON ≤ 33 ; chaînes ≤ 4 096 et nombres finis (balayage de `logic`).
- Version supérieure : message dédié. En-tête : nom 1-64 non vide, catégorie ≤ 64, description ≤ 1 024, point d'insertion fini |v| ≤ 1e6, variables comme § 1.
- Fragment : confié tel quel à `ClipboardCodec.TryDecode` (aucune limite dupliquée).
- Logique : ≤ 64 borniers, ≤ 1 000 bornes, ≤ 64 câbles, ≤ 1 000 âmes ; types exacts par liste ; identifiants uniques (logique ∪ fragment) ; champs obligatoires non nuls ; 1-16 niveaux par borne ; références internes seulement (borne → bornier de la macro ; niveau → symbole du fragment ; âme → câble de la macro, fil du fragment, symboles du fragment ; extrémités de câble → bornier ou composant de la macro ; connecteur apparié → bornier de la macro) sinon refus intégral.
- Vignette : **non stockée** (aucune image à décoder) ; générée à l'affichage par Skia.
- Écriture : déterministe, atomique (temporaire dans le même dossier puis remplacement), relue avant écriture.

## 3. Bibliothèques
- **Utilisateur** : `%APPDATA%\LammeCAD\macros\*.vmacro` (mêmes règles que les blocs : nom unique insensible à la casse, fichier illisible ou en double omis et journalisé, ≤ 1 000 listés).
- **Macros de départ** : écrites en code (`StarterMacros`), lecture seule, symboles IEC du dépôt, articles `DEMO-…` fictifs, valeurs « À VALIDER ». Un nom de l'utilisateur identique à une macro de départ la masque.
- **Favoris** : préférence d'interface (`ui.json` : `MacroFavorites`), jamais dans le projet.
- Stockage dans le fichier projet : **non fait** (report, § 9) ; le `.vcad` est inchangé.

## 4. Insertion (Application, `MacroService.Insert`) **[CRITIQUE]**
Une seule transaction « Insérer la macro « nom » » (une étape d'annulation) ; refus = aucun `ChangeSet`, message.
1. **Variables** : `{{NOM}}` remplacé (valeur saisie, sinon défaut) dans : textes ; repère et attributs des symboles ; repère, code fonction, référence article et attributs des composants ; repère, référence, type et attributs des câbles ; repère, localisation, description et attributs des borniers ; numéro, référence article et attributs des bornes. Jeton inconnu laissé tel quel. Valeur : ≤ 128 caractères, sans contrôle/format ; chaîne résultante ≤ 4 096.
2. **Géométrie** : `Instantiate` avec ancre = point d'insertion ; miroir puis quarts de tour autour de lui, puis translation au point accroché à la grille.
3. **Repères d'équipements** (révisé fix p20/c) : lettres de la macro conservées comme code fonction quand elles prolongent la lettre de la définition (« -KM? » sur K → KM), hors ANSI et lettre traduite ; `RenumberTags` ou repère contenant `?` (ex. « -Q? », « -KM? ») → prochain repère libre selon les règles du projet ; sinon repère conservé s'il est libre, recalculé s'il est pris (règle du collage). Un équipement = un composant (ou un groupe de symboles de même repère) : bobine, pôles et contacts reçoivent **le même** repère. Équipement sans lettre de fonction : repère vidé + avertissement.
4. **Borniers** (révisé fix p20/c) : lettre et numéro lus dans le repère de la macro (« -X1 » → X, 1), repère rendu par le gabarit du projet (même convention que les équipements) ; `?` → nouveau bornier au prochain repère libre ; repère existant de même genre (Kind, Gender) → les bornes rejoignent ce bornier (genre différent : repère libre suivant + avertissement), placées après ses bornes, et sont numérotées à la suite (numéros de la macro effacés et déverrouillés) ; sinon nouveau bornier avec ce repère. Les symboles de borne liés prennent le repère final du bornier.
5. **Câbles** (révisé fix p20/c) : repère rendu par le gabarit du projet ; `?` ou déjà pris → prochain libre ; attribut `macro.crossSection` (variable) converti en section, invalide = refus ; jetons `{{@CABLE}}`/`{{@CABLEn}}` des textes remplacés par le libellé généré (repère, type, désignation) ; âmes reliées aux nouveaux fils/symboles ; extrémités → bornier final ou nouveau composant.
6. **Fils** : sans numéro (règle du collage) ; si le réglage « numéroter les fils automatiquement » est actif, `PlanWires(false)` dans la même transaction. Potentiels : calculés par le moteur (jamais écrits).
7. **Renvois** : le libellé est conservé (il rejoint le potentiel de même nom du projet, ex. L1/L2/L3, 24V/0V) ; modifiable par variable.
8. **Articles** : références conservées telles quelles (ou issues des variables), aucune vérification bloquante contre la base d'articles.
Résultat : `PasteResult` (ids posés, renommages `ancien → nouveau` des équipements, borniers et câbles, avertissements).

## 5. Création (`MacroService.Create`)
Sélection du folio actif → `ClipboardService.CreateFragment` (refus identiques : rien de copiable, contenu généré, limites) ; jeton et projet source vidés ; point d'insertion (coin bas-gauche, haut-gauche ou centre de l'enveloppe, accroché) ; variables = jetons `{{NOM}}` trouvés dans le contenu (défaut vide) + variables fournies ; logique § 1 ; macro encodable et relisible sinon refus. Le document n'est jamais modifié.

## 6. Interface
- Rail : espace **Macros** (après Symboles) : tuiles `macro.create`, `macro.import` ; liste = panneau Macros (recherche nom/catégorie/description, filtre favoris, vignettes, double-clic ou Entrée = insérer, glisser-déposer sur le folio = pose au point de dépôt avec les valeurs par défaut, menu : insérer, favori, modifier, renommer, supprimer, exporter ; macros de départ en lecture seule).
- Commandes (menu Insertion, F-13) : `macro.create` (aussi dans la mini-barre contextuelle de la sélection), `macro.insert` (**Ctrl+Maj+M** : libre dans le registre, non protégé, ni touche nue ni touche d'outil ; sans paramètre ouvre l'espace Macros), `macro.edit` (catégorie, description, défauts des variables, renumérotation), `macro.rename`, `macro.delete`, `macro.import`, `macro.export`.
- Insertion depuis la liste : si la macro a des variables, formulaire des valeurs (défauts pré-remplis), puis outil de pose (fantôme, R, Maj+R, M, Échap).
- i18n fr + en (`Strings_Macros`), jetons `Volt.*` en `DynamicResource`.

## 7. Macros de départ (À VALIDER)
Départ moteur direct (puissance + commande marche/arrêt auto-maintien sur le même contacteur), départ moteur variateur, commande marche/arrêt auto-maintien, arrêt d'urgence, voyant de signalisation, alimentation 24 V. Toutes : catégorie, description signalant « valeurs indicatives À VALIDER », `Source` en commentaire.

## 8. Tests
Codec : aller-retour sans perte, fichiers hostiles (taille, version, en-tête, variables, références pendantes, types, NaN, 10 000 mutations sans exception). Store : aller-retour, écriture atomique. Service : repères (-Q?, -KM? → libres, bobine/contacts même repère), deux insertions sans collision, fils reconnectés et potentiels identiques à un dessin manuel équivalent, annulation en une étape, variables, borniers fusionnés et numérotés à la suite, câbles renumérotés, refus sans `ChangeSet`. Départ : chaque macro de départ valide, encodable, insérée deux fois puis projet enregistré/rouvert à l'identique. UI : commandes, rail, raccourci sans conflit. Rendu : PNG d'un folio avec 2 départs moteur (`artifacts/macro-shots/`).

## 9. Reports
Macro sur plusieurs folios (puissance + commande sur folios distincts) ; macros stockées dans le projet ; mise à jour des occurrences posées ; automates/voies d'E/S emportés ; éditeur graphique de variables (les variables viennent des jetons `{{NOM}}`).
