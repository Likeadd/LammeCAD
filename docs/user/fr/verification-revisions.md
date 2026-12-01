# Vérification et révisions

## Vérification

- **Vérifier le projet** (`check.project`, fait) : agrège les contrôles du projet dans un panneau.
- **Réglages de vérification** (`check.settings`, fait) : gravité et activation de chaque règle. Chaque changement forme une étape d'annulation.
- **Détecter les repères en double** (`check.duplicate.tags`, fait).
- **Exporter le rapport de vérification** (`check.export`, fait) : Excel, CSV, PDF et JSON (`lammecad-check/1`). Un rapport périmé est recalculé avant export.

## Révisions

Une révision est un instantané nommé du projet.

- **Créer une révision** (`project.revision.create`, fait).
- **Liste des révisions** (`project.revision.list`, fait).
- **Comparer des révisions** (`project.revision.compare`, fait) : format `lammecad-diff/1`.
- **Restaurer une révision** (`project.revision.restore`, fait) : restauration en une étape d'annulation.
- **Supprimer une révision** (`project.revision.delete`, fait).

## Extensions

- **Gérer les extensions** (`env.plugins.manage`, partiel) : extensions déclaratives (`lammecad-plugin/1`, `lammecad-rules/1`). Une extension est approuvée par empreinte ; une extension modifiée est désactivée.
- **Aucun code d'extension n'est chargé.** Voir [Limites connues](limites.md).

## Limites

- **Réparer le projet** (`project.repair`) n'est pas disponible.
- Fusion de révisions, ignorer un constat et comparaison graphique superposée non disponibles.
- L'historique d'annulation n'est pas persistant : après réouverture, seule la révision permet de revenir en arrière.
