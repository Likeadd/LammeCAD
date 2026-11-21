# Rapports et catalogue d'articles

## Rapports

- **Nomenclature** (`report.bom`, partiel) : regroupement, totaux, comparaison avant/après (`report.bom.compare`). Un prix inconnu reste vide.
- **Modèles de rapport** (`report.run`, partiel) : 11 modèles, dont câbles, bornes, E/S, fils et folios.
- **Définitions de rapport** (`report.definition.load`, partiel) : format `voltcad-report/1`. La création graphique de définitions n'est pas disponible.
- **Insérer un rapport en folios** (`report.insert`, partiel) : un avertissement signale que le texte ajouté à la main sur un folio généré est supprimé à la régénération.
- **Exporter** (`report.export`) : Excel (`.xlsx`, fait) et CSV (fait). Les cellules sont protégées contre l'injection de formules.

## Explorateur de données

- **Explorateur de données** (`window.data.explorer`, fait) : listes, recherche, tri, double-clic pour ouvrir, modification en masse avec aperçu.
- **Aller à un élément** (`window.goto`, Ctrl+G, fait) : par numéro de folio ou par élément.
- **Aller à l'élément lié** (`window.goto.related`, Ctrl+Maj+G) : depuis un symbole, une borne, un bornier, un câble ou un élément d'implantation, ouvre l'autre vue du même objet (schéma, bornier, implantation) ; choix dans une liste s'il y en a plusieurs.

## Catalogue d'articles

- Le catalogue est un fichier `.vlib`. Il contient 342 articles **fictifs** (préfixe `DEMO-`) fournis à titre d'exemple. Ils ne sont pas des références réelles de fabricant.
- **Mettre à jour la bibliothèque** (`library.update`, partiel) : met à jour les références du projet depuis le catalogue, après aperçu ; un plan périmé est refusé. La bibliothèque de symboles n'est pas concernée.
- Les écritures du catalogue ne passent pas par l'historique d'annulation du projet.

## Limites

- Création d'un rapport personnalisé (`report.custom.create`) non disponible.
- Édition visuelle des colonnes de la nomenclature non disponible.
- Une carte d'E/S ne peut pas porter d'article.
- Les fenêtres des rapports n'ont pas été vérifiées à l'écran.
