# ADR-0025 — Automatismes guidés par la référence

**Statut** : accepté · **Date** : 2026-12-23 · Demande de l'utilisateur. Complète ADR-0007 (catalogue) et ADR-0008 (calculs).

## Contexte
Les règles et les renvois lisaient déjà un calibre (`rating`) et des contacts (`contacts`) sur les équipements, mais choisir une référence ne les écrivait jamais. Un catalogue importé n'a souvent ni canal ni symbole : ses articles n'étaient pas insérables.

## Décision
1. **Lire, ne jamais deviner.** `ReferenceProfiles` lit la fiche ; une donnée absente ou ambiguë reste nulle. Le calibre AC-1 d'un contacteur n'est pas pris pour un courant moteur. La capacité en contacts d'un contacteur n'est donnée que si pôles et auxiliaires sont connus.
2. **Reporter dans les attributs existants**, à chaque affectation. `reference.applied` retient la référence reportée : seules les valeurs qu'elle avait écrites sont remplacées, une saisie manuelle est gardée. Format `.vcad` inchangé (attributs libres).
3. **Dimensionner avec le catalogue de l'utilisateur** (`EquipmentSelector`) : aucune référence de fabricant dans le dépôt. Sans fabricant préféré, un départ complet d'une seule marque passe avant un mélange.
4. **Proposer plutôt qu'imposer** (`DesignAdvisor`) : fonction pure sur le schéma et ses potentiels. Le parcours d'un moteur s'arrête aux potentiels nommés comme une source et à la première protection, pour ne pas entrer dans un autre départ.
5. **Dessiner avec les macros de départ** : l'assistant et la liste des récepteurs remplissent leurs variables. Une référence non trouvée reste vide ; les références de démonstration absentes du catalogue sont retirées. Un départ refusé annule tout le lot.
6. **Circuits terminaux** (`CircuitSelector`) : 30 mA toujours exigé, disjoncteur différentiel d'abord, sinon interrupteur différentiel et disjoncteur, pour servir les marques qui ne proposent que l'un ou l'autre. Au-delà du calibre usuel de l'usage, rien n'est choisi : le circuit est à partager. Les huit schémas (`StarterMacros.Circuits`) restent hors de la bibliothèque, car leur variante dépend du matériel trouvé.
7. **Variateur derrière un contacteur de ligne** : l'arrêt d'urgence dessiné coupe ainsi tous les départs, sans supposer d'entrée de sécurité dont les bornes changent d'un fabricant à l'autre.
8. **Chute de tension du câble dessiné** (`CableDrop`) : seulement quand la longueur est saisie, avec le moteur de calcul d'ADR-0008. La section part de celle du courant et monte jusqu'à tenir 5 % (3 % en éclairage). cos φ : 0,85 pour un moteur, 1 pour un circuit. Étoile-triangle : courant de ligne entier compté, valeur prudente. Une limite intenable garde la section du courant et le dit. La tension d'un moteur hors 400 V est écrite dans son attribut `voltage` pour que les propositions la relisent.

## Limites
Courants moteurs indicatifs (IEC 60947-4-1 annexe G), **À VALIDER par un électricien/BE** ; les lignes inférieures à 0,18 kW et celles de 15, 18,5, 45, 55, 75 et 90 kW n'ont pas été recoupées avec une source publique. Coordination et pouvoir de coupure non vérifiés ; chute de tension en amont du tableau et au démarrage non comptée. Les propositions ne contrôlent pas la chute de tension des circuits terminaux. Commande en 24 V continu. Moteurs monophasés, continus et à deux vitesses non traités par les propositions.
