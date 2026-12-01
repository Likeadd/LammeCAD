# Modèle ETIM (classes)

LammeCAD **ne livre aucune donnée ETIM** : les classes et leurs libellés sont distribués par ETIM International sous inscription. Pour afficher le libellé de la classe ETIM des articles et filtrer par classe, importez le fichier que vous avez téléchargé vous-même.

## Importer le modèle

Catalogue d'articles → **Importer un modèle ETIM…** (`catalog.import.etim`), puis choisissez l'export **CSV** du modèle.

- Format pris en charge : CSV (séparateur `;`, tabulation ou `,` détecté sur l'en-tête, UTF-8, guillemets admis). Le format XML du modèle n'est pas lu.
- Colonnes : l'en-tête est lu ; la colonne du **code de classe** (`EC` + 6 chiffres) et celle du **libellé** sont reconnues par leur nom. Sans en-tête, une première ligne commençant par un code de classe est lue comme « code ; libellé ». Si les colonnes ne sont pas reconnues, l'import est refusé et l'en-tête lu est affiché dans le message.
- Le fichier est traité comme non fiable : taille et longueur de ligne bornées, aucune entité externe. Une ligne invalide (code mal formé, libellé vide, doublon au libellé différent) est **ignorée et listée** dans le journal avec son numéro ; les autres lignes sont importées.
- Un nouvel import **remplace** le modèle précédent (confirmation demandée). Le modèle est enregistré dans la base d'articles (`.vlib`) ; il n'est jamais écrit dans les projets `.vcad`.

## Utilisation

- La colonne **Classe ETIM** du catalogue affiche « code — libellé » ; si le modèle ne connaît pas la classe, le code seul.
- Le filtre **Classe ETIM** liste les classes présentes dans les articles.
- Sans modèle importé, un message l'indique en haut du catalogue : les classes lues dans les catalogues BMEcat (voir [Rapports et catalogue d'articles](rapports-catalogue.md)) restent affichées, sans libellé.

Le modèle ne détermine pas la famille des articles : celle-ci vient de la table `etim-classes-familles.json` (à valider).
