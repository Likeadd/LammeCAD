# Limites connues

## Normes et calculs

- **Aucun calcul n'est conforme à une norme.** Les tables sont saisies de mémoire et marquées « À VALIDER par un électricien ou un bureau d'études ». Les cas de test sont des calculs manuels non vérifiés contre une publication.
- Facteur de simultanéité cmax 1,10 par défaut (à valider).
- Les données de réseau (puissance de court-circuit) ne sont pas enregistrées dans le projet.
- Les symboles et la table de repérage ANSI n'ont pas été relus par un électricien.
- Le contrôle d'implantation est géométrique, sur seuils saisis, sans valeur normative.

## Fonctions non disponibles

- Fermeture de projet, enregistrement automatique, sauvegarde et restauration de secours, propriétés du projet.
- Couper, copier, coller, dupliquer, rechercher et remplacer, renommer, inverser la sélection.
- Bascule de la grille et de l'accrochage, panneau des calques, mosaïque et cascade des fenêtres, palette de commandes.
- Bus, coupure de fil, suivi de fil, couleurs de fil, longueur des fils.
- Éditeur de symboles, remplacement de symbole, blocs.
- Macros : pas de macro sur plusieurs folios (puissance et commande doivent être sur le même folio), pas de macro stockée dans le projet, pas de mise à jour des occurrences déjà posées, pas d'enregistrement de commandes (`macro.record`) ; les automates et voies d'E/S ne sont pas emportés (voir [Macros](macros.md)).
- Connecteurs, ponts, cavaliers, vue schéma des bornes.
- Création de rapport personnalisé, synoptique multi-tableaux.
- Zones, disposition automatique, distances d'isolement.
- Unités, norme de dessin, chemins et réglages généraux (paramètres).
- Mise à jour, aide recherche, didacticiel, nouveautés.
- Réparation de projet.
- Import DXF, PDF ou image ; formats propriétaires.

## Partiel et non vérifié à l'écran

- Les fenêtres WPF (tableaux, assistant d'E/S, rapports, implantation) ont été testées par logique, mais non vérifiées à l'écran.
- Thèmes : le rendu du chrome WPF et le lecteur d'écran (Narrateur) n'ont pas été vérifiés.
- L'impression n'a pas été vérifiée sur une imprimante réelle.
- Le rendu est logiciel ; le rendu GPU n'est pas disponible.

## Langues

- Interface en français et en anglais. Les messages de calcul, d'exceptions et d'exports restent en français.
- La traduction anglaise n'a pas été relue par un relecteur natif.
- La documentation existe en français, en anglais, en allemand et en espagnol (`docs/user/en`, `docs/user/de`, `docs/user/es`).
- L'interface en allemand et en espagnol n'est pas disponible.
- Le changement de langue prend effet au redémarrage.

## Extensions

- Les extensions déclaratives ne chargent aucun code. Les extensions de code ne sont pas prévues avant une version stable (voir la décision ADR-0014).
