# Ligne de commande `lammecad`

`lammecad` vérifie, exporte et compare des projets `.vcad` **en lecture seule** : le projet, son dossier et les réglages utilisateur ne sont jamais écrits. `stdout` ne contient que le résultat ; tout diagnostic va sur `stderr`.

Les contrôles de puissance et d'implantation sont **indicatifs** (aucune vérification normative) : le texte, le JSON (`disclaimers`) et les exports le rappellent dès qu'un constat de ces modules est présent.

## Synopsis

```
lammecad check  <fichier.vcad> [--format text|json] [--fail-on error|warning|info|never] [--rules <id,...>]
                              [--symbols <dossier>] [--catalog <fichier.vlib>] [--plugins <dossier>] [--variant <nom|tout>]
lammecad export <fichier.vcad> --report <id|fichier.json> --out <chemin> [--format csv|xlsx|pdf|json] [--force] [...]
lammecad export <fichier.vcad> --check --out <chemin> [--format csv|xlsx|pdf|json] [--force] [...]
lammecad diff   <a.vcad> [<b.vcad>] [--from-revision <nom|id>] [--to-revision <nom|id>] [--format text|json] [--with-values]
lammecad --version | --help | <commande> --help
```

- `--symbols` : dossier de symboles JSON (défaut : `assets/symbols` à côté de l'exécutable). `--catalog` absent : les règles `article.*` sont listées dans `skipped`, jamais « sans anomalie ».
- `--plugins <dossier>` : extensions déclaratives ; les passer explicitement vaut approbation pour cet appel (la CLI ne lit aucun réglage). Aucun code n'est chargé.
- `--variant <nom|tout>` : variante du projet à lire (casse ignorée) ; `tout` = projet entier. Sans l'option, la variante active enregistrée dans le fichier. Nom inconnu : code 2. Le fichier n'est jamais modifié.
- `export --report` : identifiant d'un modèle (`bom`, `components`, `wires`, `cables`, `terminals`, `io`, `crossrefs`, `folios`, `untagged`, `errors`, `signals`) ou fichier `lammecad-report/1`.
- `export --out` : refus (code 4) si l'extension est `.vcad`/`.vlib`, si c'est le fichier d'entrée (casse ignorée), un périphérique (`\\.\`, `NUL`, `COM1`…), un dossier absent (aucun dossier n'est créé) ou un fichier existant sans `--force`. Écriture atomique.
- `diff a.vcad` : état courant contre la dernière révision ; `diff a.vcad b.vcad` : courant contre courant ; `--from-revision` / `--to-revision` visent les révisions du premier fichier.

## Codes de sortie

| Code | Signification |
|---|---|
| 0 | succès ; `check` : aucun constat de gravité ≥ `--fail-on` ; `diff` : aucune différence |
| 1 | `check` : au moins un constat ≥ `--fail-on` (défaut `error`) ; `diff` : différences |
| 2 | usage invalide |
| 3 | fichier illisible, corrompu, de version non prise en charge, trop grand ; révision absente ou corrompue |
| 4 | écriture de `--out` impossible ou refusée |
| 5 | extension invalide (aucune analyse effectuée) |
| 6 | bibliothèque de symboles ou catalogue introuvable / illisible |
| 70 | erreur interne (trace de pile seulement avec `LAMMECAD_DEBUG=1`) |

`--fail-on never` : `check` rend 0 dès que l'analyse a abouti.

## Formats JSON

- `lammecad-check/1` : `format`, `input` (`path` tel que passé, `contentSha256` canonique, `schemaVersion`), `summary`, `disclaimers`, `rules`, `skipped`, `findings` (`rule`, `severity`, `module`, `subject`, `subjectText`, `related`, `folio`, `message`, `detail`, `fingerprint`). UTF-8 sans BOM, `\n`, indentation 2, ordre fixe, aucune date ni version d'outil : sortie reproductible octet pour octet.
- `lammecad-diff/1` : `format`, `from`, `to` (`kind` `file`|`revision`|`current`), `summary` (`byType`), `entries` (`kind`, `id`, `type`, `designation`, `folio`, `changedProperties`, `generated`) ; `--with-values` ajoute `before`/`after`.

Les caractères de contrôle issus du fichier sont remplacés par « � » en texte et échappés (`\u00XX`) en JSON.

## Intégration continue

```
lammecad check projet.vcad --symbols symboles --fail-on warning --format json > verification.json
lammecad export projet.vcad --check --out rapports/verification.xlsx --force --symbols symboles
lammecad diff projet.vcad --from-revision "Livraison 1" --format json > diff.json
```

Le code de sortie fait échouer l'étape (`1` : constats ou différences). Les empreintes (`fingerprint`, `contentSha256`) permettent de comparer deux exécutions.
