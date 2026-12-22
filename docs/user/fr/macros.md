# Macros (schémas types)

Une macro est un morceau de schéma réutilisable, déjà câblé et repéré, que l'on pose en un clic : départ moteur, circuit de commande, voyant, alimentation… Elle emporte les symboles, fils, textes, formes, composants (avec leurs références d'articles et propriétés), les borniers et bornes liés, les câbles et leurs âmes.

**Avertissement** : les macros livrées sont des schémas de principe avec des articles `DEMO-…` fictifs ; leurs valeurs sont indicatives et marquées « À VALIDER par un électricien/BE avant usage réel ».

## Espace Macros

- Interface épurée : bouton **Macros** du rail (sous Symboles). Le panneau montre les vignettes, un champ de recherche (nom, catégorie, description ; accents et casse ignorés) et le bouton ★ qui ne garde que les favoris.
- Interface classique : **Insertion › Insérer une macro** (`macro.insert`, **Ctrl+Maj+M**) sans macro choisie ouvre le panneau dans une fenêtre.
- Double-clic ou Entrée : insère la macro ; **glisser** une vignette sur le folio la pose au point de dépôt (valeurs par défaut des variables).
- Clic droit : insérer, ajouter/retirer des favoris, modifier, renommer, supprimer, exporter. Les **macros de départ** sont en lecture seule (on peut les exporter, puis réimporter la copie pour la modifier).

## Macros de départ

| Macro | Contenu |
|---|---|
| Départ moteur direct | renvois L1/L2/L3, disjoncteur moteur, contacteur, bornier -X1, câble 4G, moteur M 3~, et commande marche/arrêt avec auto-maintien sur le même contacteur (renvois 24V/0V) |
| Départ moteur variateur | renvois L1/L2/L3, disjoncteur moteur, variateur, bornier -X1, câble 4G, moteur M 3~ |
| Commande marche/arrêt auto-maintien | arrêt (NF), marche (NO), contact 13-14 du contacteur, bobine |
| Arrêt d'urgence | coup de poing NF entre 24V et un renvoi de sortie (variable `SORTIE`, défaut 24V-AU) |
| Voyant de signalisation | voyant entre 24V et 0V, libellé en variable |
| Alimentation 24 V | renvois L1/N, disjoncteur 2P, alimentation à découpage, renvois 24V/0V |
| Départ moteur inverseur | disjoncteur moteur, deux contacteurs (phases L1 et L3 croisées), bornier, câble, moteur, commande des deux sens avec verrouillage électrique |
| Départ moteur étoile-triangle | contacteurs de ligne, étoile et triangle, relais temporisé, moteur à six bornes, commande |
| Départ moteur démarreur progressif | disjoncteur moteur, contacteur, démarreur progressif, bornier, câble, moteur, commande |
| Pompe de relevage | départ moteur protégé, commande par flotteurs, voyants |
| Éclairage par télérupteur | disjoncteur, télérupteur, boutons poussoirs en parallèle, lampes |
| Arrêt d'urgence avec relais de sécurité | arrêt d'urgence à deux canaux, relais de sécurité, réarmement, contacteurs contrôlés |

Ces schémas sont indicatifs : faites-les valider par un électricien ou un bureau d'études avant tout usage réel.

## Insérer une macro

1. Choisir la macro ; si elle a des variables (puissance, libellé, articles…), un formulaire propose leurs valeurs par défaut.
2. Le fantôme suit le curseur, accroché à la grille : **R** / **Maj+R** pivote, **M** retourne (miroir), **Échap** annule.
3. Un clic pose la macro en **une seule étape d'annulation** (Ctrl+Z l'enlève entièrement).

Règles appliquées à la pose :

- **Repères** : les équipements reçoivent les prochains repères libres selon les règles de repérage du projet (un repère « -Q? » ou « -KM? » est toujours à attribuer). La bobine, les pôles et les contacts d'un même contacteur gardent **le même** repère. Les lettres écrites dans la macro sont conservées quand elles précisent celle du symbole (« -KM? » sur une bobine K donne KM1, devenu code fonction du composant), sauf en schéma ANSI ou si le projet traduit la lettre. Une macro créée sans renumérotation garde ses repères s'ils sont libres ; un composant sans symbole garde son repère s'il est libre (il n'est pas renuméroté).
- **Borniers** : leur repère suit le même gabarit que les équipements (« -X1 » dans la macro = bornier X n° 1 du projet : X1 ou -X1 selon le gabarit). Un bornier existant de ce repère et de même genre (bornier ou connecteur, mâle ou femelle) reçoit les bornes à la suite, numérotées après les siennes ; de genre différent, un nouveau bornier est créé au repère libre suivant, avec un avertissement. Un repère « -X? » crée toujours un nouveau bornier. Sur le folio, la première borne liée affiche la désignation complète (« -X1:1 »), les suivantes leur numéro (« :2 »).
- **Câbles** : repère selon le même gabarit ; « -W? » ou déjà pris prend le prochain libre ; les âmes suivent les nouveaux fils. La section peut venir d'une variable (attribut `macro.crossSection` du câble, ex. `{{SECTION}}` : nombre > 0 et ≤ 1000 mm², sinon refus) ; un texte `{{@CABLE}}` (ou `{{@CABLE2}}`…) devient le libellé du câble généré depuis l'entité (« -W1 H07RN-F 4G2,5 mm² ») au moment de la pose.
- **Fils** : posés sans numéro ; numérotés aussitôt si le réglage « Numéroter les fils automatiquement » est actif — comme l'outil Fil, ce réglage numérote aussi les autres fils sans numéro du projet, dans la même étape d'annulation. Les numéros de fil s'écartent des jonctions et extrémités (écran et papier). Les potentiels sont recalculés.
- **Renvois** : leur libellé est conservé, ils rejoignent donc les potentiels de même nom du projet (L1, 24V…).
- **Articles** : les références sont conservées (ou remplacées par la valeur de la variable).

## Créer une macro

1. Sélectionner le morceau de schéma sur le folio (symboles, fils, textes ; les bornes et câbles liés suivent automatiquement).
2. **Insertion › Créer une macro…** (`macro.create`), aussi dans la mini-barre de la sélection.
3. Renseigner le nom, la catégorie, la description, le point d'insertion (coin bas-gauche, haut-gauche ou centre) et la renumérotation des repères.
4. **Variables** : écrire `{{NOM}}` dans un texte, un repère, un attribut ou une référence d'article avant de créer la macro ; chaque jeton devient une variable dont on saisit la valeur par défaut. `macro.edit` modifie ensuite libellés et défauts.

La macro est enregistrée dans `%APPDATA%\LammeCAD\macros` (fichier `.vmacro`) ; le projet n'est pas modifié. `macro.import` et `macro.export` échangent des fichiers `.vmacro` ; un fichier importé est entièrement vérifié (taille, structure, références) et refusé avec un message s'il est invalide.

## Générer des folios depuis un tableau

**Insertion › Générer des folios depuis un tableau…** (`folio.generate.table`) crée des départs en série depuis un fichier Excel (.xlsx) ou CSV.

- Une ligne = une macro posée. La colonne **macro** donne le nom de la macro (bibliothèque ou macros de départ) ; sans cette colonne, le nom est demandé et vaut pour toutes les lignes.
- Les autres colonnes dont l'en-tête est le nom d'une variable de la macro la renseignent (`DEPART`, `PUISSANCE`, `SECTION`… ; accolades, casse et accents ignorés). Une cellule vide garde la valeur par défaut de la macro.
- Placement automatique, non configurable : les macros sont posées côte à côte dans la zone libre du folio (hors cadre et cartouche) ; un nouveau folio est créé quand la suivante ne tient plus. Le repérage suit les règles du projet.
- Un aperçu liste les folios et repères à créer et les erreurs ligne par ligne (macro inconnue, valeur refusée, macro trop grande, formule Excel refusée). Les lignes en erreur sont ignorées, les autres sont générées.
- Tout est une seule étape d'annulation. 500 lignes au plus par génération.

## Générer le projet depuis une description XML

**Insertion › Générer le projet depuis une description XML…** (`project.recipe.run`) crée folios et macros depuis un fichier XML modifiable (produit à la main ou par un autre outil). **Enregistrer un modèle de description XML…** (`project.recipe.template`) écrit un exemple commenté par sa structure.

- Racine `<lammecad-project version="1">` ; `<property name="name|client|job" value="…"/>` renseigne le dossier.
- `<group name="…">` regroupe des `<folio name="…" title="…">` (le groupe devient la section du dossier). Chaque `<macro name="…">` est posée côte à côte ; un folio de suite est créé si besoin. `<var name="…" value="…"/>` renseigne une variable.
- `<option-point name="…" macro="…"/>` dans une macro pose une sous-macro sur ce point d'option (la sous-macro doit porter le filtre du point).
- Attribut `option="…"` sur un groupe, un folio, une macro ou un point d'option : l'élément n'est généré que si l'option est cochée (projets « standard + options »).
- Aperçu avec les erreurs par ligne du fichier, puis une seule étape d'annulation. DTD et entités refusées, 500 folios et 2 000 macros au plus.

## Macros du projet

Une macro peut être **embarquée dans le fichier du projet** : elle voyage avec lui et reste identique sur un autre poste. Dans le panneau Macros, source **Projet** (en tête de liste) ; une macro du projet masque la macro de la bibliothèque ou de départ de même nom.

- `macro.create.project` crée une macro du projet depuis la sélection (mêmes champs que `macro.create`, rien n'est écrit dans la bibliothèque utilisateur).
- `macro.project.save` copie la macro choisie (bibliothèque ou départ) dans le projet.
- `macro.delete` retire une macro du projet.
- `macro.rename` et `macro.edit` renomment et modifient (catégorie, description, variables) une macro du projet **en place** : même entrée, pas de suppression puis recréation ; les occurrences posées suivent le nouveau nom et restent « à jour » (le nom, la catégorie et la description n'entrent pas dans l'empreinte de la macro).
- `macro.replace` (**Remplacer le contenu de la macro depuis la sélection**) remplace le contenu d'une macro du projet ou de la bibliothèque par la sélection du folio ; nom, catégorie, description et variables sont conservés.
- Création, ajout, remplacement, renommage et retrait sont des étapes d'annulation du projet. 32 macros au plus, 1 Mio chacune ; le fichier projet les revérifie à l'ouverture comme un fichier de macro importé et refuse un contenu invalide.

## Macros multi-folios

**Insertion › Créer une macro depuis des folios entiers…** (`macro.create.folios`) crée une macro depuis tout le contenu copiable (hors contenu généré) de plusieurs folios : saisir les numéros (`3-5` ou `2,4`), le nom, la destination (projet ou bibliothèque). Un folio sans contenu copiable est ignoré. Les équipements répartis sur plusieurs folios (bobine sur un folio, contacts sur un autre) restent **un seul équipement**. Le point d'insertion se règle sur le premier folio ; les autres folios gardent les mêmes coordonnées.

À l'insertion, la première page se pose sur le folio actif ; les suivantes sont **créées à la suite** (numéros décalés au minimum, même format et même pas de grille que le folio de pose, nom et titre repris de la macro). Renvois de folio, renvois croisés, repères et numéros de fils sont recalculés ; tout est **une seule étape d'annulation**. **Macro depuis une sélection par folio.** Quand seule une partie de chaque folio doit entrer dans la macro :

1. sur le premier folio, sélectionner les éléments puis **Insertion › Ajouter la sélection du folio à la macro en cours** (`macro.sources.add`) ; le premier folio ajouté est la **page 1** ;
2. passer au folio suivant, sélectionner, ajouter de nouveau (jusqu'à 32 folios). Ajouter une seconde fois le même folio **remplace** sa sélection sans changer sa place ; **Vider les sélections de la macro en cours** (`macro.sources.clear`) repart de zéro ;
3. **Insertion › Créer une macro depuis les sélections mémorisées…** (`macro.create.sources`) demande le nom, la catégorie, la description, le point d'insertion, le repérage et la destination (projet ou bibliothèque).

Les sélections mémorisées ne sont pas enregistrées : elles disparaissent à la fermeture du projet, et une fois la macro créée. Un refus (nom invalide, contenu généré, folio supprimé) les conserve.

**Fantôme de pose.** Pour une macro multi-folios, le fantôme montre la **page 1** et un libellé « +N folio(s) » près du curseur (les pages suivantes sont créées au clic). Le libellé n'a aucun effet sur la pose.

## Mettre à jour les occurrences

Une macro posée depuis l'interface (outil de pose, glisser-déposer, `macro.insert`) enregistre une **occurrence liée** : nom de la macro, empreinte de la version posée, folios, entités créées, décalage / rotation / miroir de la pose, valeurs des variables, repères des équipements, borniers et câbles. La génération de folios depuis un tableau et les macros posées par script sans lien (`link` faux) n'en enregistrent pas.

**Mettre à jour les occurrences de la macro** (`macro.occurrences.update`, macro choisie dans le panneau) remplace le contenu de chaque occurrence dont la version diffère par la version actuelle de la macro, rejouée avec les mêmes paramètres de pose, en **une seule étape d'annulation**. Conservés quand c'est possible :

- les **repères** des équipements, borniers et câbles (relus sur le dessin : un repère modifié à la main est conservé s'il est libre) ; l'article et les attributs des composants ;
- les **numéros de fils** de même tracé ;
- les **raccordements extérieurs** : les fils extérieurs qui touchaient une broche ou une extrémité de fil de l'occurrence restent raccordés si la nouvelle version a une broche ou une extrémité au même point ; sinon ils sont signalés comme perdus ;
- les cibles d'implantation (`LayoutItem`) des équipements retrouvés.

Les **voies d'E/S, bornes et âmes extérieures** qui visent le contenu d'une occurrence sont **reportées** sur les nouveaux symboles : correspondance par clé de macro (équipement de la macro, type de symbole, rang par page, Y, X), broche conservée si elle existe sur le nouveau symbole, fil d'âme retrouvé par son tracé ; le nombre de liaisons reportées figure au rapport. Une seule liaison sans correspondance suffit à refuser l'occurrence (rien n'est modifié).

Le **rapport** (panneau Résultats) donne, par occurrence, la mise à jour ou le motif du refus. Une occurrence reste intacte et figure au rapport quand : un de ses folios a été supprimé ; une voie d'E/S, une borne ou une âme extérieure liée à son contenu n'a **aucune correspondance** dans la nouvelle version ; un équipement est partagé avec du contenu extérieur ; la validation refuse le résultat. Une occurrence dont tout le contenu a été supprimé voit son lien retiré. Si la nouvelle version a moins de pages, les folios en trop restent, vides, et c'est signalé.

## Variantes, filtres et points d'option

- **Variantes, filtres et points d'option de la macro** (`macro.smart.edit`) : famille de variantes, filtres (séparés par « , ») et points d'option au format `nom@x,y:filtre` (positions en mm dans le repère de la macro, séparés par « ; »).
- **Filtrer les macros** (`macro.filter`) : seules les macros qui portent le filtre choisi restent dans l'espace Macros.
- **Changer de variante** (`macro.variant`) : sélectionnez un objet posé par une macro, puis choisissez une autre macro de la même famille. Pose, valeurs des variables et repères de même clé sont repris ; une seule étape d'annulation.
- **Poser une option de la macro** (`macro.option.fill`) : choisissez un point d'option de l'occurrence sélectionnée, puis une macro portant le filtre du point ; elle est posée sur ce point avec la même rotation et le même miroir.

## Libellés de broches par instance

Un symbole posé peut porter ses propres libellés de broches (contacts successifs 13-14, 23-24…). Dans l'**Inspecteur**, section **Connexions**, chaque broche a une ligne « Libellé broche X » modifiable : un libellé de 16 caractères au plus remplace celui de la définition pour cet exemplaire seulement (une étape d'annulation) ; le vider rétablit celui de la définition. Le libellé de l'instance apparaît aussi dans la ligne « Broche … » de l'inspecteur et dans les lignes d'anomalies du panneau Résultats (« broche non raccordée »…). La définition du symbole n'est jamais modifiée.

## Limites


- Le lien d'une occurrence est une entité du projet (`macroOccurrence`) : un projet qui en contient ne s'ouvre plus dans une version antérieure du logiciel (type d'entité inconnu). 4 000 occurrences au plus par projet.
- Une macro multi-folios posée par une version antérieure du logiciel se lit comme une macro à un folio (toutes les entités sur le folio de pose).
- Les équipements d'une occurrence sont retrouvés par leur repère dans la macro et leur position (rang géométrique) : une version qui réorganise profondément l'équipement peut en perdre le repère.
- Les automates et voies d'E/S ne sont pas emportés (leur nombre est signalé à la création).
- La vignette est recalculée à l'affichage (aucune image n'est stockée dans le fichier).
- Le libellé `{{@CABLE}}` est écrit à la pose : il ne suit pas une modification ultérieure du câble.

## Enregistrer et rejouer des commandes

Différent des macros de schéma ci-dessus : **Outils › Enregistrer des commandes** (`macro.record`) note les commandes que vous lancez (menus, raccourcis, boutons), avec leur paramètre simple (texte, oui/non, nombre) ; relancez-la pour arrêter et enregistrer la suite dans un fichier `.json`. Les clics de dessin ne sont pas enregistrés, et une commande lancée avec un formulaire rouvrira ce formulaire à la relecture.

**Outils › Rejouer des commandes enregistrées** (`macro.run`) rejoue la suite de la session ou un fichier. Un fichier est vérifié (format, taille, commandes connues de cette version) et la liste des commandes est montrée avant toute exécution. Chaque commande garde sa propre étape d'annulation ; la relecture s'arrête à la première commande impossible dans l'état du projet. Par sécurité, un texte (chemin de fichier…) ou un oui/non lu dans un fichier n'est jamais transmis : la commande vous redemande ; seuls les nombres sont repris. Une commande en erreur arrête aussi la relecture.
