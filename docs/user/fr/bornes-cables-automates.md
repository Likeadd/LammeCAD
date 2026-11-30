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
- **Adressage automatique** (`plc.address.auto`, partiel). Les formats d'adressage sont configurables.
- **Importer des entrées/sorties** (`plc.io.import`, partiel) : colonnes Adresse, Signal (mnémonique), Commentaire, Type (DI, DO, AI, AO) et Automate (facultative). Les voies sont celles des cartes déjà créées : une adresse inconnue est refusée. Les conflits (type différent, adresse en double, valeur remplacée, signal déjà porté par une autre voie) sont écrits dans le journal ; une seule étape d'annulation.
- La bibliothèque contient 40 modèles d'automate génériques (`assets/plc`). Aucune donnée de constructeur n'est incluse.
- Non disponibles : affectation d'une entrée/sortie (`plc.io.assign`), ajout de module (`plc.module.add`), liste des E/S (`plc.io.list.report`), vérification (`plc.io.check`), références croisées (`plc.io.cross.reference`), liaison de symbole (`plc.symbol.link`), liaison de programme (`plc.program.link`).
