# ADR-0014 — Extensions de code hors processus : report jusqu'à une version stable

**Statut** : accepté · **Date** : 2026-11-19 · **Module** : F-21 (gérer les extensions) · Lot : P11 L5 · Spec : `docs/specs/11-polish.md` § 7 · Suite de : ADR-0011 § 3 (« extensions de code → décision séparée, au plus tôt P11 »)

## Contexte
Depuis P9, une extension LammeCAD est un **dossier de données** : règles de vérification `lammecad-rules/1` et exports tabulaires `lammecad-report/1`, approuvés par empreinte SHA-256, sans aucun code chargé (ADR-0011 § 3). Les logiciels de CAO électrique comparables proposent aussi des extensions **de code** (commandes, automatisations, connecteurs ERP/PLM). La parité `env.plugins.manage` est donc `partiel`.

Faits techniques qui contraignent la décision :
- .NET 8 n'a **aucun bac à sable intra-processus** : Code Access Security supprimé, `AssemblyLoadContext` isole des versions et non des droits. Une DLL chargée dans LammeCAD a tous les droits de l'utilisateur, accès au `Document` en mémoire, aux fichiers `.vcad`/`.vlib` ouverts et peut contourner `Transaction`/`ChangeSet` (ADR-0003) par réflexion.
- Une signature Authenticode atteste une **origine**, pas une **innocuité** ; elle suppose une PKI, une révocation et une politique d'éditeurs de confiance que le projet n'a pas (le certificat de diffusion lui-même reste une décision utilisateur, L7).
- L'API publique n'est pas figée : Domain, Application et le schéma `.vcad` ont changé à chaque phase (P1 à P10). Toute API offerte maintenant deviendrait une contrainte de compatibilité sur des modules [CRITIQUE] (potentiels, repérage, fichier projet, undo/redo).

## Décision
1. **Aucune extension de code avant une version stable (1.0)** de LammeCAD : ni DLL, ni script (PowerShell, Python, C# script), ni exécutable lancé par une extension, ni en processus ni hors processus. P11 ne livre **aucun code** sur ce sujet.
2. Les extensions **déclaratives** d'ADR-0011 § 3 restent le seul mécanisme : leurs règles (JSON strict, tailles bornées, chemins confinés, regex `NonBacktracking`, approbation par empreinte, fichiers exécutables ignorés et signalés) sont inchangées.
3. `PARITY.md` : `env.plugins.manage` reste `partiel` (« extensions déclaratives seulement »). L'écart est assumé et non masqué.
4. Le besoin d'automatisation est couvert d'ici là par la CLI `lammecad` (P9) : un outil externe peut piloter LammeCAD **de l'extérieur**, sans que LammeCAD n'exécute de code tiers.

## Conditions de réouverture
La décision ne peut être rouverte que par un nouvel ADR, après la version stable, et si **toutes** les conditions suivantes sont tenues par la conception proposée :

1. **Isolation par processus** : chaque extension s'exécute dans un **processus hôte séparé** (`LammeCAD.PluginHost`), lancé par LammeCAD, sans privilège supplémentaire ; jeton restreint / job object Windows (pas d'élévation, pas de processus enfants, pas de fenêtres hors celles de l'hôte) ; aucun accès réseau par défaut.
2. **Ressources bornées** : délai d'exécution par appel, quota mémoire et CPU (job object) ; dépassement = processus tué, extension désactivée pour la session, message à l'utilisateur. Une extension plantée ne fait jamais tomber LammeCAD.
3. **IPC sur canal nommé** local (named pipe ACL limitée à l'utilisateur courant), **schéma de messages versionné** (`lammecad-plugin/N`) en JSON strict, tailles et profondeur bornées ; tout message mal formé ferme le canal. Les réponses de l'extension sont des **entrées non fiables**, traitées comme les fichiers DXF/Excel.
4. **API en lecture + propositions** : l'extension lit des instantanés sérialisés (entités, sources de rapport, résultats calculés) et ne peut que **proposer** un `ChangeSet`. L'hôte LammeCAD le valide (`Error()` des entités, intégrité du document sur l'état résultant, péremption → `StalePlanException`), l'affiche en aperçu et l'applique en **une** `Transaction` (une étape d'annulation). **Aucune référence directe au `Document`**, aucun accès aux fichiers projet ou bibliothèque. Les `Potential` restent calculés par LammeCAD, jamais fournis par une extension.
5. **Signature et approbation** : signature du paquet vérifiée **et** approbation explicite par empreinte SHA-256 héritée de P9 ; toute modification du contenu désactive l'extension jusqu'à nouvel accord. La signature seule ne vaut jamais autorisation. Prérequis : PKI de diffusion et politique de révocation décidées par l'utilisateur.
6. **Journal** : chaque chargement, appel, proposition (acceptée ou refusée), dépassement et arrêt forcé est journalisé (extension, empreinte, horodatage, durée, résultat), consultable par l'utilisateur.
7. **API stable** : surface publique des instantanés et du `ChangeSet` proposé gelée et versionnée, avec tests de compatibilité ; la CLI ne charge une extension de code que sur option explicite, comme `--plugins` en P9.
8. **Revue** : l'hôte, le canal IPC et la validation des propositions sont des modules [CRITIQUE] relus par un `reviewer` distinct de l'auteur, avec tests d'abus (message géant, boucle infinie, `ChangeSet` incohérent, extension qui se relance).

## Options envisagées
| Option | Verdict | Motif |
|---|---|---|
| A. Chargement en processus (`AssemblyLoadContext`, interfaces publiques) | écartée | Aucune isolation des droits en .NET 8 ; contournement possible de `Transaction` ; un plantage emporte le document ouvert. |
| B. Chargement en processus + signature Authenticode obligatoire | écartée | La signature prouve l'origine, pas l'innocuité ; PKI et révocation absentes ; même absence d'isolation que A. |
| C. Langage de script embarqué (Lua, JavaScript, Roslyn scripting) | écartée | Bac à sable à maintenir soi-même, nouvelle surface d'attaque et nouvelle dépendance (licence à évaluer) ; Roslyn scripting n'isole rien. |
| D. Processus hôte séparé + IPC + propositions de `ChangeSet` | **retenue pour plus tard** | Seule option qui isole réellement ; reportée car l'API n'est pas stable et le coût (hôte, protocole, tests d'abus) dépasse P11. Encadrée par les conditions ci-dessus. |
| E. Extensions déclaratives seulement (statu quo P9) | **retenue maintenant** | Aucune exécution de code tiers ; couvre règles de vérification et exports. |
| F. Conteneur / machine virtuelle (Windows Sandbox, AppContainer complet) | écartée pour l'instant | Disponibilité variable selon l'édition de Windows, lourdeur d'installation ; AppContainer pourra renforcer D lors de la réouverture. |

## Conséquences
- Aucune exécution de code tiers dans LammeCAD : la surface d'attaque reste limitée aux fichiers non fiables déjà encadrés (`.vcad`, `.vlib`, DXF, Excel, `plugin.json`).
- Écart de parité assumé : pas de commandes, d'automatisations ni de connecteurs fournis par des tiers. Les intégrations passent par la CLI et les exports ouverts (ADR-0011, ADR-0012).
- Les modules Domain et Application peuvent continuer d'évoluer sans contrainte de compatibilité binaire envers des tiers.
- Le mécanisme d'approbation par empreinte de P9 est conçu pour être réutilisé tel quel (condition 5).
- Aucun fichier de code, de projet ni de test n'est ajouté par cet ADR.
