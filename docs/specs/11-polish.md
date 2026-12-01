# Spec P11 — Polish (perf, i18n, thèmes, accessibilité, docs, MSIX, audit)

Statut : spec architecte, 2026-11-19. Référence : `docs/PROGRESS.md` (écarts P0-P10), `docs/PARITY.md` (212 lignes : 48 fait, 48 partiel, 88 à faire, 1 écart documenté), `docs/reviews/review-p4-tagging.md`, `docs/reviews/review-p10-import-export-print.md` § Suites données.
« 4B.6 » du plan initial = revue de parité ligne par ligne de `PARITY.md` (lot L8) ; il n'existe pas de section 4B.6 dans le fichier.

## 1. Lots

| Lot | Objet | Modèle | Dépend de | Vérifiable ici |
|---|---|---|---|---|
| L1 | Perf rendu : cache raster de pan, enregistrement `SKPicture`, mesure du pire cas | Opus (algorithme) | — | oui (Rendering.Tests) |
| L2 | i18n : infrastructure + fr (neutre) + en, interface seulement | Sonnet ; traduction en : Haiku | — | partiel (ressources testées, fenêtres non) |
| L3 | Thèmes clair/sombre/contraste élevé + accessibilité | Sonnet | L2 (mêmes fichiers UI) | partiel (contraste, rendu PNG ; chrome WPF non) |
| L4 | Gabarit de repérage blanc (sonde P11 de la revue P4, m3) côté UI | Sonnet | — | oui (ViewModel) |
| L5 | ADR-0014 extensions de code hors processus (décision, pas de code) | Opus | — | sans objet |
| L6 | Documentation utilisateur fr + commandes `help.*` | Haiku (rédaction) ; Sonnet (générateurs, commandes) | L2 | oui (générateurs testés) ; ouverture non |
| L7 | Paquet MSIX (empaquetage + validation, pas d'installation) | Sonnet | L1-L6 livrés | partiel (paquet produit et dépaqueté) |
| L8 | Revue de parité ligne par ligne + audit final | Opus | tous | oui |

Règles communes : un lot = un commit ; `dotnet build LammeCAD.slnx -warnaserror` = 0 avertissement et tous les tests verts à la fin de chaque lot ; images de référence existantes inchangées **octet pour octet** sauf mention contraire du lot ; aucun calcul présenté comme conforme (les bandeaux `CalcDisclaimer` et d'implantation restent, traduits) ; écarts et reports notés dans `docs/PROGRESS.md` (ligne P11). Deux lots qui touchent le même fichier ne tournent pas en parallèle (L2 → L3 → L6 en série ; L1, L4, L5 en parallèle).

## 2. Reports décidés (hors P11)

| Report | Motif |
|---|---|
| Rendu GPU (`SKGLElement`) | Pas de GPU ni d'écran dans la session ; non mesurable, non testable. L1 vise le logiciel. Rouvrir après un poste de test avec écran. |
| Langues de et es (interface et docs) | Pas de relecteur natif ; une traduction machine non relue serait une donnée factice. L'infrastructure L2 accepte une langue = un fichier de ressources + test de parité. |
| Documentation en anglais | Même motif ; L6 rédige en français seulement. |
| Traduction des messages Domain/Application (exceptions, raisons de `CalcResult`, en-têtes de rapports et d'exports, libellés `KindLabel` du Domain) | 42 fichiers Domain/Application portent du texte français ; les localiser impose des codes de message (changement transverse). P11 traduit la coquille UI et les titres de commandes uniquement. Écart documenté. |
| Changement de langue à chaud | Langue appliquée au démarrage (redémarrage demandé). |
| Installation MSIX, signature de confiance, mise à jour (`env.update.check`) | Voir L7 : installation = modification du système ; certificat de diffusion = décision utilisateur. |
| Extensions de code | Décision ADR-0014 (L5) ; aucune implémentation en P11. |
| Renvois incrémentaux, seuils de perf fixes des tests Domain (écarts P4) | Hors rendu ; non bloquants. |

## 3. L1 — Performance du rendu [CRITIQUE : rendu partagé écran/papier]

État : pire cas (5 000 symboles + 20 000 segments, `RenderTests` l. 360-410) ≈ 105 ms folio entier, ≈ 62 ms vue zoomée, raster logiciel ; budgets de test 650/400 ms (médiane de 11).

Décision : on ne vise pas 60 fps sur la **première** image du pire cas (non atteignable en raster logiciel sans perte d'exactitude). On vise 60 fps sur les **images d'interaction** (pan) par cache, et une baisse mesurée du coût de la première image.

1. `FolioRasterCache` (nouveau, `src/LammeCAD.Rendering/FolioRasterCache.cs`) : image du contenu du folio (hors calque de sélection/aperçu d'outil) pour une caméra donnée. Clé = (folio, révision du document, zoom exact, thème, taille). Pan d'un nombre **entier** de pixels au même zoom : copie de l'image décalée + rendu des seules bandes découvertes (clip). Pan fractionnaire, changement de zoom, de thème, de taille ou de révision : rendu complet.
   - Révision : compteur monotone exposé par `Document` (incrémenté à chaque `ChangeSet` appliqué, y compris undo/redo). Si absent, l'ajouter dans Application avec test (undo incrémente aussi).
2. Enregistrement `SKPicture` des entités statiques par folio (réutilisé tant que la révision ne change pas) : autorisé seulement si les références restent octet pour octet.
3. Regroupement par style (un `SKPath` pour plusieurs segments) : **interdit** s'il modifie un pixel des références (l'anticrénelage des recouvrements diffère). Si l'implémenteur le juge nécessaire, il le propose dans une note d'ADR et régénère les références après contrôle visuel ; sinon il s'abstient.
4. `FolioCanvas` (UI) consomme le cache ; zoom à la molette : mise à l'échelle provisoire de l'image puis rendu complet au repos (logique de décision dans Rendering, testée ; affichage non vérifiable).

Critères d'acceptation (Rendering.Tests, médiane de 11 après échauffement, même processus) :
- A1 Exactitude : pour 20 déplacements entiers aléatoires (graine fixe, ±1 à ±300 px, deux axes) sur le folio pire cas et sur 3 folios de référence existants, image cachée+décalée+bandes == rendu direct, **pixel pour pixel**.
- A2 Invalidation : modifier, annuler ou rétablir une entité change la révision et force le rendu complet (test : la couleur d'un symbole déplacé apparaît à la nouvelle position).
- A3 Perf pan : pan de 10 % de la largeur ≤ 25 % du temps du rendu complet mesuré dans la même exécution, et ≤ 16,7 ms en absolu (seuil de garde 40 ms dans le test pour la charge machine ; la valeur réelle est consignée).
- A4 Pas de régression : rendu complet pire cas ≤ valeur de référence mesurée avant le lot (consignée dans le commit) × 1,1 ; références PNG inchangées.
- A5 Mémoire : une image par folio ouvert au plus ; libérée à la fermeture de l'onglet (test sur le compteur du cache).
Hors périmètre : GPU, rendu multithread, LOD/simplification des symboles à faible zoom (changerait les pixels), impression/PDF (inchangés).

## 4. L2 — i18n (infrastructure, fr, en)

Décisions (ADR-0013 « i18n et thèmes », rédigée par l'architecte avant implémentation) :
- Ressources `.resx` dans `src/LammeCAD.Application/Localization/` : `Strings.resx` (neutre = **français**, `[assembly: NeutralResourcesLanguage("fr")]`) et `Strings.en.resx`. Accès via une classe `Text` (clé → chaîne, `CultureInfo` explicite, jamais `CurrentUICulture` implicite dans Application). Domain ne dépend de rien et n'est pas localisé en P11.
- Titres de commandes : clé `cmd.<id>` ; `CommandDef.Title` reste la valeur française (repli) ; `CommandRegistry` expose `Title(id, culture)`. Menus : clé `menu.<nom>`.
- UI : chaînes des fenêtres construites en code (`*.cs` de `src/LammeCAD.UI`, 30 fichiers) et de `MainWindow.xaml` remplacées par `Text.Get(...)` ; nombres et dates formatés avec la culture choisie ; les unités restent en mm.
- Choix `env.language.set` : `fr` | `en`, persisté dans `UiSettings` (`Language`, défaut = culture du système si fr/en, sinon fr) ; appliqué au démarrage.
- Raccourcis : inchangés quelle que soit la langue.

Fichiers : `src/LammeCAD.Application/Localization/*`, `Commands/CommandRegistry.cs`, `src/LammeCAD.UI/**` (chaînes), `UiSettings.cs`, `App.xaml.cs`, tests `tests/LammeCAD.Application.Tests/Localization/*`, `tests/LammeCAD.UI.Tests/*`.

Critères :
- B1 Parité : ensembles de clés fr et en identiques ; aucune valeur vide ; même nombre et mêmes indices de paramètres `{n}` par clé ; mêmes raccourcis clavier `_X` présents (un par libellé de menu).
- B2 Chaque `CommandDef` du registre a une clé `cmd.<id>` dans les deux langues (test qui parcourt le registre).
- B3 Aucune chaîne française littérale restante dans les ViewModels (test : réflexion sur les propriétés de libellé des ViewModels construits en culture en → aucune ne contient de caractère accentué français ni ne figure dans `Strings.resx` sans être aussi dans en). Les fenêtres non construites en test sont listées « non vérifiées à l'écran ».
- B4 `UiSettings` : aller-retour de `Language` ; valeur inconnue → fr.
- B5 Traduction en : produite par Haiku, relue par Sonnet sur un échantillon de 50 clés ; termes normatifs (ex. « borne », « bornier », « repère ») selon un glossaire `docs/i18n-glossaire.md` validé dans le même lot — **À VALIDER par un électricien/BE** pour les termes métier.
Hors périmètre : voir § 2 (de/es, Domain, docs en, langue à chaud).

## 5. L3 — Thèmes et accessibilité

État : `Theme.Light`/`Theme.Dark` (Rendering) ; `UiSettings.DarkTheme` persisté ; thème sombre non appliqué aux menus/barre d'outils (écart P0).
- Remplacer `DarkTheme` par `Theme` (`Light` | `Dark` | `HighContrast` | `System`), lecture compatible de l'ancien booléen (test). `System` suit `SystemParameters.HighContrast` puis le thème d'application Windows.
- `Theme.HighContrast` (Rendering) : fond noir, encre blanche, fils jaunes, accent cyan.
- Chrome WPF : un `ResourceDictionary` par thème (`src/LammeCAD.UI/Themes/*.xaml`) appliqué aux menus, barres d'outils, panneaux AvalonDock (thème AvalonDock fourni par le paquet existant). **Non vérifiable à l'écran.**
- Accessibilité : `AutomationProperties.Name` sur chaque élément de menu, bouton d'outil et champ de formulaire (dérivé du libellé localisé) ; ordre de tabulation des formulaires générés par `FormWindow` = ordre des champs ; tout outil accessible au clavier par la palette (déjà le cas, test de non-régression) ; le canevas expose le nom du folio et le nombre d'éléments sélectionnés.
Critères :
- C1 Contraste (test pur sur les couleurs) : encre/papier et texte d'interface ≥ 4,5:1 ; fils, broches, grille/papier ≥ 3:1 (WCAG 2.x, luminance relative) pour les trois thèmes. Couleurs ajustées si nécessaire ; dans ce cas seules les références du thème modifié changent, régénérées et contrôlées visuellement.
- C2 Image de référence `references/theme-dark.png` et `theme-highcontrast.png` (folio de test G existant).
- C3 Test qui construit les menus et formulaires générés (logique, sans affichage) et vérifie un nom d'automatisation non vide partout.
Hors périmètre : lecteur d'écran réel (Narrateur) non exercé ; thèmes personnalisés par l'utilisateur ; couleurs par calque.

## 6. L4 — Gabarit blanc (sonde P11, revue P4 m3)

Décision existante (revue P4, suites m3) : réglage blanc = non défini → gabarit du schéma (`EffectiveTemplate`). Le Domain est conforme et testé (`ReviewP4RegressionTests.M3_*`).
Reste : la fenêtre de réglages de repérage (`TaggingViewModels.cs`) doit (a) enregistrer un champ vidé comme **absence de clé** (pas de chaîne vide persistée), (b) afficher en indication le gabarit effectif du schéma choisi, (c) refuser un gabarit non blanc invalide avec le message de `FormatException` (clé nommée).
Critères : D1 vider le champ puis valider → `tag.template` absent de `ProjectInfo.Settings`, une seule transaction, annulable ; D2 l'indication suit le changement de schéma ; D3 gabarit `{X}` → erreur affichée, aucune transaction. Tests dans `tests/LammeCAD.UI.Tests` (ViewModel).
Hors périmètre : modifier la décision m3 ; m1 (écarté et documenté).

## 7. L5 — ADR-0014 extensions de code

Livrable : `docs/adr/0014-extensions-code-hors-processus.md` seulement. Décision attendue de l'architecte : **pas d'extension de code avant une version stable** ; conditions d'une ouverture ultérieure (processus hôte séparé, IPC sur canal nommé avec schéma versionné, API en lecture + propositions de `ChangeSet` validées par l'hôte, aucune référence directe au Document, signature et approbation par empreinte héritées de P9, délai d'exécution et quota mémoire, journal). Options écartées et motifs. Aucun fichier de code ; `PARITY.md` `env.plugins.manage` reste `partiel`.

## 8. L6 — Documentation utilisateur (fr)

- `docs/user/fr/` : `index.md`, `prise-en-main.md`, un fichier par domaine (dessin, symboles, câblage et potentiels, repérage, borniers/câbles/automates, rapports et catalogue, calculs, implantation, vérification et révisions, import/export/impression, CLI → lien `docs/cli.md`), `limites.md` (reprend les écarts de `PROGRESS.md` en langage utilisateur, **dont : aucun calcul n'est conforme à une norme ; tables À VALIDER**), `raccourcis.md`, `licences.md`.
- `raccourcis.md` et `licences.md` sont **générés** (outil `tools/` ou test d'or) : raccourcis depuis `CommandRegistry` ; licences depuis `Directory.Packages.props` + table de licences connues (paquet sans licence connue → échec).
- Commandes : `help.docs.open` (ouvre `index.md` installé ou son rendu HTML local), `help.shortcuts.show`, `help.license.info`, `help.about` (version d'assemblage, mention QuestPDF Community « à vérifier avant diffusion commerciale »), `help.log.open` si un journal existe déjà, sinon reste `à faire`.
Critères : E1 `raccourcis.md` == sortie du générateur (test) ; E2 `licences.md` == sortie du générateur et aucune licence commerciale (FluentAssertions 6.12.x Apache-2.0 vérifié) ; E3 tout id de commande cité dans `docs/user/fr` existe dans le registre (test) ; E4 aucun lien relatif cassé dans `docs/user` (test) ; E5 textes relus par Sonnet contre le comportement réel (pas de fonction annoncée absente de `PARITY.md` `fait`/`partiel`).
Hors périmètre : didacticiel interactif, recherche dans l'aide, nouveautés, documentation en/de/es, captures d'écran WPF (impossibles ; illustrations par rendus Skia PNG autorisées).

## 9. L7 — MSIX

Outils présents : Windows SDK 10.0.26100 (`makeappx.exe`, `makepri.exe`, `signtool.exe`). L'empaquetage est donc dans le périmètre ; l'installation ne l'est pas.
- `packaging/msix/` : `AppxManifest.xml` (identité, `uap:FileTypeAssociation` `.vcad`/`.vlib` reprenant l'association existante, alias d'exécution `lammecad` pour la CLI, ressources fr/en), logos PNG générés par un rendu Skia de `app.ico` ou d'un dessin vectoriel (aucun asset tiers), script `packaging/msix/build.ps1` : `dotnet publish` autonome win-x64 (UI + CLI) → `makepri` → `makeappx pack` → signature par certificat **de test** auto-signé créé dans le dossier de travail (jamais importé dans un magasin de certificats).
Critères : F1 `makeappx pack` sans erreur (validation du manifeste) ; F2 `makeappx unpack` puis comparaison : exécutables UI et CLI, ressources satellites `en`, symboles, modèles et articles présents ; F3 la CLI publiée répond `lammecad --version` hors paquet ; F4 `signtool verify` rapporte une signature présente (chaîne non approuvée attendue, documentée).
Hors périmètre : `Add-AppxPackage` (modifie le système), certificat de diffusion, Store, mise à jour automatique, ARM64. Si un outil manque à l'exécution : lot arrêté, écart documenté dans `PROGRESS.md`, pas de contournement.
Décision utilisateur requise : identité d'éditeur (`Publisher`) et certificat de diffusion.

## 10. L8 — Revue de parité et audit final

Revue de parité (`docs/PARITY.md`, 212 lignes) :
- Chaque ligne `fait` cite un test existant (test automatisé qui extrait les noms de la colonne Test et les cherche dans `tests/**`) ; sinon → `partiel`.
- Chaque ligne `partiel` porte sa lacune en clair ; chaque `à faire` restant est classé « hors v1 » ou « report » avec renvoi à `PROGRESS.md`.
- Les commandes livrées en P11 (`env.language.set`, `env.theme.set`, `help.*`) mises à jour.
- Aucune ligne ne nomme un produit ou un format propriétaire.
Audit (Opus, agent qui n'a pas écrit L1-L4) :
- build `-warnaserror`, tous les tests (nombre consigné par projet) ; aucun `TODO`, `NotImplementedException`, donnée factice non signalée (articles `DEMO-` signalés) ;
- couches : test d'architecture (références de projets + `using`) : Domain sans dépendance, Application → Domain, etc. ;
- tables normatives : toutes portent `source` et « À VALIDER » (test de recherche) ;
- fichiers : écriture atomique et `integrity_check` couverts par des tests existants (liste) ;
- revue indépendante de L1 (critique) dans `docs/reviews/review-p11-polish.md` avec section « Suites données » ;
- `PROGRESS.md` : P8/P9/P10 encore marqués « en attente de relecture » alors que les revues existent → corriger ; ligne P11 remplie.
- Couverture : `coverlet.collector` absent du cache NuGet ; si la restauration réseau est possible et l'utilisateur l'accepte, mesurer (cible Domain > 90 %, Application > 80 %) ; sinon l'écart « couverture non mesurée » reste.
Critère : G1 le test de parité passe ; G2 le test d'architecture passe ; G3 rapport d'audit sans bloquant ouvert.

## 11. Points de décision pour l'utilisateur

1. Identité d'éditeur et certificat de diffusion MSIX (L7 produit un paquet signé en test seulement).
2. Report de de/es et de la doc anglaise confirmé ? (sinon : traducteur natif requis).
3. ADR-0014 : refus des extensions de code avant version stable — à confirmer.
4. Autoriser l'ajout de `coverlet.collector` (MIT, restauration réseau) pour mesurer la couverture.
5. Glossaire fr/en des termes métier : relecture par un électricien/BE.
