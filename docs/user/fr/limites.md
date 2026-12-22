# Limites connues

## Normes et calculs

- **Aucun calcul n'est conforme à une norme.** Les tables sont saisies de mémoire et marquées « À VALIDER par un électricien ou un bureau d'études ». Les cas de test sont des calculs manuels non vérifiés contre une publication.
- Facteur de simultanéité cmax 1,10 par défaut (à valider).
- Les données de réseau (puissance de court-circuit) ne sont pas enregistrées dans le projet.
- Les symboles et la table de repérage ANSI n'ont pas été relus par un électricien.
- Le contrôle d'implantation est géométrique, sur seuils saisis, sans valeur normative.

## Fonctions non disponibles

- Distances d'isolement ; bus électrique (le bus est un tracé graphique).
- Travail simultané à plusieurs dans un même projet, armoire en 3D, liaison ERP ou PDM.
- Import PDF et formats de dessin binaires propriétaires.

## Partiel et non vérifié à l'écran

- Les fenêtres WPF (tableaux, assistant d'E/S, rapports, implantation) ont été testées par logique, mais non vérifiées à l'écran.
- Thèmes : le rendu du chrome WPF et le lecteur d'écran (Narrateur) n'ont pas été vérifiés.
- L'impression n'a pas été vérifiée sur une imprimante réelle.
- Le dessin est calculé par le processeur (Skia). La carte graphique peut prendre le relais, en essai : Paramètres › Dessin › Affichage par la carte graphique. Le réglage se coupe tout seul sur un bureau à distance, une machine virtuelle ou une carte inadaptée.

## Langues

- Interface en français et en anglais. Les messages de calcul, d'exceptions et d'exports restent en français.
- La traduction anglaise n'a pas été relue par un relecteur natif.
- La documentation existe en français, en anglais, en allemand et en espagnol (`docs/user/en`, `docs/user/de`, `docs/user/es`).
- L'interface en allemand et en espagnol n'est pas disponible.
- Le changement de langue prend effet au redémarrage.
- Les boîtes de message et les menus des panneaux suivent la langue choisie. Les fenêtres fournies par Windows (ouvrir, enregistrer, imprimer, choisir un dossier) restent dans la langue de Windows.

## Extensions

- Les extensions déclaratives ne chargent aucun code. Les extensions de code ne sont pas prévues avant une version stable (voir la décision ADR-0014).
