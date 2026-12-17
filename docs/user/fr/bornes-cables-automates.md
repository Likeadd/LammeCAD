# Bornes, câbles et automates

## Borniers

- **Générer une réglette de bornes** (`terminal.strip.generate`, partiel).
- **Vue schéma des bornes** (`terminal.diagram.view`, clic droit sur un bornier dans l'explorateur) : affiche le folio dessiné du bornier (bornes, ponts, fils et câbles de chaque côté). S'il manque ou n'est plus à jour, il est d'abord créé ou mis à jour (une étape d'annulation) ; sinon rien n'est écrit.
- **Ajouter une borne** (`terminal.add`, partiel) et **Numérotation automatique des bornes** (`terminal.number.auto`, partiel).
- Les bornes sont numérotées par niveau ; la liaison borne vers symbole est limitée au niveau 1.
- **Ponts sur plusieurs rangs** (`terminal.bridge.add`) : jusqu'à 4 rangs à gauche et 4 à droite par borne (`terminal.capacity`, qui règle aussi le nombre de fils au plus par côté, signalé par `terminal.check`). Deux ponts peuvent se chevaucher s'ils sont sur des emplacements différents.
- **Convertir les cavaliers en ponts mécaniques** (`terminal.jumper.convert`) : chaque cavalier prend le premier emplacement libre ; ceux qui ne peuvent pas l'être sont expliqués dans le journal.
- **Numérotation des étages** (`terminal.levels.naming`) : premier nom d'étage (1, A, a…) et enchaînement (par borne, à la suite, étage par étage). **Renuméroter à partir d'ici** (`terminal.renumber.from`) : numéros verrouillés à partir de la borne choisie ; un numéro en double est refusé.
- **Méthodes de bornier** (`terminal.method.edit`) : réglages par racine de repère (X, XP…) appliqués à la création du bornier et aux bornes ajoutées ; **Mettre à jour selon la méthode** (`terminal.method.update`) les réapplique.
- **Configurations de génération** (`terminal.genconfig`) : formats de folio nommés, l'un par défaut pour la génération des folios de bornier.
- **Poser une borne du bornier** (`terminal.place`) : choisit une borne non encore dessinée et la pose d'un clic, déjà reliée.
- Non disponibles : connecteurs (`connector.create`, `connector.pin.assign`).

## Câbles

- **Créer un câble** (commande `cable.new`, partiel).
- **Affecter un fil à un câble** (commande `cable.assign-cores`, partiel). Les extrémités d'une âme ne se raccordent pas encore à des bornes par commande.
- La vérification des câbles (âmes, couleurs IEC) est **À VALIDER**.
- **Propriétés du câble** (`cable.properties`) : repère unique, référence, type, nombre d'âmes (au moins les âmes affectées), section, âme de protection, longueur, origine et destination (repère d'un bornier, composant ou automate) ; les anomalies du câble sont affichées après validation.
- Non disponible : liste des câbles dédiée (`cable.list.report`, voir [Rapports](rapports-catalogue.md)).

## Automates

- **Assistant d'entrées/sorties** (`plc.io.wizard`, partiel).
- **Adressage automatique** (`plc.address.auto`, partiel). Les formats d'adressage sont configurables. Le format « Position » écrit les adresses station : rack : carte : voie (champs `{R}`, `{M}` et `{C}`). Sur une carte mixte, les voies sont numérotées à la suite (8 entrées puis 8 sorties : la première sortie est la voie 8), pour que deux voies n'aient jamais la même adresse.
- **Repérer les câbles origine/destination** (`cable.tag.ends`) : le câble sélectionné, ou tous les câbles, prend le repère « origine/destination » d'après les repères de ses extrémités (ex. ARMOIRE/POMPE) ; un repère déjà pris reçoit « -2 ». Annulable en une fois.
- **Contrôles avant livraison** (`check.project`) : la vérification du projet signale, en information, les câbles sans longueur et les voies d'automate affectées sans commentaire.
- **Importer des entrées/sorties** (`plc.io.import`, partiel) : colonnes Adresse, Signal (mnémonique), Commentaire, Type (DI, DO, AI, AO) et Automate (facultative). Les voies sont celles des cartes déjà créées : une adresse inconnue est refusée. Les conflits (type différent, adresse en double, valeur remplacée, signal déjà porté par une autre voie) sont écrits dans le journal ; une seule étape d'annulation.
- **Configurateur d'automate** (`plc.configure`, `plc.configure.new`) : repère, référence de l'UC, cartes saisies par leur référence (désignation et voies complétées depuis la base d'articles ou les cartes déjà utilisées, sinon voies à saisir : `DI16`, `DO8`, `DI8 DO8`, `AI4`), puis mnémonique et commentaire de chaque voie (collage possible d'une colonne Excel). « Appliquer » crée ou met à jour l'automate, ses cartes, les adresses, un folio de configuration (châssis et tableau des cartes) et un folio par carte (16 voies par folio) en une seule étape d'annulation. Chaque voie nommée reçoit un symbole de voie sur lequel on raccorde capteurs et actionneurs ; les voies sans mnémonique sont dessinées « réserve ». Le câblage ajouté sur ces folios est conservé à chaque mise à jour (`plc.folios.cards`). Les symboles de voie sont des symboles du projet : vérifiés, recherchables et déplaçables (leur position est gardée). Une voie sans mnémonique n'est pas signalée comme anomalie. Supprimer l'automate retire aussi ses folios dessinés et ses symboles de voie ; une liste d'E/S en folios déjà générée (`plc.io.generate`) est remise à jour avec lui.
- La bibliothèque contient 40 modèles d'automate génériques (`assets/plc`). Aucune donnée de constructeur n'est incluse.
- **Châssis d'extension** : dans le configurateur, la colonne « Châssis » place une carte sur le châssis principal (0) ou un châssis d'extension (1, 2…) ; l'emplacement s'écrit alors « 1.3 ». Deux cartes ne peuvent pas occuper le même emplacement du même châssis.
- **Bornes communes** : chaque folio de carte dessine, après les voies, les bornes communes : « M » pour les entrées TOR, « L+ » et « M » pour l'alimentation des sorties TOR, « M ana » pour les voies analogiques. Ce repérage est générique (IEC 61131-2) : vérifiez le brochage réel dans la notice de la carte.
- **Nomenclature** : la référence de chaque carte saisie dans le configurateur entre dans la nomenclature (repère « automate:carte »).
- **Lier le symbole à une entrée/sortie** (`plc.symbol.link`) : sélectionnez un symbole du schéma, choisissez la voie dans la liste ; mêmes contrôles que `plc.io.assign`.
- **Références croisées des entrées/sorties** (`plc.io.cross.reference`) : pour chaque voie, l'adresse, le mnémonique, l'emplacement du symbole de voie et tous les emplois de l'appareil raccordé (bobine, contacts) avec leur folio.colonne ; journal, et export Excel/CSV quand un fichier est donné.
- **Lier un programme d'automate** (`plc.program.link`) : choisissez la table des mnémoniques exportée par votre logiciel de programmation (CSV ou Excel, colonnes Nom, Adresse, Commentaire). Les adresses « %IX0.0 », « %I0.0 », « I0.0 » et « E0.0 » sont reconnues comme la même voie ; mémentos, temporisations et blocs sont ignorés. Les écarts (adresse absente du projet ou du programme, mnémonique ou commentaire différent) sont écrits dans le journal, puis le logiciel propose de reprendre les noms du programme. Le chemin du fichier est mémorisé sur l'automate : relancer la commande refait la comparaison. Une seule étape d'annulation.

## Accessoires, construction des câbles et tensions

- **Accessoires de bornier** (`terminal.accessories`) : butées d'arrêt, flasques ou repères ajoutés une fois par bornier garni dans la nomenclature (ex. `2*BUTEE; 1*FLASQUE`). Sans bornier choisi dans l'explorateur, la valeur saisie sert de défaut au projet ; « - » sur un bornier : aucun accessoire.
- **Construction du câble** : dans les propriétés du câble, standard, blindé, paires torsadées ou paires torsadées blindé. Elle figure dans les listes de câbles.
- **Tension du potentiel** (`wire.class.voltage`) : donne une tension nommée (ex. +24VDC) au potentiel des fils sélectionnés ; le potentiel doit porter un nom. La tension suit le nom du potentiel et apparaît dans la liste des fils et des signaux. La vérification du projet signale deux tensions différentes réunies sur un même potentiel.
