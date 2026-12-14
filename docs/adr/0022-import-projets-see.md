# ADR-0022 — Import des projets `.seexpprj` de l'utilisateur

**Statut** : accepté (autorisation écrite de l'utilisateur, 2026-12-11) · **Date** : 2026-12-11 · Complète la décision 10 d'ADR-0021, qui exigeait un nouvel ADR pour toute lecture future. `.seeprj` et `.sep` restent non lus.

## Décisions
1. **Périmètre** : lecture seule des projets `.seexpprj` appartenant à l'utilisateur, pour créer un **nouveau** projet LammeCAD. Données reprises : folios, repères, points de raccordement, fils, renvois, bornes, câbles, voies d'automate, références de matériel, textes, traits libres, révisions.
2. **Jamais repris** : dessins des symboles et des cartouches de SEE (leur contenu graphique n'est pas lu), images, listes générées, pages internes. Seul l'encombrement d'un symbole est lu. Aucun fichier de projet réel n'entre dans le dépôt : les tests utilisent une base inventée.
3. **Symboles** : symbole du catalogue LammeCAD quand toutes ses broches coïncident avec celles d'origine (rotation et miroir essayés) ; sinon symbole simplifié tracé par LammeCAD, incorporé au projet (clés `user.import.*`).
4. **Exactitude électrique d'abord** : chaque liaison d'origine est recalculée par le moteur de potentiels ; liaison manquante, potentiels réunis et broche câblée non placée figurent dans les pertes, à reconnaître avant la création. Rien n'est corrigé en silence.
5. **Sécurité** : copie privée, base ouverte en lecture seule et `immutable`, contrôle d'intégrité, tables exigées (jamais des vues), lignes et textes bornés, valeurs de type inattendu remplacées par du vide. Projet ouvert dans SEE (journal non vide) : refusé.
6. **Version** : structure relevée sur la seule version 5250000. Une autre version est lue avec un avertissement.

## À VALIDER par un électricien/BE
Nature des signaux (puissance, neutre, terre, commande, réseau) et nature des équipements d'après la classe du matériel : déduites d'un seul projet. Hauteur des textes : estimée.

## Conséquences
L'implantation d'armoire (armoire, rails, appareils implantés) n'est pas reprise. Le format n'est pas documenté publiquement : une évolution de SEE peut rendre un projet illisible, il est alors refusé avec un message.

## Avenant du 2026-12-13 (demande de l'utilisateur)
- **Images posées sur les folios** (objets graphiques de type 16) : désormais lues. Ce sont des images de l'utilisateur (photo, plan de son armoire), pas des éléments de SEE. Octets relus par `ImageFormats` (PNG ou JPEG, 2 Mio, 8192 px), au plus 8 images différentes par projet, une image par contenu. Cadre converti en mm ; sur un folio d'implantation, par le plan (`SEE_PLAN`). Image dessinée sans déformation, centrée dans son cadre. Structure relevée sur un seul projet : **À VALIDER** sur d'autres.
- **Folio d'implantation** : sans appareil ni rail, repris tel quel (textes, traits, images) et signalé « converti ». Avec appareils ou rails, la perte reste signalée ; aucune structure de SEE n'est devinée sans projet d'exemple.
- Les dessins des symboles et des cartouches de SEE restent **jamais lus** (décision 2 inchangée pour eux).
