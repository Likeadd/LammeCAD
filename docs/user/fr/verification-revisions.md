# Vérification et révisions

## Vérification

- **Vérifier le projet** (`check.project`, fait) : agrège les contrôles du projet dans un panneau.
- **Réglages de vérification** (`check.settings`, fait) : gravité et activation de chaque règle. Chaque changement forme une étape d'annulation.
- **Détecter les repères en double** (`check.duplicate.tags`, fait).
- **Exporter le rapport de vérification** (`check.export`, fait) : Excel, CSV, PDF et JSON (`lammecad-check/1`). Un rapport périmé est recalculé avant export.

## Vérification et conformité

`check.conformity` (`F6`) lance les contrôles avant fabrication de l'armoire ou de l'installation, sur le schéma de puissance et de commande, même à moitié dessiné. Les constats sont classés par gravité dans l'onglet Vérification ; un double clic va au défaut.

- **Bobine court-circuitée** (erreur) : ses deux bornes sont sur le même potentiel. **Bobine sans retour** : une borne raccordée, l'autre libre.
- **Charge sans protection** : un moteur ou une charge partage un potentiel avec une borne de source, sans disjoncteur, fusible ni contacteur entre les deux. Un renvoi ou un fil nommé comme une source (L1, +24 V…) compte aussi, sauf si une protection dessinée alimente ce potentiel.
- **Section de fil faible** : section du fil (type de fil, ex. « 1,5 mm² ») inférieure à la section usuelle pour le calibre de la protection (attribut `rating` ou `calibre`, ex. « 16A »). Table indicative, à faire valider.
- **Masse sans PE** (erreur) : borne de terre d'un appareil non raccordée. **Classe de fil incohérente** : fil du potentiel PE dans une autre classe, ou fil de classe PE sur un autre potentiel nommé.
- Aussi repris : courts-circuits entre potentiels nommés (phases, neutre, PE), broches libres, contacts sans bobine ou en surnombre, conflits de tension, fil vert-jaune hors PE.

Il s'agit d'une vérification logique du schéma : elle ne remplace ni un électricien qualifié ni la NF C 15-100 / l'IEC 60204-1.

## Simulation de la commande

`sim.toggle` (`Ctrl+F6`) passe en mode Simulation pour tester le schéma avant de câbler l'armoire. Un clic sur un bouton poussoir l'actionne tant que le bouton de la souris reste enfoncé ; un interrupteur, un sélecteur à accrochage, un arrêt d'urgence ou un capteur bascule à chaque clic.

- Les fils sous tension sont en rouge, les charges alimentées (bobines, voyants, moteurs) encadrées de vert, les organes actionnés et les bobines excitées encadrés d'orange.
- Une bobine excitée bascule tous les contacts de même repère, sur tous les folios : auto-maintien, verrouillages et contacts de puissance suivent.
- Temporisations : bobine temporisée travail ou repos, délai lu dans l'attribut `delay` (3 s par défaut), contacts temporisés repérés 55-56 / 57-58 ou 65-66 / 67-68…
- Un télérupteur ou un relais bistable change d'état à chaque impulsion et le garde. Une bobine temporisée à l'appel et à la retombée retarde les deux.
- Côté puissance, les protections sont supposées armées : un moteur tourne quand son contacteur est fermé. Un moteur triphasé demande ses trois phases. Le contact 95-96 / 97-98 d'un relais de surcharge se déclenche d'un clic. Un commutateur de sources est supposé en position I ; un parafoudre ou un déclencheur ne laisse pas passer le courant.
- Un court-circuit (phase reliée au neutre ou à une autre phase sans charge) est signalé et affiché en violet pointillé ; un schéma qui ne se stabilise pas (relais qui battent) aussi.
- `sim.reset` remet tout au repos. La simulation ne modifie pas le projet et n'est pas enregistrée ; toute modification du schéma l'arrête.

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

- **Réparer le projet** (`project.repair`, menu Vérification) : recherche les liens qui désignent un symbole ou un fil disparu (niveau de borne, voie d'automate, extrémité ou fil d'une âme de câble), par exemple après une modification du fichier hors de LammeCAD. Chaque correction est listée dans le journal ; après confirmation, les liens sont levés en une étape d'annulation. Rien d'autre n'est modifié (repères, adresses, numéros) : les autres anomalies restent signalées par la vérification.
- **Journal d'événements** (`help.log.open`, menu Aide) : tout ce qui s'affiche dans le panneau Journal, ainsi que les erreurs inattendues, est aussi écrit dans « events.log » (dossier des réglages, `%APPDATA%\LammeCAD`), d'une session à l'autre ; au-delà de 2 Mo, le fichier devient « events.1.log ». Utile pour le support.
- Fusion de révisions, ignorer un constat et comparaison graphique superposée non disponibles.
- L'historique d'annulation n'est pas persistant : après réouverture, seule la révision permet de revenir en arrière.
