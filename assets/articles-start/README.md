# Base d'articles de départ

Articles réels (fabricant, référence, désignation) extraits de la nomenclature matériel fournie par l'utilisateur : 41 références dédoublonnées (clé = référence pliée).
Aucun repère, folio, quantité ni nom de projet/client n'est conservé. Format `lammecad-articles/1`, une seule devise vide (aucun prix).

- Champ libre `Source` = « nomenclature utilisateur » ; `Statut` = « À VALIDER ».
- Le fabricant n'est renseigné que s'il figure sur la ligne d'origine (ou sur une autre ligne de la même référence) ; sinon il reste vide.
- La famille et les caractéristiques (`In`, `Pôles`, `Contacts`, `Tension bobine`…) sont **déduites de la désignation** : À VALIDER par un électricien/BE avant usage réel.
- Aucune référence ni caractéristique n'est inventée : un champ absent du texte d'origine est vide.

## `fabricants-sites-officiels.json` (149 références)

Ajouts lus dans un navigateur (pages construites par JavaScript) : Siemens (sieportal.siemens.com : disjoncteurs moteur SIRIUS 3RV2,
contacteurs 3RT2 bobines 230 V AC et 24 V DC, disjoncteurs modulaires 5SL6 courbes B et C, 1P/2P/3P) et ABB (new.abb.com : disjoncteurs System pro M compact S201,
S203, S204 courbe C — référence = code de commande ABB, type commercial dans « Type »). Caractéristiques Siemens extraites du texte de description
de la page ; ABB : seuls le type et la gamme affichés par la page sont repris.

Références courantes relevées le 2026-11-29 sur les pages produit officielles : Schneider Electric (se.com : TeSys GV2ME, contacteurs LC1D bobines 230 V AC et 24 V DC,
blocs LADN, relais LRD, Acti9 iC60N, Acti9 iDT40T 1P+N courbe C (relevé le 2026-12-06), Harmony XB5, variateurs Altivar ATV320 et ATV630, automates Modicon M221 et M340/X80) et Legrand (legrand.fr : DNX³, DX³ 6000 4P, interrupteurs différentiels DX³-ID).

- Seules les valeurs affichées par la page sont reprises (désignation, plage de réglage, pôles, calibre, courbe, bobine, contacts…) ; aucune n'est déduite ni complétée.
- `datasheetUrl` et le champ `Source` donnent l'adresse de la page lue ; `Statut` = « À VALIDER » (catalogues susceptibles d'évoluer, à vérifier avant commande).
- Legrand : désignations relevées sur les pages de catégorie du catalogue en ligne (pas sur chaque fiche produit).
- Une référence déjà présente dans la nomenclature utilisateur n'est pas dupliquée (XB5AS8442).
- Aucun prix, aucune dimension : à compléter depuis la fiche du fabricant (champs Largeur/Hauteur/Profondeur de la fiche article pour l'implantation).

Une base déjà construite reçoit les références manquantes par **Charger la base d'articles de départ** (`catalog.starter`), sans modification des articles existants.

Ce dossier est distinct de `assets/articles` (base de démonstration fictive) ; il est chargé au premier démarrage dans `articles.vlib`.
