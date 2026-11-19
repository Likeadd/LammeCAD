# Tableaux, circuits et calculs

**Avertissement permanent** : « Calculs d'aide à la conception, à valider par une personne compétente ». Aucun calcul n'est conforme à une norme. Les tables sont saisies sans vérification contre une publication et sont **À VALIDER**. Tout écran et tout export affichant un résultat porte ce bandeau.

## Tableaux et circuits

- **Fenêtre tableaux et circuits** (`power.boards`, partiel) : grille, bilan par tableau, anomalies, calcul par circuit.
- **Nouveau tableau** (`power.board.new`), **Modifier le tableau** (`power.board.edit`), **Supprimer le tableau** (`power.board.delete`, supprime aussi ses circuits et ses pages d'unifilaire) : fait.
- **Nouveau circuit** (`power.circuit.new`), **Modifier** (`power.circuit.edit`), **Supprimer** (`power.circuit.delete`) : fait.
- Chaque création, modification ou suppression forme une étape d'annulation.

## Équilibrage des phases

- **Équilibrer les phases** (`power.balance`, fait) : aperçu puis application en une étape d'annulation.

## Calculs

- **Données de réseau** (`power.network.settings`, partiel) : données de réseau, dont la puissance de court-circuit. Ces données ne sont **pas enregistrées dans le projet** (session seulement). Sans saisie, Icc, choix du dispositif, contrainte thermique et régime TN/IT/TT sont « non évaluables ».
- **Calculer les circuits** (`power.calc`, partiel) : section, chute de tension, Icc, contrainte thermique, protection contre les défauts, choix du disjoncteur, sélectivité. Chaque résultat indique sa valeur, son verdict, ses raisons et ses hypothèses, y compris les valeurs par défaut (facteur cmax 1,10, à valider).
- La contrainte thermique utilise 0,1 s forfaitaire pour un disjoncteur ; elle n'est pas évaluable pour un fusible.

## Unifilaire

- **Générer l'unifilaire du tableau** (`sld.generate`, fait) : génération idempotente ; les folios saisis par l'utilisateur ne sont jamais modifiés.
- **Synoptique multi-tableaux** (`sld.synoptic.generate`) : non disponible.

## Export

- **Exporter le bilan et la note de calcul** (`power.export`, fait) : Excel et PDF, avec le bandeau.
