# Bornes, câbles et automates

## Borniers

- **Générer une réglette de bornes** (`terminal.strip.generate`, partiel).
- **Ajouter une borne** (`terminal.add`, partiel) et **Numérotation automatique des bornes** (`terminal.number.auto`, partiel).
- Les bornes sont numérotées par niveau ; la liaison borne vers symbole est limitée au niveau 1.
- Non disponibles : ponts entre bornes (`terminal.bridge.add`), cavaliers (`terminal.jumper.add`), réordonnancement (`terminal.reorder`), vue schéma des bornes (`terminal.diagram.view`), connecteurs (`connector.create`, `connector.pin.assign`).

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
- Non disponibles : affectation d'une entrée/sortie (`plc.io.assign`), ajout de module (`plc.module.add`), liste des E/S (`plc.io.list.report`), vérification (`plc.io.check`), références croisées (`plc.io.cross.reference`), liaison de symbole (`plc.symbol.link`), liaison de programme (`plc.program.link`).

## Accessoires, construction des câbles et tensions

- **Accessoires de bornier** (`terminal.accessories`) : butées d'arrêt, flasques ou repères ajoutés une fois par bornier garni dans la nomenclature (ex. `2*BUTEE; 1*FLASQUE`). Sans bornier choisi dans l'explorateur, la valeur saisie sert de défaut au projet ; « - » sur un bornier : aucun accessoire.
- **Construction du câble** : dans les propriétés du câble, standard, blindé, paires torsadées ou paires torsadées blindé. Elle figure dans les listes de câbles.
- **Tension du potentiel** (`wire.class.voltage`) : donne une tension nommée (ex. +24VDC) au potentiel des fils sélectionnés ; le potentiel doit porter un nom. La tension suit le nom du potentiel et apparaît dans la liste des fils et des signaux. La vérification du projet signale deux tensions différentes réunies sur un même potentiel.
