# Automatismes de dessin

LammeCAD lit les références de votre base d'articles et s'en sert pour dessiner, dimensionner et contrôler. Les choix proposés sont une **aide** : ils sont à valider par un électricien ou un bureau d'études avant tout usage réel.

## Un départ-moteur en trois saisies

Menu **Insertion**, **Départ-moteur assisté…** (`auto.motor.feeder`) :

1. Donnez le nom du moteur, sa puissance et son démarrage : direct, deux sens, étoile-triangle, démarreur progressif ou variateur.
2. LammeCAD montre le courant, le disjoncteur moteur, le contacteur ou le variateur, et la section du câble.
3. Validez, puis cliquez sur le folio : la puissance et la commande sont dessinées avec leurs références.

Si vous connaissez le courant inscrit sur la plaque du moteur, saisissez-le : il remplace la valeur indicative du tableau. Sans fabricant préféré, LammeCAD préfère un départ complet d'une seule marque.

## Tout le schéma depuis une liste

Menu **Insertion**, **Schéma depuis la liste des récepteurs…** (`auto.installation`). Ajoutez vos récepteurs un par un, ou lisez un tableau Excel ou CSV dont les colonnes sont, dans l'ordre : nom, puissance, démarrage ou usage, courant, longueur du câble en mètres. Les deux dernières sont facultatives. Le matériel se choisit pendant la saisie. **Dessiner le schéma** crée un folio par moteur, avec l'alimentation 24 V et l'arrêt d'urgence si vous les gardez cochés. Une seule annulation retire tout.

L'arrêt d'urgence dessiné coupe l'alimentation des commandes. Il ne remplace pas une étude de sécurité de la machine. Un variateur est coupé par son contacteur de ligne ; son ordre de marche, ses réglages et son entrée de sécurité restent à compléter d'après sa notice.

### Éclairage, prises et chauffage

La colonne **Démarrage ou usage** accepte aussi éclairage, prises de courant, chauffage et prise triphasée. LammeCAD choisit alors une protection de 30 mA : un disjoncteur différentiel, sinon un interrupteur différentiel suivi d'un disjoncteur. Les circuits sont dessinés côte à côte, avec bornes, câble et conducteur de protection, et répartis sur les trois phases. Une puissance trop forte pour un seul circuit est signalée : partagez-la en plusieurs lignes.

### Longueur du câble et chute de tension

Saisissez la longueur du câble, dans le départ-moteur assisté comme dans la liste : LammeCAD calcule la chute de tension et augmente la section si elle dépasse 5 %, ou 3 % pour l'éclairage. La longueur est inscrite sur le câble dessiné. Sans longueur, la section est calculée pour le courant seul, et la fenêtre le rappelle.

## Les propositions

Menu **Vérification**, **Propositions sur le schéma…** (`auto.proposals`). La fenêtre reste ouverte pendant que vous dessinez et signale :

- un disjoncteur moteur dont la plage ne contient pas le courant du moteur ;
- un contacteur trop petit, ou une bobine alimentée sous une autre tension que la sienne ;
- un câble moteur plus petit que la section calculée, ou trop long pour sa section si sa longueur est saisie ;
- un appareil sans référence, une bobine sans contact, un moteur sans puissance.

**Voir** montre l'appareil sur son folio. Le bouton de droite corrige, ou ouvre la fenêtre qui permet de le faire. **Tout appliquer** corrige en une seule étape d'annulation.

## Ce que chaque référence apporte

Dès que vous choisissez une référence, son calibre, sa plage de réglage, sa tension de bobine et ses contacts sont reportés sur l'appareil. Une valeur que vous avez saisie vous-même n'est jamais remplacée. Pour un projet plus ancien : menu **Composants**, **Reporter les données des références** (`auto.reference.sync`).

Pour finir un contacteur ou un relais, sélectionnez sa bobine puis **Poser les contacts restants de l'appareil** (`auto.device.complete`) : chaque clic pose le contact suivant, et l'outil s'arrête quand la référence n'en a plus.

**Insérer par article** (`article.insert`) fonctionne aussi avec une référence importée sans dessin : le symbole vient de sa catégorie et de ses pôles.

## Limites

- Les courants viennent d'un tableau indicatif (IEC 60947-4-1 annexe G, 4 pôles, 50 Hz) : la plaque du moteur prime.
- Les calibres et sections des circuits d'éclairage, de prises et de chauffage sont les valeurs usuelles de la NF C 15-100, pour cos φ = 1. Le nombre de points par circuit n'est pas vérifié.
- La chute de tension est calculée du tableau au récepteur, câble en cuivre, avec cos φ = 0,85 pour un moteur et 1 pour un circuit. La chute en amont du tableau et la chute au démarrage d'un moteur ne sont pas comptées.
- Les limites de 5 % et 3 % sont celles d'une installation alimentée par le réseau public.
- La coordination et le pouvoir de coupure ne sont pas vérifiés.
- La commande des départs dessinés est en 24 V continu.
- Une donnée absente de la fiche d'un article reste absente : elle n'est jamais devinée.
