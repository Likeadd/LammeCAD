# Revue P12 / L1 — presse-papiers, édition quotidienne, rechercher/remplacer (commit 5900ff5)

Périmètre : `Domain/Clipboard` (format `LammeCAD.Fragment.v1`), `Application/Clipboard/ClipboardService`, `Domain/Navigation/FindReplace`,
validation `ProjectDocument.ValidateCore`. Trois défauts majeurs, corrigés ; chaque correction est couverte par un test écrit d'abord
et constaté en échec avant la correction.

## Défauts

### 1. MAJEUR — champs texte nuls d'un composant non contrôlés
- Constat : `ClipboardCodec.Validate` acceptait un composant `"Tag":null` (ou `FunctionCode`, et côté entités `SymbolKey`, `Tag`,
  `Layer`, `Text`, `Color`, `Stroke`) ; `ValidateCore` n'avait pas de `case Component`. `ClipboardService.Paste` levait alors une
  `NullReferenceException` brute (`DeviceModel.Build`, `PlainText()`) depuis une entrée non fiable.
- Correction : `ClipboardCodec.Fields` refuse au décodage tout champ obligatoire nul (« champ obligatoire nul : … ») ;
  `ValidateCore` gagne `case Component` (repère et code de fonction non nuls) : un fragment construit en mémoire est refusé par
  `ValidateWhole` avec message, sans exception.
- Tests : `ClipboardCodecTests.A2_null_mandatory_fields_are_refused_with_a_message` (8 cas),
  `ClipboardServiceTests.Paste_of_a_component_with_a_null_tag_is_refused_without_exception`.

### 2. MAJEUR — doublons de repères internes au fragment ; marqueur provisoire forgé
- Constat : seuls les repères de la cible étaient « occupés » ; deux équipements Z du fragment, absents de la cible, donnaient deux
  équipements Z. Un repère littéral contenant le marqueur provisoire (U+2060 + « paste ») pouvait entrer en collision avec lui.
- Correction : `used` reçoit au fur et à mesure chaque repère collé conservé (le suivant au même repère devient un conflit renuméroté) ;
  le décodage refuse tout repère (composant ou symbole) contenant U+2060 (`ClipboardCodec.ReservedTagChar`).
- Tests : `ClipboardServiceTests.Two_pasted_devices_with_the_same_free_tag_do_not_merge_into_one_tag`,
  `ClipboardCodecTests.A2_tag_containing_the_word_joiner_is_refused`.

### 3. MAJEUR — numéros de fil : contrôle d'occupation incomplet (I3)
- Constat : les nouveaux numéros n'étaient comparés qu'aux numéros verrouillés hors plan. `[12]` → `X` sur deux potentiels verrouillés
  « 1 » et « 2 » produisait deux potentiels verrouillés « X » ; un fil verrouillé renommé vers le numéro d'un autre potentiel non
  verrouillé était accepté.
- Correction : point fixe par potentiel (potentiels calculés sur le même instantané, un fil hors potentiel compte seul) : un numéro
  porté après plan par au moins deux potentiels dont un le verrouille est refusé à toute ligne qui y mène ; un refus rend l'ancien
  numéro et relance le calcul. Le plan est la seule source de l'aperçu et de l'application : aperçu = application.
- Test : `FindReplaceTests.Locked_wire_numbers_never_end_up_on_two_potentials` (fusion refusée, renommage vers un potentiel non
  verrouillé refusé, deux fils d'un même potentiel renommés ensemble acceptés).

## Points vérifiés sans défaut
- Annuler/rétablir après coller, couper, dupliquer : instantané identique à l'octet près (A4).
- Identifiants : nouveaux GUID à chaque collage, aucune réutilisation des identifiants source.
- Fuzz : 2 000 mutations d'octets du fragment sans plantage (refus avec message ou fragment valide).
- Remplacement de symbole sur 106 paires sans déconnexion de fil.
- Rechercher/remplacer : aperçu = application (plan unique, refus de plan périmé).

## Vérification
`dotnet build LammeCAD.slnx -warnaserror` : 0 avertissement. Tests Domain, Application, UI verts (hors
`MainLayoutTests.U4_Offscreen…`, échec environnemental connu).
