# ADR-0017 — Cavaliers, connecteurs appariés, affectation de câble et plan d'adresses

**Statut** : accepté · **Date** : 2026-11-21 · **Module** : borniers, câbles, automates (F-06, F-07) · Lot : P13 · Spec : `docs/specs/14-bornes-connecteurs-faisceaux-automates.md` · Amende ADR-0006 sans le contredire.

## Contexte
ADR-0006 pose le socle (borniers, bornes à niveaux, ponts par label, câbles et âmes, automates et voies, adresses calculées). P13 ajoute l'édition de ces objets (ponts, cavaliers, ordre), l'appariement de connecteurs, l'affectation de fils à un câble existant et la carte d'adresses. Les règles ci-dessous sont les points de conception qui dépassent ADR-0006. Les conventions normatives (genre de connecteur, couleur de conducteur, rôle PE) sont **À VALIDER par un électricien/BE avant usage réel** ; aucune conformité n'est affirmée.

## Décision

### 1. Plans purs (I7)
Toute écriture passe par un plan Domain (`BridgePlan`, `JumperPlan`, `TerminalOrderPlan`, plus `CableAssignment`, `ConnectorMating`, `PlcEditPlans`) calculé sur un instantané ; `Issues` décrit l'état **après** application ; `Refusals` non vide = aucun changement. L'Application applique le plan en **une** transaction nommée. Un plan est **périmé** si une entité visée n'est plus égale à son état « avant » : `StalePlanException`, rien d'écrit. Un plan vide ne produit aucun `ChangeSet`.

### 2. Cavalier (`TerminalLevel.Jumper`)
Liaison filaire **documentée** entre ≥ 2 couples (borne, niveau) du **même** bornier, niveaux et rangs quelconques, chevauchement autorisé. Un niveau porte un seul label ; PE et non PE ne se mêlent pas. Comme le pont, il **ne joint pas** les potentiels : s'il relie des niveaux raccordés à des potentiels différents, `JumperJoinsPotentials` est signalé (le schéma ne le montre pas). Label par défaut « C1 », « C2 »… (premier libre du bornier). Un label déjà utilisé dans le bornier est refusé (pas de fusion silencieuse). Champ JSON optionnel (défaut ""), ≤ 64 caractères sans caractère de contrôle.

### 3. Pont : durcissements
Une borne déjà pontée au niveau visé est refusée (l'ajout ne réattribue jamais silencieusement un pont) ; le chevauchement d'étendue est détecté par `TerminalNumbering.Check` sur l'état après (un seul prédicat). Label par défaut « P1 », « P2 »… ; borne de réserve refusée.

### 4. Ordre des bornes
`TerminalOrderPlan.Move` réécrit `Order` de **toutes** les bornes du bornier à `10 × (rang + 1)` — **décision utilisateur : pas de 10** (laisse des places d'insertion). Seules les bornes dont `Order` change figurent dans le plan. Conséquence : l'ordre est **figé** et ne suit plus l'emplacement au schéma (ADR-0006 § 5 : `Order` prime). Le rang d'insertion est exprimé dans la liste des bornes **non déplacées** ([0, restantes]) ; hors bornes = refus. Un pont devenu chevauchant est un refus listant les ponts ; `dropBrokenBridges` les retire (tous les labels signalés) et les liste dans `Notes`. Numéros inchangés ; la renumérotation reste `terminal.number.auto`.

### 5. Numérotation par bornier
`TerminalNumbering.Plan(…, strips)` ≡ plan complet restreint aux bornes de `strips` (numérotation indépendante par bornier).

### 6. Connecteur et appariement (modèle posé par L3-a, logique en L3-b)
Un connecteur est un `TerminalStrip` de `Kind = Connector` ; `Gender` (`None`/`Male`/`Female`, par défaut `None`, valide seulement sur un connecteur) et `MateId` (association, I8 : cible absente **tolérée**, anomalie signalée par le contrôle ; auto-appariement refusé). **Décision utilisateur : l'appariement `None`/`Male` est autorisé** ; seuls deux genres identiques non `None` sont refusés. Symétrie `A.MateId = B ⇔ B.MateId = A` écrite dans une seule transaction. Une paire appariée ne joint pas les potentiels.

### 7. Cohérence fil↔borne
Rapport à la demande, sans correction : symbole de rôle borne non désigné (hors `gen.*`), borne PE sur potentiel non PE ou potentiel PE traversant une borne non PE (même prédicat PE que `CableCheck` : nom `PotentialEngine.EarthName`), repère affiché périmé. Un niveau non raccordé n'est jamais en anomalie PE.

### 8. Affectation de câble (L3-c)
Câble existant uniquement ; un potentiel = une âme ; **décision utilisateur : ordre des potentiels = ordre du schéma** (folio, colonne, rangée, Id du premier fil), pas l'ordre de sélection. Jamais d'âme vert-jaune pour un potentiel non PE ; refus intégral sans `ChangeSet` ; rejouer un plan = plan vide.

### 9. Plan d'adresses (L3-d)
`PlcAddressing.Ranges` et `Plan` partagent la **même** routine (pas de second algorithme). Recouvrements et collisions sont signalés, jamais corrigés ; une adresse verrouillée n'est jamais écrasée ; la notation non conforme est un avertissement (À VALIDER).

### 10. Compatibilité fichiers (I10)
Champs nouveaux = propriétés JSON optionnelles à valeur par défaut ; aucune migration SQLite (`user_version` inchangé) ; un fichier écrit avant P13 se relit à l'identique.

## Conséquences
- Le contrôle de bornes gagne `InvalidJumper`, `JumperJoinsPotentials`, `UnmanagedTerminalSymbol`, `ProtectiveTerminalMismatch`, `SymbolTagMismatch` ; les règles `terminal.*` de la vérification se dérivent des énumérations (titres dans `BuiltInAdapters`).
- Les images de référence ne changent pas (aucun générateur de folio modifié ; cavaliers et appariements non dessinés, reporté).
- L'empreinte canonique des entités `Terminal`/`TerminalStrip` change par l'ajout des champs ; les références concernées sont régénérées et signalées.
