# Matrice de parité fonctionnelle — VoltCAD

Objectif : suivre, commande par commande, la couverture fonctionnelle de VoltCAD face à un logiciel de CAO électrique professionnel de référence, en ne décrivant que des commandes génériques.
Légende des statuts : `à faire` (non implémenté) · `partiel` (implémenté avec lacunes) · `fait` (implémenté et testé) · `écart documenté` (différence volontaire, justifiée dans la doc).
Conventions : l'id registre est en notation pointée minuscule ; la colonne Test renvoie au test automatisé qui valide la commande, laissée vide tant qu'il n'existe pas.

## Fichier

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Nouveau projet | `file.new` | F-01 | partiel | |
| Ouvrir un projet | `file.open` | F-01 | partiel | |
| Enregistrer le projet | `file.save` | F-01 | partiel | |
| Enregistrer sous | `file.save.as` | F-01 | partiel | |
| Fermer le projet | `file.close` | F-01 | à faire | |
| Liste des projets récents | `file.recent.list` | F-01 | partiel | |
| Enregistrement automatique | `file.autosave.toggle` | F-01 | à faire | |
| Sauvegarde de secours | `file.backup.create` | F-14 | à faire | |
| Restaurer une sauvegarde | `file.backup.restore` | F-14 | à faire | |
| Exporter en PDF | `file.export.pdf` | F-14 | fait | `PdfExportTests.G6_three_folios_in_folio_size_give_three_pages_with_exact_media_boxes_and_no_image` ; `OutputUiTests.Acceptance_export_lists_edit_file_preview_skip_invalid_apply_undo_page_setup_pdf_dxf_and_print_preview` |
| Exporter les données | `file.export.data` | F-14 | fait | `ListExportTests.G4_xlsx_round_trip_gives_zero_changes_for_every_nature_and_neutralizes_text` |
| Importer des données | `file.import.data` | F-14 | fait | `ImportPlannerTests.G1_exact_messages_actions_and_field_changes` ; `ImportServiceTests.Invariant2_apply_is_one_undo_step_undo_restores_exactly_and_redo_replays` ; `TabularReaderHostileTests` (G3) |
| Aperçu avant impression | `file.print.preview` | F-14 | fait | `OutputUiTests.Acceptance_export_lists_edit_file_preview_skip_invalid_apply_undo_page_setup_pdf_dxf_and_print_preview` (fenêtre WPF non affichée en test) |
| Imprimer | `file.print` | F-14 | partiel | `OutputUiTests.Paginator_gives_the_right_page_count_sizes_and_a_non_blank_render_without_a_printer` : impression vectorielle non exercée sur une imprimante réelle |
| Mise en page d'impression | `file.page.setup` | F-14 | fait | `PrintLayoutTests.G7_fit_on_a4_landscape_gives_scale_and_centered_offset` ; `PrintServiceTests.Each_settings_change_is_one_undo_step_and_an_identical_value_writes_nothing` |
| Réglages du cartouche (2 modèles intégrés) | `titleblock.settings` | F-14 | fait | `FolioDrawingTests.Extended_title_block_adds_a_row_with_drawn_by_and_folio_n_of_N` ; images de référence inchangées |
| Propriétés du projet | `file.project.properties` | F-01 | à faire | |

## Édition

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Annuler | `edit.undo` | F-02 | partiel | |
| Rétablir | `edit.redo` | F-02 | partiel | |
| Couper | `edit.cut` | F-02 | à faire | |
| Copier | `edit.copy` | F-02 | à faire | |
| Coller | `edit.paste` | F-02 | à faire | |
| Coller en place | `edit.paste.in.place` | F-02 | à faire | |
| Supprimer la sélection | `edit.delete` | F-02 | partiel | |
| Tout sélectionner | `edit.select.all` | F-02 | partiel | |
| Dupliquer | `edit.duplicate` | F-02 | à faire | |
| Rechercher et remplacer | `edit.find.replace` | F-02 | à faire | absente du code (aucune commande enregistrée) |
| Renommer l'élément | `edit.rename` | F-02 | à faire | |
| Inverser la sélection | `edit.select.invert` | F-02 | à faire | |

## Affichage

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Zoom avant | `view.zoom.in` | F-02 | partiel | |
| Zoom arrière | `view.zoom.out` | F-02 | partiel | |
| Ajuster à la feuille | `view.zoom.fit` | F-02 | partiel | |
| Afficher / masquer la grille | `view.grid.toggle` | F-02 | à faire | absente du code ; seule `layout.grid.toggle` (accrochage de la vue de face d'armoire) existe |
| Accrochage à la grille | `view.snap.toggle` | F-02 | à faire | absente du code (l'accrochage grille du dessin est toujours actif, sans bascule) |
| Panneau des calques | `view.layers.panel` | F-17 | à faire | |
| Afficher / masquer les barres d'outils | `view.toolbar.toggle` | F-17 | à faire | |
| Plein écran | `view.fullscreen` | F-17 | à faire | |
| Rafraîchir l'affichage | `view.refresh` | F-17 | à faire | |
| Déplacer la vue | `view.pan` | F-02 | partiel | |

## Insertion

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Insérer un symbole | `symbol.insert` | F-03 | partiel | |
| Parcourir la bibliothèque de symboles | `symbol.library.browse` | F-03 | partiel | |
| Remplacer un symbole | `symbol.replace` | F-03 | à faire | |
| Dessiner un fil | `draw.wire` | F-04 | partiel | |
| Dessiner un bus | `draw.bus` | F-04 | à faire | |
| Dessiner une polyligne | `draw.polyline` | F-02 | partiel | |
| Insérer un texte | `draw.text` | F-02 | partiel | outil Texte (raccourci T) ; pas de commande `text.insert` dans le registre ; `ToolTests.TextTool_uses_prompt_style_and_snap` ; `MainViewModelTests` (outil activé par `draw.text`) |
| Insérer un cartouche | `titleblock.insert` | F-13 | à faire | |
| Créer un bloc | `block.create` | F-13 | à faire | |
| Insérer un bloc | `block.insert` | F-13 | à faire | |
| Enregistrer une macro | `macro.record` | F-13 | à faire | |
| Exécuter une macro | `macro.run` | F-13 | à faire | |

## Composants

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Modifier les propriétés du composant | `component.edit.properties` | F-05 | à faire | |
| Affecter un repère | `component.tag.assign` | F-05 | à faire | |
| Remplacer le composant | `component.replace` | F-09 | à faire | |
| Pivoter le composant | `component.rotate` | F-05 | à faire | |
| Rechercher un composant | `component.search` | F-09 | partiel | recherche dans l'explorateur de données ; ReportsUiTests.Explorer_lists_search_sort_and_open_rows_without_drawing |
| Lier au catalogue fabricant | `component.catalog.link` | F-09 | partiel | `component.article.assign` (sélection, via plan en masse) ; manque : lien vers la fiche technique depuis la grille ; ReportsUiTests.Assign_article_to_the_selected_object_is_one_undo_step_with_warnings_and_cancel |
| Modifier les attributs | `component.attribute.edit` | F-05 | à faire | |
| Réinitialiser la numérotation | `component.number.reset` | F-05 | à faire | |
| Ouvrir la fiche technique | `component.datasheet.open` | F-09 | à faire | |
| Lister les composants du projet | `component.list` | F-09 | partiel | explorateur de données (`window.data.explorer`), liste des composants ; ReportsUiTests.Explorer_lists_search_sort_and_open_rows_without_drawing |

## Fils/Câbles

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Repérage automatique des fils | `wire.number.auto` | F-04 | fait | |
| Repérage manuel d'un fil | `wire.number.manual` | F-04 | à faire | |
| Créer un câble | `cable.create` | F-06 | partiel | commande `cable.new` ; ElectricalUiTests |
| Propriétés du câble | `cable.properties` | F-06 | à faire | |
| Affecter un fil à un câble | `cable.wire.assign` | F-06 | partiel | commande `cable.assign-cores` ; ElectricalUiTests |
| Affecter une couleur de fil | `wire.color.assign` | F-06 | à faire | |
| Calculer la longueur des fils | `wire.length.calc` | F-06 | à faire | |
| Suivre un fil (tracé) | `wire.trace` | F-04 | à faire | |
| Couper un fil en deux | `wire.break` | F-04 | à faire | |
| Liste des câbles | `cable.list.report` | F-06 | à faire | |

## Borniers/Connecteurs

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Générer une réglette de bornes | `terminal.strip.generate` | F-06 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Ajouter une borne | `terminal.add` | F-06 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Numérotation automatique des bornes | `terminal.number.auto` | F-06 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Ajouter un pont entre bornes | `terminal.bridge.add` | F-06 | à faire | |
| Ajouter un cavalier | `terminal.jumper.add` | F-06 | à faire | |
| Réordonner les bornes | `terminal.reorder` | F-06 | à faire | |
| Vue schéma des bornes | `terminal.diagram.view` | F-06 | à faire | |
| Créer un connecteur | `connector.create` | F-06 | à faire | |
| Affecter une broche de connecteur | `connector.pin.assign` | F-06 | à faire | |
| Liste des bornes | `terminal.strip.report` | F-06 | à faire | |

## Automates

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Assistant d'entrées/sorties | `plc.io.wizard` | F-07 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Affecter une entrée/sortie | `plc.io.assign` | F-07 | à faire | |
| Ajouter un module d'automate | `plc.module.add` | F-07 | à faire | |
| Adressage automatique | `plc.address.auto` | F-07 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Liste des entrées/sorties | `plc.io.list.report` | F-07 | à faire | |
| Importer des entrées/sorties | `plc.io.import` | F-07 | partiel | commentaires/signaux seulement ; ElectricalExchangeTests |
| Lier un symbole à une entrée/sortie | `plc.symbol.link` | F-07 | à faire | |
| Vérifier les entrées/sorties | `plc.io.check` | F-07 | à faire | |
| Table de références croisées | `plc.io.cross.reference` | F-07 | à faire | |
| Lier un programme d'automate | `plc.program.link` | F-07 | à faire | |

## Rapports

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Nomenclature (liste de matériel) | `report.bom` | F-08 | partiel | nomenclature groupée, totaux, prix inconnu vide, comparaison (`report.bom.compare`) ; manque : édition visuelle des colonnes ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates, ReportsUiTests.Bom_compare_needs_a_reference_then_lists_added_removed_and_changed_lines |
| Liste des câbles | `report.cable.list` | F-08 | partiel | modèle « câbles » via `report.run` (clé `cables`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Liste des bornes | `report.terminal.list` | F-08 | partiel | modèle « bornes » via `report.run` (clé `terminals`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Liste des entrées/sorties | `report.plc.io` | F-08 | partiel | modèle « E/S » via `report.run` (clé `io`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Liste des fils | `report.wire.list` | F-08 | partiel | modèle « fils » via `report.run` (clé `wires`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Créer un rapport personnalisé | `report.custom.create` | F-23 | à faire | |
| Appliquer un modèle de rapport | `report.template.apply` | F-23 | partiel | `report.run` (11 modèles) et `report.definition.load` (voltcad-report/1) ; manque : création graphique de définitions ; ReportsUiTests.Report_definition_load_and_errors |
| Exporter vers tableur | `report.export.excel` | F-23 | fait | `report.export` (.xlsx, anti-injection de formules) ; ReportsUiTests.Report_export_writes_the_file |
| Exporter en CSV | `report.export.csv` | F-23 | fait | `report.export` (.csv) ; ReportsUiTests.Report_export_writes_the_file |
| Index des feuilles | `report.sheet.index` | F-08 | partiel | modèle « folios » ; insertion en folios `report.insert` (avertissement de régénération, une étape d'annulation) ; ReportsUiTests.Report_insert_warns_about_hand_written_text_is_one_undo_step_and_idempotent |

## Implantation

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Placer une armoire | `layout.panel.place` | F-12 | fait | `LayoutUiTests.Acceptance_F12_enclosure_K1_on_a_rail_move_rail_undo_check_export` |
| Modifier l'armoire | `layout.panel.edit` | F-12 | fait | `LayoutUiTests.Enclosure_form_has_no_default_dimension_and_is_prefilled_with_the_last_enclosure` |
| Supprimer l'armoire (cascade) | `layout.panel.delete` | F-12 | fait | `LayoutCommandsTests.DeleteEnclosure_cascades_and_undo_restores_exactly` |
| Placer un composant en implantation | `layout.component.place` | F-12 | fait | `LayoutUiTests.Acceptance_F12_enclosure_K1_on_a_rail_move_rail_undo_check_export` |
| Ajouter une cote | `layout.dimension.add` | F-12 | fait | `LayoutUiTests.Commands_with_explicit_parameters_are_one_undo_step_each` |
| Ajouter un rail DIN | `layout.rail.add` | F-12 | fait | `LayoutUiTests.Acceptance_F12_enclosure_K1_on_a_rail_move_rail_undo_check_export` |
| Ajouter une goulotte | `layout.duct.add` | F-12 | fait | `LayoutCommandsTests.AddRail_Duct_Accessory_take_their_dimensions_from_the_caller` |
| Ajouter un accessoire | `layout.accessory.add` | F-12 | fait | `LayoutCommandsTests.AddRail_Duct_Accessory_take_their_dimensions_from_the_caller` |
| Pivoter un élément (quart de tour) | `layout.item.rotate` | F-12 | fait | `LayoutUiTests.Commands_with_explicit_parameters_are_one_undo_step_each` |
| Poser un élément sur un rail | `layout.item.mount` | F-12 | fait | `LayoutUiTests.Commands_with_explicit_parameters_are_one_undo_step_each` |
| Supprimer un élément d'implantation | `layout.item.delete` | F-12 | fait | `LayoutCommandsTests.DeleteItems_clears_the_links_to_a_deleted_rail_in_the_same_transaction` |
| Contrôler l'implantation (géométrique, indicatif) | `layout.check` | F-12 | fait | `LayoutCheckerTests.G2_eight_hand_placed_devices_give_exactly_the_expected_issues` |
| Exporter la liste d'implantation (Excel, CSV, PDF, PNG) | `layout.export` | F-12 | fait | `LayoutExportTests.G6_excel_has_headers_rows_cells_and_the_disclaimer_as_last_row` |
| Créer une zone | `layout.zone.create` | F-12 | à faire | hors P8 (voir PROGRESS.md) |
| Disposition automatique | `layout.auto.arrange` | F-22 | à faire | |
| Contrôle des distances d'isolement | `layout.clearance.check` | F-22 | à faire | hors P8 : le contrôle P8 est géométrique sur seuils saisis, sans valeur normative |
| Synchroniser avec la nomenclature | `layout.bom.sync` | F-22 | partiel | P8 livre la liste « À placer » et l'anomalie `Unplaced` : `LayoutCommandsTests.ToPlace_lists_unplaced_targets_first_then_the_other_unplaced_by_natural_tag` |
| Exporter le plan d'implantation (DXF) | `layout.export.dxf` | F-22 | fait | `OutputUiTests.The_nine_commands_are_registered_and_open_their_windows_without_parameters` ; `DxfExportTests.G5_matches_the_versioned_reference_byte_for_byte` |
| Afficher / masquer la grille d'implantation | `layout.grid.toggle` | F-12 | fait | `LayoutUiTests.Tools_are_refused_on_a_folio_without_enclosure_view_and_the_grid_toggle_works` |

## Outils

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Vérifier le projet | `check.project` | F-15 | fait | VerificationRevisionUiTests.Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen |
| Repérage automatique | `tag.auto` | F-05 | fait | |
| Renuméroter par feuille | `tag.renumber.sheet` | F-05 | à faire | |
| Détecter les repères en double | `check.duplicate.tags` | F-15 | fait | VerificationRevisionUiTests.Check_settings_are_one_undo_step_and_duplicate_tags_command_filters_the_rules |
| Calcul de chute de tension | `calc.voltage.drop` | F-11 | partiel | via `power.calc` (indicatif, à valider) ; PowerServiceTests.Calculation_without_network_data_is_not_evaluable_with_a_reason_and_default_assumptions_are_traced |
| Dimensionnement de câble | `calc.cable.sizing` | F-11 | partiel | via `power.calc` (indicatif, à valider) ; PowerServiceTests.Calculation_with_network_data_runs_every_engine |
| Dimensionnement de disjoncteur | `calc.breaker.sizing` | F-11 | partiel | via `power.calc` (Icc réseau à saisir : `power.network.settings`) ; PowerServiceTests.Calculation_with_network_data_runs_every_engine |
| Équilibrage des charges | `calc.load.balance` | F-11 | partiel | commande `power.balance` (aperçu puis application, une étape d'annulation) ; PowerUiTests.Acceptance_P7_board_circuits_balance_calc_single_line_with_banner_and_full_undo_redo |
| Mettre à jour la bibliothèque | `library.update` | F-09 | partiel | mise à jour des références du projet depuis le catalogue d'articles (aperçu puis application, plan périmé refusé) ; la bibliothèque de symboles n'est pas concernée ; ReportsUiTests.Library_update_previews_then_applies_in_one_undo_step |
| Réparer le projet | `project.repair` | F-23 | à faire | |

## Tableaux, circuits et unifilaire (F-10, F-11)

Les calculs sont indicatifs (« Calculs d'aide à la conception, à valider par une personne compétente ») : le bandeau d'avertissement est permanent sur tout écran et tout export affichant un résultat. Les ids ci-dessous sont les ids du registre (menu « Tableaux et circuits »).

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Fenêtre tableaux et circuits | `power.boards` | F-10 | partiel | grille, bilan par tableau, anomalies, calcul par circuit ; fenêtre WPF non exercée à l'écran ; PowerUiTests.Acceptance_P7_board_circuits_balance_calc_single_line_with_banner_and_full_undo_redo |
| Nouveau tableau | `power.board.new` | F-10 | fait | PowerUiTests.Forms_convert_french_numbers_and_refuse_invalid_input_with_a_french_message_and_write_nothing |
| Modifier le tableau | `power.board.edit` | F-10 | fait | PowerServiceTests.Board_and_circuit_crud_is_one_undo_step_each_with_exact_undo |
| Supprimer le tableau (circuits et pages d'unifilaire) | `power.board.delete` | F-10 | fait | PowerServiceTests.Removing_a_board_removes_its_circuits_and_generated_pages_in_the_same_step_and_spares_other_boards_and_user_folios |
| Nouveau circuit | `power.circuit.new` | F-10 | fait | PowerUiTests.Acceptance_P7_board_circuits_balance_calc_single_line_with_banner_and_full_undo_redo |
| Modifier le circuit | `power.circuit.edit` | F-10 | fait | PowerServiceTests.Board_and_circuit_crud_is_one_undo_step_each_with_exact_undo |
| Supprimer le circuit | `power.circuit.delete` | F-10 | fait | PowerServiceTests.Board_and_circuit_crud_is_one_undo_step_each_with_exact_undo |
| Équilibrer les phases | `power.balance` | F-10 | fait | PowerServiceTests.Phase_plan_applies_in_one_transaction_is_idempotent_and_previewed_without_writing |
| Données de réseau pour les calculs | `power.network.settings` | F-11 | partiel | session seulement (non enregistré dans le projet) ; PowerUiTests.Calc_settings_drive_the_calculation_and_provisional_current_is_flagged |
| Calculer les circuits (indicatif) | `power.calc` | F-11 | partiel | PowerServiceTests.Engine_validation_exceptions_become_french_refused_lines_never_a_crash |
| Générer l'unifilaire du tableau | `sld.generate` | F-10 | fait | PowerServiceTests.Single_line_generation_is_one_step_idempotent_and_never_touches_user_folios ; SingleLineRenderTests |
| Exporter le bilan et la note de calcul (Excel, PDF) | `power.export` | F-10 | fait | PowerExportTests ; PowerUiTests.Export_writes_excel_and_pdf_with_the_disclaimer_and_reports_refused_paths_without_crashing |
| Synoptique multi-tableaux | `sld.synoptic.generate` | F-10 | à faire | modèle prêt (`SupplyCircuit`), générateur de folio à faire |

## Environnement

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Réglages généraux | `env.settings.general` | F-21 | à faire | |
| Choisir la langue | `env.language.set` | F-21 | partiel | fr/en, appliquée au démarrage ; messages Domain/Application en français (ADR-0013) ; test `LocalizationUiTests.Language_command_persists_the_choice_without_changing_the_running_language` |
| Choisir le thème | `view.theme.toggle` (`env.theme.set`) | F-21 | partiel | clair / sombre / contraste élevé / système, par cycle (pas de sélecteur direct) ; chrome WPF non vérifié à l'écran ; Narrateur non exercé ; tests `ThemeTests` |
| Choisir les unités | `env.units.set` | F-21 | à faire | |
| Choisir la norme de dessin | `env.standards.set` | F-21 | à faire | |
| Configurer l'enregistrement automatique | `env.autosave.config` | F-21 | à faire | |
| Configurer les raccourcis | `env.shortcuts.config` | F-21 | partiel | |
| Configurer les chemins | `env.paths.config` | F-21 | à faire | |
| Gérer les extensions | `env.plugins.manage` | F-21 | partiel | extensions déclaratives seulement (aucun code chargé) ; VerificationRevisionUiTests.Plugins_are_listed_pending_then_approved_by_hash_and_changed_ones_are_disabled |
| Vérifier les mises à jour | `env.update.check` | F-21 | à faire | |

## Fenêtre

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Explorateur de données | `window.data.explorer` | F-20 | fait | listes, recherche, tri, double-clic, modification en masse avec aperçu ; ReportsUiTests.Bulk_edit_preview_apply_is_one_undo_step_and_reserved_fields_are_refused, ReportsUiTests.Bulk_edit_stale_plan_says_recalculate_and_changes_nothing |
| Aller à un élément | `window.goto` | F-20 | fait | Ctrl+G ; ReportsUiTests.GoTo_resolves_folio_numbers_shows_a_list_and_centres_the_view |
| Enregistrer l'espace de travail | `window.workspace.save` | F-20 | à faire | |
| Charger un espace de travail | `window.workspace.load` | F-20 | à faire | |
| Mosaïque des fenêtres | `window.tile` | F-17 | à faire | |
| Fenêtres en cascade | `window.cascade` | F-17 | à faire | |
| Fermer toutes les fenêtres | `window.close.all` | F-17 | à faire | |
| Basculer vers une feuille | `window.switch.sheet` | F-17 | à faire | |
| Ouvrir la palette de commandes | `window.palette.open` | F-17 | à faire | |
| Afficher / masquer un panneau | `window.panel.toggle` | F-17 | à faire | |

## Aide

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Ouvrir la documentation | `help.docs.open` | F-17 | partiel | ouvre `docs/user/fr/index.md` par l'application associée du système (pas de rendu HTML) ; `HelpDocsTests.Docs_open_launches_index_when_present_and_warns_when_missing` |
| Afficher les raccourcis | `help.shortcuts.show` | F-17 | fait | `HelpDocsTests.Help_commands_are_registered_and_show_the_expected_information` ; `HelpDocGeneratorTests.Shortcuts_generator_lists_only_default_shortcuts_sorted_by_menu_with_french_titles` |
| Démarrer le didacticiel | `help.tutorial.start` | F-17 | à faire | |
| Rechercher dans l'aide | `help.search` | F-17 | à faire | |
| Nouveautés de la version | `help.whats.new` | F-17 | à faire | |
| Ouvrir le journal d'événements | `help.log.open` | F-17 | à faire | |
| Signaler un problème | `help.report.issue` | F-17 | à faire | |
| Informations sur la licence | `help.license.info` | F-17 | partiel | la licence de VoltCAD lui-même n'est pas définie ; composants tiers : `licences.md` généré ; `HelpDocGeneratorTests.E2_licences_md_equals_generator_output_and_no_commercial_license` |
| À propos | `help.about` | F-17 | fait | `HelpDocsTests.Help_commands_are_registered_and_show_the_expected_information` (version d'assemblage, mention QuestPDF Community à vérifier) |

## Raccourcis par défaut

Ces raccourcis sont les valeurs par défaut. Ils sont reconfigurables dans Environnement > Configurer les raccourcis (`env.shortcuts.config`).

| Raccourci | Action |
|---|---|
| Ctrl+Z | Annuler (`edit.undo`) |
| Ctrl+Y | Rétablir (`edit.redo`) |
| Ctrl+C | Copier (`edit.copy`) |
| Ctrl+V | Coller (`edit.paste`) |
| Suppr | Supprimer la sélection (`edit.delete`) |
| F2 | Renommer l'élément (`edit.rename`) |
| F3 | Rechercher (`edit.find.replace`) |
| F5 | Rafraîchir l'affichage (`view.refresh`) |
| Molette de la souris | Zoom avant / arrière (`view.zoom.in`, `view.zoom.out`) |
| Clic molette maintenu | Déplacer la vue (`view.pan`) |
| Espace | Rotation du composant sélectionné (`component.rotate`) |
| Échap | Quitter l'outil en cours |
| Ctrl+Shift+P | Ouvrir la palette de commandes (`window.palette.open`) |

## Vérification, révisions, ligne de commande (P9)

Révisions et CLI sont rangées sous F-14 (Fichier) faute de module dédié ; vérificateur sous F-15.

| Commande (nom générique) | Id registre VoltCAD | Module | Statut | Test |
|---|---|---|---|---|
| Exporter le rapport de vérification | `check.export` | F-15 | fait | VerificationRevisionUiTests.Check_export_recomputes_a_stale_report_and_writes_the_requested_format |
| Réglages de vérification | `check.settings` | F-15 | fait | VerificationRevisionUiTests.Check_settings_are_one_undo_step_and_duplicate_tags_command_filters_the_rules |
| Créer une révision | `project.revision.create` | F-14 | fait | VerificationRevisionUiTests.Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen |
| Liste des révisions | `project.revision.list` | F-14 | fait | VerificationRevisionUiTests.Windows_are_requested_through_the_ui_services |
| Comparer des révisions | `project.revision.compare` | F-14 | fait | VerificationRevisionUiTests.Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen |
| Restaurer une révision | `project.revision.restore` | F-14 | fait | VerificationRevisionUiTests.Restore_is_cancelled_by_the_user_and_identical_state_restores_nothing |
| Supprimer une révision | `project.revision.delete` | F-14 | fait | VerificationRevisionUiTests.Restore_is_cancelled_by_the_user_and_identical_state_restores_nothing |
| CLI `voltcad check` | (hors registre) | F-15 | fait | CheckCommandTests.G5_check_json_on_G1_exits_1_and_matches_the_reference_byte_for_byte |
| CLI `voltcad export` | (hors registre) | F-14 | fait | ExportCommandTests.G5_export_check_writes_then_refuses_to_overwrite_without_force |
| CLI `voltcad diff` | (hors registre) | F-14 | fait | DiffCommandTests.G5_diff_of_G3_from_revision_R1_exits_1_and_matches_the_reference |
