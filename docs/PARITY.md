# Matrice de parité fonctionnelle — LammeCAD

Objectif : suivre, commande par commande, la couverture fonctionnelle de LammeCAD face à un logiciel de CAO électrique professionnel de référence, en ne décrivant que des commandes génériques.
Légende des statuts : `à faire` (non implémenté) · `partiel` (implémenté avec lacunes) · `fait` (implémenté et testé) · `écart documenté` (différence volontaire, justifiée dans la doc).
Conventions : l'id registre est en notation pointée minuscule ; la colonne Test renvoie au test automatisé qui valide la commande.
Règles vérifiées par `AuditTests.G1_parity_rows_are_consistent_with_the_tests_and_the_registry` (revue L8, P11) : une ligne `fait` cite au moins un test existant (`Classe.Méthode` ou `Classe`) et son id est au registre ; une ligne `partiel` écrit sa lacune et son id est au registre, ou porte « (hors registre …) » si la fonction existe sans commande ; une ligne `à faire` commence par « hors v1 » (non planifié pour la v1) ou « report » (report décidé, renvoi à `PROGRESS.md`) et son id n'est pas au registre ; tout test cité existe. `AuditTests.G1_parity_matrix_names_no_proprietary_product_or_format` interdit les noms de produits et formats propriétaires.

## Fichier

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Nouveau projet | `file.new` | F-01 | partiel | dialogue WPF non exercé à l'écran ; projet vierge (modèles : `file.new.template`) ; `FileTests.New_project_has_one_folio_is_clean_and_titled`, `FileTests.New_project_when_modified_with_yes_saves_first_and_cancel_keeps_everything` |
| Ouvrir un projet | `file.open` | F-01 | partiel | sélecteur de fichier WPF non exercé à l'écran ; `FileTests.Open_corrupt_file_reports_error_keeps_current_project_and_releases_the_lock`, `FileTests.Open_via_command_with_picker_when_modified_asks_and_honours_cancel_and_no` |
| Enregistrer le projet | `file.save` | F-01 | partiel | dialogue WPF non exercé à l'écran ; `FileTests.Save_again_writes_to_the_same_path_without_asking_again`, `FileTests.Save_failure_is_reported_and_leaves_state_unchanged` |
| Enregistrer sous | `file.save.as` | F-01 | partiel | dialogue WPF non exercé à l'écran ; `FileTests.SaveAs_then_open_in_a_new_session_round_trips_the_whole_document` |
| Fermer le projet | `file.close` | F-01 | fait | enregistrement proposé, puis projet vierge ; `SymbolBasesUiTests.Closing_a_project_asks_to_save_and_starts_a_blank_one` |
| Liste des projets récents | (hors registre ; `file.recent.list` non créé) | F-01 | partiel | liste des récents du menu Fichier et Jump List, sans commande au registre ; Jump List non exercée sous Windows ; `FileTests.Recent_projects_are_tracked_persisted_and_feed_the_jump_list`, `ThemeAndShortcutTests.AppSettings_recent_list_is_deduplicated_bounded_and_survives_corruption` |
| Enregistrer une copie | `file.save.copy` | F-01 | partiel | sélecteur de fichier WPF non exercé à l'écran ; ne marque rien « enregistré » ; `SaveCopyTests.D1_copy_reads_back_equal_and_leaves_dirty_flags_journal_and_content_untouched`, `FileCommandsUiTests.Save_copy_writes_the_current_state_and_keeps_path_modified_state_and_lock` |
| Enregistrement automatique | `file.autosave.toggle` | F-01 | partiel | bascule, intervalle (30 à 1 800 s, défaut 60 s) et réglage persistant dans `AppSettings` ; pas de case à cocher dans le menu (commande de bascule) ; `FileCommandsUiTests.D5_toggle_off_stops_writing_deletes_the_session_copy_and_persists_the_setting`, `RecoveryTests` |
| Copies de récupération | `file.recovery.list` | F-01 | fait | toutes les copies listées : ouvrir, supprimer, plus tard ; `RecoveryListUiTests.D6_two_recoverable_copies_are_both_listed_and_later_deletes_nothing`, `RecoveryListUiTests.D6_opening_the_second_copy_loads_it_as_modified_under_its_original_path` |
| Sauvegarde de secours | `file.backup.create` | F-14 | fait | `<nom>.backups` à côté du projet, rotation limitée au motif ; `BackupStoreTests.D3_twelve_backups_with_keep_ten_leave_ten_newest_and_touch_nothing_else`, `FileCommandsUiTests.Backup_create_writes_next_to_the_project_and_rotates_with_the_configured_count` |
| Restaurer une sauvegarde | `file.backup.restore` | F-14 | fait | état courant sauvegardé d'abord (réversible), document « modifié », pile d'annulation vide ; `FileCommandsUiTests.D4_restore_saves_the_current_state_first_then_replaces_the_document_as_modified_with_an_empty_undo_stack`, `FileCommandsUiTests.D4_corrupted_backup_is_refused_and_leaves_document_and_backups_untouched` |
| Exporter en PDF | `file.export.pdf` | F-14 | fait | `PdfExportTests.G6_three_folios_in_folio_size_give_three_pages_with_exact_media_boxes_and_no_image` ; `OutputUiTests.Acceptance_export_lists_edit_file_preview_skip_invalid_apply_undo_page_setup_pdf_dxf_and_print_preview` |
| Exporter les données | `file.export.data` | F-14 | fait | `ListExportTests.G4_xlsx_round_trip_gives_zero_changes_for_every_nature_and_neutralizes_text` |
| Exporter une sélection vers Excel | `file.export.selection` | F-14 | fait | sélection étendue aux équipements, bornes et câbles ; `ExportConfigTests.Selection_expands_to_components_terminals_and_cables_of_the_chosen_objects`, `ExportV6UiTests.Selection_export_keeps_only_the_rows_of_the_chosen_objects` |
| Configurations d'export nommées | `file.export.config.save` | F-14 | fait | `ExportConfigTests.Configs_round_trip_through_settings`, `ExportV6UiTests.Named_configuration_is_saved_in_one_step_run_and_deleted` |
| Exporter avec une configuration | `file.export.config.run` | F-14 | fait | `ExportV6UiTests.Named_configuration_is_saved_in_one_step_run_and_deleted` |
| Supprimer une configuration d'export | `file.export.config.delete` | F-14 | fait | `ExportV6UiTests.Named_configuration_is_saved_in_one_step_run_and_deleted` |
| Importer des données | `file.import.data` | F-14 | fait | `ImportPlannerTests.G1_exact_messages_actions_and_field_changes` ; `ImportServiceTests.Invariant2_apply_is_one_undo_step_undo_restores_exactly_and_redo_replays` ; `TabularReaderHostileTests` (G3) |
| Importer un dessin DXF | `file.import.dxf` | F-14 | partiel | ASCII seulement (lecteur borné sans bibliothèque tierce, refus intégral au-delà des bornes), géométrie inerte sur calques LammeCAD (I20), aperçu puis application en une étape d'annulation ; non pris en charge et comptés : SPLINE, HATCH, SOLID, cotes, espace papier ; fenêtre WPF et aperçu non affichés à l'écran en test ; DxfReaderTests.Line_circle_arc_are_read_with_layer_and_style_groups ; DxfImportPlannerTests.X2_explicit_table_of_expected_entities_and_ignored_counts ; DxfRoundTripTests.X1_export_then_import_gives_equal_shapes_and_texts_and_keeps_the_layers ; DxfReaderHostileTests.X8_ten_thousand_byte_mutations_never_throw_in_the_reader_or_the_planner ; DxfImportServiceTests.X5_apply_is_one_transaction_undo_restores_the_initial_state_and_redo_replays ; DxfImportServiceTests.X6_import_overlapping_pins_changes_neither_potentials_tags_wire_report_nor_verification ; DxfImportRenderTests.X10_fit_import_renders_non_empty_and_stays_inside_the_sheet_inner_area ; DxfImportUiTests.With_options_the_import_is_one_undo_step_and_the_result_is_logged |
| Importer un format de dessin binaire propriétaire | `file.import.binary-drawing` | F-14 | à faire | report (PROGRESS.md P15) : format sous licence non publiquement documenté ; contournement : conversion externe en DXF ASCII puis `file.import.dxf` ; refus par signature avec ce message : DxfReaderHostileTests.X7_binary_dxf_and_proprietary_binary_signatures_give_the_conversion_message |
| Aperçu avant impression | `file.print.preview` | F-14 | fait | `OutputUiTests.Acceptance_export_lists_edit_file_preview_skip_invalid_apply_undo_page_setup_pdf_dxf_and_print_preview` (fenêtre WPF non affichée en test) |
| Imprimer | `file.print` | F-14 | partiel | `OutputUiTests.Paginator_gives_the_right_page_count_sizes_and_a_non_blank_render_without_a_printer` : impression vectorielle non exercée sur une imprimante réelle |
| Mise en page d'impression | `file.page.setup` | F-14 | fait | `PrintLayoutTests.G7_fit_on_a4_landscape_gives_scale_and_centered_offset` ; `PrintServiceTests.Each_settings_change_is_one_undo_step_and_an_identical_value_writes_nothing` |
| Assistant d'import | `file.import.assistant` | F-14 | fait | spec 18 § 8 ; fichier, format, aperçu, rapport, validation ; `ImportAssistantTests` ; fenêtre non vue à l'écran |
| Import d'un projet `.seexpprj` de l'utilisateur | `file.import.assistant` | F-14 | partiel | ADR-0022 ; `SeeProjectConverterTests`, `SeeExpertProjectAdapterTests` ; implantation d'armoire, images et listes générées non reprises ; une seule version du format vérifiée |
| Repérage des câbles origine/destination | `cable.tag.ends` | F-06 | fait | `CableNamingTests.Cables_take_the_tags_of_their_ends_and_stay_unique` |
| Accessoires de bornier automatiques (butées, flasques) | `terminal.accessories` | F-06 | fait | `ProjectExtrasTests.Bom_counts_strip_accessories_once_per_non_empty_strip` |
| Câble blindé / paires torsadées | `cable.properties` | F-06 | fait | `ProjectExtrasServiceTests.Cable_construction_is_kept_unless_given_and_unknown_values_are_refused` |
| Tension nommée par potentiel (+24VDC…) et conflit de tensions | `wire.class.voltage` | F-04 | fait | `ProjectExtrasTests.Named_voltages_follow_the_potential_names_and_two_voltages_on_one_potential_are_reported` |
| Liste d'achat, câbles par localisation, types de câble, carnet de filerie, étiquettes de fil | `report.run` | F-12 | fait | `ReportEngineTests.Wiring_labels_purchase_and_cable_lists_follow_their_definitions` |
| Signataires et dates par folio | `folio.signatures` | F-20 | fait | `ProjectContentTests.Title_block_signatures_take_the_folio_value_before_the_project_value` |
| Documents joints au projet (incorporés au PDF du dossier comme pièces jointes, hors PDF/A) | `file.attachment.add` | F-20 | fait | `ProjectContentPersistenceTests.Attachments_glossary_signatures_and_output_language_round_trip`, `ExportServiceTests.Attached_documents_go_to_the_writer_sorted_by_name_only_when_asked_and_never_in_pdfa`, `PdfNavigationTests.Attached_documents_are_embedded_byte_for_byte_with_unique_sorted_names_and_a_consistent_xref` ; non fusionnés comme pages (QuestPDF 2024.10 sans fusion de PDF) |
| Traduction des textes du projet (CSV, langue de sortie ; textes libres, titres, description) | `file.translation.import` | F-20 | partiel | `ProjectContentTests.Output_language_translates_free_texts_and_folio_title_only_in_outputs` |
| Exporter en XML d'échange | `file.export.xml` | F-14 | fait | `lammecad-exchange` 1 (`docs/formats/lammecad-exchange-1.md`) ; `ImportAssistantTests` ; `XmlDataAdapterTests` |
| Réglages du cartouche (2 modèles intégrés + cartouches du projet) | `titleblock.settings` | F-14 | fait | `FolioDrawingTests.Extended_title_block_adds_a_row_with_drawn_by_and_folio_n_of_N` ; images de référence inchangées |
| Propriétés du projet | `file.project.properties` | F-01 | partiel | une seule fenêtre (champs préfixés « Général » / « Réglages par défaut ») et non deux onglets ; `ProjectCommandsUiTests.Properties_apply_is_one_named_undo_step_and_undo_is_exact` ; `ProjectPropertiesServiceTests.Valid_change_is_one_named_undo_step_and_undo_restores_state` |
| Nouveau projet depuis un modèle | `file.new.template` | F-01 | partiel | fenêtre WPF non exercée à l'écran ; modèles intégrés `iec-a3` et `ansi-b` (formats À VALIDER) ; `ProjectCommandsUiTests.A1_save_as_template_then_create_from_it_replaces_the_document_cleanly` ; `ProjectTemplateStoreTests.A1_save_then_instantiate_gives_same_entities_except_project_id_and_name` |
| Enregistrer comme modèle | `file.template.save` | F-01 | fait | `ProjectCommandsUiTests.Overwrite_asks_confirmation_and_declining_keeps_old_template` ; `ProjectTemplateStoreTests.A4_interrupted_write_keeps_old_template_and_leaves_no_temp_file` |
| Supprimer un modèle | `file.template.delete` | F-01 | fait | `ProjectCommandsUiTests.Delete_template_needs_confirmation` |

## Édition

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Annuler | `edit.undo` | F-02 | partiel | historique non persistant (report P9) ; `EditingTests.Undo_redo_through_registry_commands_follow_document_state` |
| Rétablir | `edit.redo` | F-02 | partiel | historique non persistant (report P9) ; `EditingTests.Undo_redo_through_registry_commands_follow_document_state` |
| Couper | `edit.cut` | F-02 | fait | presse-papiers écrit puis suppression en 1 transaction (ADR-0016) ; `ClipboardServiceTests.A5_cut_then_paste_keeps_the_free_tag_and_two_undos_restore_the_original`, `ClipboardServiceTests.Cut_with_a_failing_clipboard_changes_nothing`, `EditCommandsUiTests.Cut_duplicate_and_paste_in_place_are_single_undo_steps` |
| Copier | `edit.copy` | F-02 | partiel | format `LammeCAD.Fragment.v1` + texte ; objets logiques (bornes, câbles, automates) non copiés, liens perdus comptés ; copie vers d'autres logiciels (DXF/EMF) non faite ; `ClipboardServiceTests.Copy_does_not_change_the_document_and_writes_fragment_and_text`, `ClipboardCodecTests.A1_encode_decode_round_trip_is_lossless` |
| Coller | `edit.paste` | F-02 | partiel | outil de collage (fantôme, R/Maj+R, M) ; presse-papiers Windows non exercé (port en mémoire dans les tests) ; `ClipboardServiceTests.A4_copy_coil_and_two_contacts_pastes_a_new_device_with_a_new_tag_and_undo_restores_exactly`, `ClipboardServiceTests.Copy_paste_undo_restores_the_exact_state`, `ClipboardCodecTests.A3_ten_thousand_byte_mutations_never_crash`, `EditCommandsUiTests.Copy_then_paste_uses_the_paste_tool_one_click_one_step_then_returns_to_selection` |
| Coller en place | `edit.paste.in.place` | F-02 | fait | `ClipboardServiceTests.Paste_in_place_warns_about_exact_overlap_and_off_sheet` |
| Supprimer la sélection | `edit.delete` | F-02 | partiel | suppression de la sélection du folio actif seulement ; `EditingTests.Select_all_and_delete_selection_are_one_undo_step` |
| Tout sélectionner | `edit.select.all` | F-02 | partiel | folio actif seulement ; `EditingTests.Select_all_and_delete_selection_are_one_undo_step` |
| Dupliquer | `edit.duplicate` | F-02 | fait | `ClipboardServiceTests.Duplicate_is_one_transaction_offset_by_two_grid_steps_and_leaves_the_clipboard_alone` |
| Rechercher et remplacer | `edit.find.replace` | F-02 | partiel | aperçu en boîte de confirmation (30 lignes) et non dans une fenêtre dédiée ; `FindReplaceTests.Pathological_pattern_answers_within_a_second_and_bad_patterns_are_refused`, `EditAndReplaceServiceTests.Find_replace_three_texts_and_a_tag_is_one_undo_step_and_refuses_stale_plans`, `EditAndReplaceServiceTests.Find_replace_producing_a_duplicate_tag_refuses_that_row_and_applies_the_others`, `EditCommandsUiTests.Find_replace_previews_then_applies_in_one_step` |
| Renommer l'élément | `edit.rename` | F-02 | fait | équipement, texte, folio ; fil → `wire.number.manual` ; `EditCommandsUiTests.F2_renames_the_folio_without_selection_and_the_text_of_a_selected_text`, `DailyCommandsUiTests.F2_on_a_wire_runs_the_manual_wire_number_on_the_potential` |
| Inverser la sélection | `edit.select.invert` | F-02 | fait | `EditAndReplaceServiceTests.Invert_selection_twice_is_identity_and_skips_generated_content`, `EditCommandsUiTests.Invert_selection_twice_restores_it_without_transaction` |

## Affichage

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Zoom avant | `view.zoom.in` | F-02 | partiel | commande exécutée en test sans assertion sur la caméra ; molette non exercée ; `EditingTests.Rendering_a_folio_to_an_offscreen_bitmap_uses_theme_and_stores_view_size` |
| Zoom arrière | `view.zoom.out` | F-02 | partiel | commande exécutée en test sans assertion sur la caméra ; molette non exercée ; `EditingTests.Rendering_a_folio_to_an_offscreen_bitmap_uses_theme_and_stores_view_size` |
| Ajuster à la feuille | `view.zoom.fit` | F-02 | partiel | commande exécutée en test sans assertion sur la caméra ; `EditingTests.Rendering_a_folio_to_an_offscreen_bitmap_uses_theme_and_stores_view_size` |
| Afficher / masquer la grille | `view.grid.toggle` | F-02 | fait | F7, état de vue persistant (`UiSettings`) ; `ViewTogglesRenderTests.Grid_is_absent_when_disabled`, `EditCommandsUiTests.View_toggles_are_view_state_persisted_outside_the_document` |
| Accrochage à la grille | `view.snap.toggle` | F-02 | fait | F9, grille seule (broches et extrémités restent accrochées), « ACCR. » en barre d'état ; `EditCommandsUiTests.View_toggles_are_view_state_persisted_outside_the_document` |
| Règles graduées | `view.rulers.toggle` | F-02 | fait | Ctrl+R, règles haut/gauche hors cache de contenu ; `ViewTogglesRenderTests.Rulers_are_drawn_on_top_and_left_only_when_enabled` |
| Panneau des calques | `view.layers.panel` | F-17 | partiel | grille nom / visible / verrouillé / couleur / nombre (bascule = 1 transaction) ; fenêtre WPF et disposition AvalonDock non vérifiées à l'écran ; `LayerCommandsUiTests.Panel_toggles_are_one_transaction_each_and_hiding_purges_the_selection` ; `LayerRenderTests.E1_hidden_layer_is_absent_from_screen_and_paper_and_undo_restores_bytes` |
| Nouveau calque | `layer.new` | F-17 | fait | noms 1-64 car., `VC_` et `gen.` réservés, « 0 » indestructible ; `LayerPlanTests.Define_refuses_bad_names` ; `LayerCommandsUiTests.Refusals_warn_and_write_no_changeset` |
| Renommer le calque | `layer.rename` | F-17 | fait | 1 transaction, toutes les entités suivent, pas de fusion ; `LayerServiceTests.E3_rename_is_one_transaction_and_refused_to_existing_name_without_changeset` |
| Supprimer le calque | `layer.delete` | F-17 | fait | réaffectation puis retrait de la définition, undo exact ; `LayerServiceTests.E4_delete_with_reassignment_then_undo_restores_exactly` |
| Affecter au calque | `layer.assign` | F-17 | fait | contenu généré refusé, idempotent ; `LayerPlanTests.Assign_moves_entities_ignores_already_there_and_refuses_generated` ; `LayerCommandsUiTests.New_rename_assign_current_delete_each_write_one_undo_step_and_the_panel_follows` |
| Définir le calque courant | `layer.current` | F-17 | fait | outils fil, symbole, formes, texte créent sur le calque courant ; `LayerServiceTests.E10_drawing_tools_create_on_the_current_layer` |
| Afficher / masquer les barres d'outils | `view.toolbar.toggle` | F-17 | fait | barre du haut masquable, choix mémorisé dans ui.json ; HelpAndEnvironmentUiTests.Toolbar_refresh_settings_sections_units_and_drawing_standard |
| Plein écran | `view.fullscreen` | F-17 | fait | F11, recouvre la barre des tâches ; `SymbolBasesUiTests.F11_covers_the_screen_and_gives_the_window_back` |
| Rafraîchir l'affichage | `view.refresh` | F-17 | fait | F5 : potentiels et renvois recalculés, folios redessinés, rien d'écrit ; HelpAndEnvironmentUiTests.Toolbar_refresh_settings_sections_units_and_drawing_standard |
| Fenêtre « Apparence » (Interface / Folio / Thèmes, aperçu en direct) | `appearance.open` | F-17 | fait | spec 17 L6-d ; Ctrl+Maj+, ; aperçu sans écriture, Annuler exact ; `AppearanceViewModelTests.Cancel_restores_exactly_the_previous_state_and_writes_nothing` ; `AppearanceViewModelTests.Open_command_asks_the_ui_for_the_window_and_its_shortcut_is_free` ; `AppearanceWindowShotsTests.ThemeAudit_stays_green_on_every_tab_and_after_live_changes` ; non vu à l'écran |
| Thème de l'interface (clair / sombre / noir et blanc / contraste élevé / système) | `appearance.interface.set` | F-17 | fait | spec 17 L6-a ; hors document et hors annulation ; `FolioAppearanceTests.Interface_set_mono_gives_black_and_white_interface_and_sheet_and_is_persisted` ; `FolioAppearanceTests.A4_appearance_commands_write_no_changeset_and_do_not_touch_revision_or_undo` ; fenêtre « Apparence » : L6-d |
| Thème du folio (suivre / palettes prédéfinies) | `appearance.folio.set` | F-17 | fait | `FolioAppearanceTests.Folio_set_applies_a_preset_independent_of_the_interface_and_follow_goes_back` ; références `folio-mono-*.png` |
| Couleur du folio (rôle + #RRGGBB) | `appearance.folio.color` | F-17 | fait | refus < 1,5:1, avertissement au-dessous du seuil ; `FolioAppearanceTests.Folio_color_refuses_invisible_drawing_with_nothing_changed_and_warns_on_weak_contrast` |
| Réinitialiser l'apparence | `appearance.reset` | F-17 | fait | `FolioAppearanceTests.Reset_asks_for_confirmation_then_goes_back_to_default_light` |
| Enregistrer le thème | `appearance.theme.save` | F-17 | fait | spec 17 L6-c ; dossier `themes` à côté de `ui.json`, nom de fichier dérivé, suffixe « (2) » ; `AppearanceThemeCommandsTests.Save_stores_the_current_appearance_under_the_given_name_without_touching_it` ; `ThemeStoreTests.File_name_is_derived_from_the_name_never_the_given_text_and_is_canonical` |
| Appliquer un thème | `appearance.theme.apply` | F-17 | fait | intégrés (Clair, Sombre, Noir et blanc, Contraste élevé, Système) et enregistrés ; remplace interface et folio ; `AppearanceThemeCommandsTests.Apply_a_saved_theme_gives_exactly_its_appearance_and_raises_the_theme_change` |
| Importer un thème (.vctheme) | `appearance.theme.import` | F-17 | fait | entrée non fiable, refus intégral, copie canonique ; `ThemeFileCodecTests.Ten_thousand_byte_mutations_are_refused_or_valid_never_throw_and_never_take_200_ms` ; `AppearanceThemeCommandsTests.A_refused_import_shows_the_rule_and_changes_neither_the_appearance_nor_the_folder` ; `ThemeStoreTests.Import_stores_a_normalised_copy_never_the_source_file_as_is` |
| Exporter le thème (.vctheme) | `appearance.theme.export` | F-17 | fait | réécriture canonique atomique ; `AppearanceThemeCommandsTests.Export_writes_the_canonical_file_to_the_chosen_path_and_the_exported_file_can_be_imported_back` ; `ThemeStoreTests.An_interrupted_export_leaves_the_previous_file_intact_without_temporary_files` |
| Supprimer un thème | `appearance.theme.delete` | F-17 | fait | confirmation, intégrés non supprimables ; `AppearanceThemeCommandsTests.Delete_asks_for_confirmation_removes_the_saved_theme_and_refuses_builtin_ones` ; fenêtre « Apparence » : L6-d |
| Déplacer la vue | (hors registre ; `view.pan` non créé) | F-02 | partiel | geste du canevas (clic molette ou Espace + clic gauche), sans commande au registre ; geste non exercé ; cache de pan L1 (`FolioRasterCacheTests`) non branché dans `FolioCanvas` |

## Insertion

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Insérer un symbole | `symbol.insert` | F-03 | partiel | outil d'insertion ; sans clé, ouvre la bibliothèque ; `EditingTests.Insert_symbol_needs_a_known_key_otherwise_it_shows_the_library`, `InsertSymbolToolTests` |
| Parcourir la bibliothèque de symboles | (hors registre ; `symbol.library.browse` non créé) | F-03 | partiel | panneau Bibliothèque (affiché aussi par `symbol.insert` sans clé), sans commande dédiée ; panneau non exercé à l'écran ; `EditingTests.Insert_symbol_needs_a_known_key_otherwise_it_shows_the_library` |
| Remplacer un symbole | `symbol.replace` | F-03 | fait | choix par le dessin (`SymbolBasesUiTests.The_picker_offers_compatible_symbols_first_and_searches_without_accents`), menu Composants et clic droit ; `EditAndReplaceServiceTests.Replacing_no_by_nc_of_same_pinout_keeps_wires_tag_component_and_undo_is_exact`, `EditAndReplaceServiceTests.Moved_pin_drags_its_wire_and_missing_connected_pin_is_refused_or_detached_when_forced`, `FindReplaceTests.Symbol_replace_plan_keeps_identity_refuses_missing_connected_pins_and_role_family_change` |
| Créer un symbole (éditeur de symboles) | `symbol.editor.new` | F-03 | fait | fenêtre d'édition (outils, grille 1/5 mm, aimantation, propriétés, métadonnées, anomalies cliquables), broches sur la grille de 5 mm ; textes d'attribut non positionnables (spec 21 § 8) ; `SymbolEditorUiTests.A_symbol_drawn_with_the_mouse_is_saved_and_appears_in_the_library_and_quick_search`, `SymbolEditorModelTests.Adding_moving_and_deleting_primitives_and_pins_is_undone_and_redone_exactly` |
| Modifier une copie d'un symbole | `symbol.editor.copy` | F-03 | fait | copie `user.*` d'un symbole livré ou utilisateur, le livré n'est jamais remplacé ; `SymbolEditorUiTests.A_copy_of_a_shipped_symbol_is_saved_under_user_and_never_replaces_the_shipped_one` |
| Modifier un symbole utilisateur | `symbol.editor.edit` | F-03 | fait | occurrences mises à jour après question ; refus listé si une broche raccordée disparaît ou bouge sous un fil ; `SymbolEditorUiTests.Updating_a_used_user_symbol_keeps_connections_or_is_refused_with_the_wires_listed`, `SymbolEditorModelTests.Updating_keeps_connections_when_connected_pins_stay_and_refuses_when_one_disappears_or_moves` |
| Importer / exporter / supprimer des symboles utilisateur | `symbol.user.import` (`symbol.user.export`, `symbol.user.delete`) | F-03 | fait | `.vsym` ou lot `.json` tout ou rien, fichiers non fiables bornés ; suppression refusée si utilisé ; `UserSymbolStoreTests.Batch_import_is_all_or_nothing_and_export_round_trips`, `SymbolEditorUiTests.Export_import_and_delete_user_symbols` |
| Bases par projet (symboles, blocs, macros) | `symbol.bases` | F-03 | fait | bases livrées, personnelle, créées, partagées ; choix et priorité par projet, comparaison, copie ; `SymbolBasesUiTests.Active_bases_decide_which_symbols_are_offered_and_undo_restores_them`, `BaseContentUiTests.New_blocks_and_macros_go_to_the_working_base_and_follow_the_active_bases` |
| Variantes du projet | `variant.manage` | F-21 | fait | `VariantsUiTests.The_window_creates_duplicates_activates_compares_and_deletes`, `VariantOutputTests.Bom_and_comparison_follow_the_active_variant` |
| Choisir la variante active | `variant.activate` | F-21 | fait | `VariantsUiTests.The_real_window_and_the_status_menu_are_built`, `VariantRenderTests.Absent_items_are_dimmed_on_screen_and_missing_from_previews` |
| Présence dans les variantes | `variant.assign` | F-21 | fait | `VariantsUiTests.Presence_and_own_equipment_are_set_from_the_selection_or_the_folio` |
| Matériel propre à une variante | `variant.article` | F-21 | fait | `VariantsUiTests.Presence_and_own_equipment_are_set_from_the_selection_or_the_folio` |
| Enregistrer une variante en projet séparé | `variant.extract` | F-21 | fait | `VariantsUiTests.A_variant_is_saved_as_a_plain_project` |
| Modifier le dessin d'un symbole posé | `symbol.edit.drawing` | F-03 | fait | ce projet seulement ou une base, une ou toutes les occurrences ; `SymbolBasesUiTests.A_shipped_symbol_redrawn_from_the_folio_changes_only_this_project` |
| Mettre à jour les symboles du projet | `symbol.project.update` | F-03 | fait | après confirmation, broche raccordée changée = symbole gardé ; `SymbolBasesUiTests.Project_symbols_are_updated_from_the_base_on_request` |
| Lien d'un élément | `component.link.set` (`component.link.open`) | F-09 | fait | http(s) ou document, jamais un programme ; `SymbolBasesUiTests.A_link_is_stored_opened_and_removed_and_programs_are_refused` |
| Renuméroter à partir d'un folio | `folio.renumber.from` | F-20 | fait | premier numéro et pas ; `SymbolBasesAndLinksTests.Renumbering_from_a_folio_keeps_the_previous_ones_and_turns_automatic_numbering_off` |
| Dessiner un fil | `draw.wire` | F-04 | partiel | fil orthogonal ; fils en T sur un fil retenu ne suivent pas (PROGRESS.md P3) ; `EditingTests.Pointer_events_drive_the_wire_tool_end_to_end_and_potentials_follow`, `WireToolTests` |
| Dessiner un bus | `draw.bus` | F-04 | fait | tracé épais orthogonal + nom, une étape ; graphique seulement (aucun potentiel joint : renvois de même label) ; DrawToolTests.BusTool_draws_a_thick_orthogonal_polyline_with_its_name_in_one_undo_step_and_joins_no_potential |
| Dessiner une polyligne | `draw.polyline` | F-02 | partiel | pas d'édition des sommets après création ; `DrawToolTests.PolylineTool_enter_commits_escape_cancels`, `EditingTests.Tool_commands_switch_the_active_tool_and_escape_returns_to_selection` |
| Insérer un texte | `draw.text` | F-02 | partiel | outil Texte (raccourci T) ; pas de commande `text.insert` ; `DrawToolTests.TextTool_uses_prompt_style_and_snap`, `EditingTests.Tool_commands_switch_the_active_tool_and_escape_returns_to_selection` |
| Affecter un cartouche aux folios | `titleblock.insert` | F-13 | fait | `TitleBlockCommandsUiTests.Dialogs_drive_assign_variables_export_and_delete` ; `TitleBlockRenderTests.B1_folio_extended_equals_project_extended_and_differs_from_standard` |
| Variables du cartouche (projet / folio) | `titleblock.variables` | F-13 | fait | `TitleBlockCommandsUiTests.Dialogs_drive_assign_variables_export_and_delete` ; `TitleBlockServiceTests.B2_variables_project_and_folio_one_undo_step_each` |
| Importer un cartouche | `titleblock.import` | F-14 | fait | `TitleBlockCommandsUiTests.Import_of_hostile_files_is_refused_with_a_message_and_no_change` ; `TitleBlockCodecTests.B4_ten_thousand_mutations_never_throw` |
| Exporter le cartouche | `titleblock.export` | F-14 | fait | `TitleBlockCommandsUiTests.Import_assign_variables_export_delete_cycle_through_commands` ; `TitleBlockCodecTests.B8_export_then_import_is_equal` |
| Supprimer un cartouche du projet | `titleblock.delete` | F-14 | fait | `TitleBlockServiceTests.B5_delete_referenced_definition_is_refused_listing_folios` |
| Créer un bloc | `block.create` | F-13 | fait | bloc = fragment ADR-0016 de la sélection dans la bibliothèque utilisateur (`.vblock`), liens logiques perdus comptés ; `BlockServiceTests.C4_block_with_a_terminal_linked_symbol_is_created_with_counted_lost_links_and_insertion_adds_no_terminal_level` ; `BlockCommandsUiTests.Create_writes_a_vblock_without_touching_the_project_and_lists_it_in_the_library` |
| Insérer un bloc | `block.insert` | F-13 | partiel | outil de collage (fantôme, R, M), 1 clic = 1 transaction, repérage I3 ; sans nom, fenêtre de bibliothèque avec aperçu Skia (fenêtre WPF non affichée en test) ; `BlockServiceTests.C3_inserting_twice_gives_K2_then_K3_with_no_duplicated_tag` ; `BlockCommandsUiTests.Insert_uses_the_paste_tool_one_click_one_undo_step_named_after_the_block` |
| Bibliothèque de blocs (renommer, supprimer, importer, exporter) | `block.library` | F-13 | fait | `BlockLibraryStoreTests.C6_two_files_with_the_same_name_list_only_one_and_journal_the_other` ; `BlockLibraryStoreTests.C7_interrupted_write_keeps_the_old_file_and_leaves_no_temporary_file` ; `BlockCodecTests.C5_ten_thousand_byte_mutations_never_throw` ; `BlockCommandsUiTests.Library_renames_deletes_imports_and_exports_with_refusals_as_warnings` |
| Enregistrer une macro | `macro.record` | F-13 | fait | commandes de premier niveau notées avec leur paramètre simple, fichier lammecad-commands/1 ; HelpAndEnvironmentUiTests.Commands_are_recorded_saved_then_replayed_from_the_file_after_confirmation |
| Exécuter une macro | `macro.run` | F-13 | fait | fichier validé (format, taille, commandes connues, sans récursion) puis liste confirmée avant exécution ; HelpAndEnvironmentUiTests.Commands_are_recorded_saved_then_replayed_from_the_file_after_confirmation |
| Créer une macro (schéma type) | `macro.create` | F-13 | fait | sélection → `.vmacro` (fragment + borniers, bornes, câbles, âmes, articles, variables `{{NOM}}`, point d'insertion), aussi dans la mini-barre de la sélection ; `MacroServiceTests.Create_from_selection_carries_terminals_cables_articles_and_detected_variables_without_touching_the_document` ; `MacroCommandsUiTests.Create_edit_rename_export_import_and_delete_a_user_macro_while_starters_stay_read_only` |
| Insérer une macro | `macro.insert` | F-13 | fait | Ctrl+Maj+M ; fantôme, R / Maj+R / M, 1 clic ou 1 dépôt = 1 transaction, repères libres du projet, bornier fusionné, câble renuméroté, variables ; 6 macros de départ ; `MacroServiceTests.Two_insertions_never_collide_and_terminals_continue_in_the_same_strip` ; `MacroServiceTests.Potentials_match_an_equivalent_manual_drawing` ; `MacroCommandsUiTests.Insert_with_values_poses_the_macro_in_one_click_and_one_undo_step` ; `MacroRenderTests.Folio_with_two_motor_starters_has_coherent_tags_terminal_numbers_cable_labels_and_clear_wire_numbers` |
| Modifier une macro | `macro.edit` | F-13 | fait | catégorie, description, renumérotation, libellés et défauts des variables ; `MacroCommandsUiTests.Create_edit_rename_export_import_and_delete_a_user_macro_while_starters_stay_read_only` |
| Renommer une macro | `macro.rename` | F-13 | fait | `MacroLibraryStoreTests.Rename_replace_delete_export_and_import` |
| Supprimer une macro | `macro.delete` | F-13 | fait | macros de départ en lecture seule ; `MacroCommandsUiTests.Create_edit_rename_export_import_and_delete_a_user_macro_while_starters_stay_read_only` |
| Importer des macros | `macro.import` | F-13 | fait | fichier non fiable : `MacroCodecTests.Ten_thousand_byte_mutations_never_throw` ; `MacroLibraryStoreTests.Hostile_files_are_skipped_and_logged_and_import_refuses_them` |
| Générer des folios depuis un tableau | `folio.generate.table` | F-13 | fait | Excel/CSV, une ligne = une macro paramétrée (colonne « macro », colonnes = variables), placement automatique, aperçu, une étape d'annulation ; `FolioGenerationServiceTests.Apply_creates_folios_and_distinct_tags_in_one_undo_step` ; `FolioGenerationUiTests.Csv_generation_asks_confirmation_and_is_one_undo_step` |
| Générer le dossier / Mettre à jour le dossier | `report.dossier.generate` | F-08 | fait | page de garde, sommaire, folios de fin, classement par section et numérotation 1…n en UNE étape d'annulation ; `DossierServiceTests.Generate_builds_the_whole_dossier_in_one_undo_step_in_dossier_order` ; `DossierUiTests.Generate_dossier_is_one_undo_step_then_update_becomes_available_and_is_idempotent` |
| Gérer les folios : insérer avant/après, dupliquer, monter/descendre | `folio.duplicate` | F-20 | fait | une étape d'annulation, états exacts ; glisser-déposer dans l'arbre non fait ; `FolioServiceTests.Duplicate_copies_format_properties_and_content_with_new_identity_in_one_undo_step` ; `DossierUiTests.Insert_duplicate_and_move_are_single_undo_steps_on_the_active_folio` |
| Section et numéro affiché du folio | `folio.section.set` | F-20 | fait | sections intégrées ou libres, préfixe/chiffres/indice/numéro libre, mode libre ou automatique ; `FolioServiceTests.Section_and_number_are_validated_and_undoable` ; `DossierUiTests.Project_properties_numbering_is_stored_and_shown_in_titles_and_the_cartouche` |
| Exporter une macro | `macro.export` | F-13 | fait | écriture atomique ; `MacroLibraryStoreTests.Interrupted_write_keeps_the_old_file_byte_identical` |
| Variantes, filtres et points d'option d'une macro | `macro.smart.edit` | F-13 | fait | famille, filtres, points d'option validés, hors empreinte ; `SmartMacroTests.Family_filters_and_option_points_do_not_change_the_fingerprint`, `SmartMacroUiTests.Smart_properties_are_saved_and_the_filter_restricts_the_library` |
| Filtrer les macros proposées | `macro.filter` | F-13 | fait | `SmartMacroUiTests.Smart_properties_are_saved_and_the_filter_restricts_the_library` |
| Changer de variante d'une macro posée | `macro.variant` | F-13 | fait | une étape, repères de même clé conservés ; `SmartMacroUiTests.Changing_variant_replaces_the_occurrence_in_one_undo_step_and_keeps_tags` |
| Poser une sous-macro sur un point d'option | `macro.option.fill` | F-13 | fait | position suivant miroir et rotation ; `SmartMacroTests.Option_position_follows_mirror_rotation_and_offset_like_the_content`, `SmartMacroUiTests.An_option_point_receives_a_filtered_sub_macro_at_its_position` |
| Générer un projet depuis une description XML (options standard / choisies) | `project.recipe.run` | F-13 | fait | groupes, folios, macros, sous-macros sur points d'option, filtre d'options, une étape ; `ProjectRecipeTests.Filtering_keeps_standard_and_chosen_options_only`, `ProjectRecipeUiTests.Template_generates_standard_only_or_with_the_option_in_one_undo_step` |
| Modèle de description XML de projet | `project.recipe.template` | F-13 | fait | `ProjectRecipeTests.Written_xml_reads_back_the_same_recipe` |

## Composants

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Modifier les propriétés du composant | `component.edit.properties` | F-05 | partiel | Alt+Entrée ; repère, code fonction, article, aspects « = » « + » ; multi-sélection « (divers) » ; manque : sélecteur de catalogue dans la fenêtre (article saisi), code fonction refusé sur un équipement sans composant ; `DailyWireAndComponentTests.Properties_read_mixed_values_and_write_only_changed_fields_in_one_step`, `DailyWireAndComponentTests.Properties_refusals_leave_no_changeset`, `DailyCommandsUiTests.Component_properties_and_tag_assign_through_the_forms` |
| Affecter un repère | `component.tag.assign` | F-05 | fait | `DailyWireAndComponentTests.Tag_assign_attaches_a_contact_to_K1_cross_references_include_it_and_undo_restores_the_old_component`, `DailyCommandsUiTests.Component_properties_and_tag_assign_through_the_forms` |
| Remplacer le composant | `component.replace` | F-09 | fait | `EditAndReplaceServiceTests.Component_replace_is_one_transaction_and_lists_refusals` |
| Pivoter le composant | `edit.rotate` (`component.rotate`, `edit.rotate.ccw`, `edit.mirror`) | F-05 | fait | R / Maj+R / M, fils élastiques ; `EditAndReplaceServiceTests.Four_rotations_and_two_mirrors_are_identity_in_four_and_two_undo_steps`, `EditAndReplaceServiceTests.Rotating_a_symbol_tied_by_two_unselected_wires_keeps_the_potential_partition`, `EditCommandsUiTests.R_and_M_transform_the_selection_with_the_select_tool_and_go_to_the_active_tool_otherwise` |
| Rechercher un composant | `window.data.explorer` (`component.search`) | F-09 | partiel | recherche dans l'explorateur de données ; ReportsUiTests.Explorer_lists_search_sort_and_open_rows_without_drawing |
| Lier au catalogue fabricant | `component.article.assign` (`component.catalog.link`) | F-09 | partiel | `component.article.assign` (sélection, via plan en masse) ; manque : lien vers la fiche technique depuis la grille ; ReportsUiTests.Assign_article_to_the_selected_object_is_one_undo_step_with_warnings_and_cancel |
| Modifier les attributs | `component.attribute.edit` | F-05 | fait | grille clé/valeur composant + symbole, clés réservées protégées ; `DailyWireAndComponentTests.Attributes_grid_writes_component_and_symbol_in_one_step_and_keeps_reserved_keys`, `DailyCommandsUiTests.Attribute_grid_view_model_validates_then_applies_in_one_step`, `WireDailyTests.Attribute_grid_validation_reports_the_first_bad_row` |
| Réinitialiser la numérotation | `component.number.reset` | F-05 | fait | repères non verrouillés renumérotés depuis le début après confirmation, une étape ; HelpAndEnvironmentUiTests.Numbering_reset_renumbers_unlocked_tags_after_confirmation_in_one_undo_step |
| Ouvrir la fiche technique | `component.datasheet.open` | F-09 | fait | adresse http(s) de l'article affecté ; `SymbolBasesUiTests.Datasheet_of_the_article_opens_in_the_browser` |
| Lister les composants du projet | `window.data.explorer` (`component.list`) | F-09 | partiel | explorateur de données (`window.data.explorer`), liste des composants ; ReportsUiTests.Explorer_lists_search_sort_and_open_rows_without_drawing |

## Fils/Câbles

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Repérage automatique des fils | `wire.number.auto` | F-04 | fait | `TaggingUiTests.Acceptance_P4_two_folios_coil_and_three_contacts_tag_crossrefs_wire_numbers_undo_redo` |
| Repérage manuel d'un fil | `wire.number.manual` | F-04 | fait | numéro porté par le potentiel, verrouillé ; `WireDailyTests.Manual_number_is_written_and_locked_on_every_wire_of_the_potential`, `WireDailyTests.Automatic_numbering_never_changes_a_locked_number`, `DailyWireAndComponentTests.Manual_number_locked_elsewhere_is_refused_without_changeset` |
| Créer un câble | `cable.new` (`cable.create`) | F-06 | partiel | commande `cable.new` ; ElectricalUiTests |
| Propriétés du câble | `cable.properties` | F-06 | fait | `DailyWireAndComponentTests.Cable_properties_are_validated_then_written_in_one_step`, `DailyCommandsUiTests.Cable_properties_form_and_goto_related` |
| Affecter un fil à un câble | `cable.wire.assign` | F-06 | fait | un potentiel = une âme, PE sur âme vert-jaune, refus intégral, idempotence ; `CableAssignmentTests.C1_pe_goes_on_the_green_yellow_core_and_other_potentials_follow_the_drawing_order`, `CableAssignmentServiceTests.C4_confirmed_release_frees_the_old_core_in_the_same_transaction`, `CableCommandsUiTests.Assign_wires_through_the_registry_is_one_undo_step_and_exact` |
| Affecter les âmes dans l'ordre des indices (simple) | `cable.assign-cores` | F-06 | partiel | commande conservée, ordre des indices sans règle de couleur ni de potentiel (voir `cable.wire.assign`) ; ElectricalUiTests |
| Libérer des âmes | `cable.wire.unassign` | F-06 | fait | `CableAssignmentServiceTests.Unassign_releases_the_cores_in_one_step_and_is_idempotent`, `CableCommandsUiTests.Unassign_frees_all_cores_or_the_selected_core_in_one_step` |
| Liste des conducteurs d'un câble | `cable.conductors.report` | F-06 | partiel | liste dans le journal + export CSV ; manque : fenêtre en grille dédiée ; `ConductorListTests.C6_golden_list_has_two_used_one_spare_and_one_missing_core`, `CableCommandsUiTests.Conductor_report_fills_the_list_logs_it_and_exports_a_csv` |
| Affecter une couleur de fil | `wire.color.assign` | F-06 | partiel | `Wire.Color` IEC 60757, fils ou tout le potentiel, règle `cable.wire-protective-color` ; manque : couleur rendue dans le trait (report spec 13 § 8) ; `DailyWireAndComponentTests.Color_assign_on_wires_or_whole_potential_with_green_yellow_warning`, `WireDailyTests.Green_yellow_wire_outside_the_pe_potential_is_a_verification_warning`, `WireColorPersistenceTests` |
| Calculer la longueur des fils | `wire.length.calc` | F-06 | partiel | estimation indicative (Manhattan entre centres d'implantation + réserve 150 mm par extrémité), jamais stockée ; manque : goulottes et cheminements, faces différentes ; `WireLengthsTests.Golden_three_lines_computed_by_hand`, `DailyCommandsUiTests.Wire_length_calc_logs_disclaimer_assumptions_and_rows_without_storing_anything` |
| Suivre un fil (tracé) | `wire.trace` | F-04 | fait | surbrillance tous folios (calque d'interaction), liste au journal, Échap efface ; `WireTraceRenderTests.Traced_members_are_highlighted_and_other_entities_are_unchanged`, `DailyCommandsUiTests.Wire_break_tool_trace_and_escape` |
| Couper un fil en deux | `wire.break` | F-04 | fait | outil ; Maj+clic : avec écart ; `WireDailyTests.Break_without_gap_keeps_the_potential_partition_and_copies_the_values`, `DailyWireAndComponentTests.Break_then_undo_restores_the_identical_state`, `DailyWireAndComponentTests.Break_tool_cuts_at_the_projected_click_and_shift_adds_a_gap` |
| Liste des câbles | `cable.list.report` | F-06 | fait | ouvre le modèle `cables` de `report.run` ; `CableCommandsUiTests.Cable_list_opens_the_cables_report_template` |

## Borniers/Connecteurs

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Générer une réglette de bornes | `terminal.strip.generate` | F-06 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Ajouter une borne | `terminal.add` | F-06 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Numérotation automatique des bornes | `terminal.number.auto` | F-06 | partiel | portée bornier par paramètre explicite (`AutoNumberArgs`) ; sans paramètre : tout le projet (pas de choix interactif de portée) ; `TerminalEditPlanTests` (A5, FsCheck), `TerminalCommandsUiTests.Scoped_auto_numbering_with_a_strip_argument_leaves_the_other_strip_alone`, ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Ajouter un pont entre bornes | `terminal.bridge.add` | F-06 | fait | label « P1 »… par défaut, refus (chevauchement, réserve, PE/non PE, borne déjà pontée) sans ChangeSet (ADR-0017) ; `TerminalEditPlanTests.A1_bridge_on_three_terminals_changes_three_and_takes_the_first_free_label`, `TerminalCommandsTests.A1_bridge_is_one_named_undo_step_and_undo_restores_the_initial_state`, `TerminalCommandsUiTests.Bridge_add_and_remove_are_single_named_exact_undo_steps` |
| Retirer un pont | `terminal.bridge.remove` | F-06 | fait | `TerminalEditPlanTests.Bridge_remove_clears_every_level_with_the_label_and_refuses_an_unknown_one`, `TerminalCommandsUiTests.Bridge_add_and_remove_are_single_named_exact_undo_steps` |
| Ajouter un cavalier | `terminal.jumper.add` | F-06 | fait | liaison documentée entre niveaux quelconques d'un bornier, ne joint pas les potentiels (`JumperJoinsPotentials` signalé) ; cavaliers non dessinés sur les folios générés (report) ; `TerminalEditPlanTests.A3_jumper_between_two_potentials_is_applied_and_reports_it_while_a_dry_one_does_not`, `TerminalCommandsUiTests.Jumper_add_and_remove_are_single_named_exact_undo_steps` |
| Retirer un cavalier | `terminal.jumper.remove` | F-06 | fait | `TerminalEditPlanTests.Jumper_rules_one_member_pe_mix_level_already_taken_and_overlap_allowed`, `TerminalCommandsUiTests.Jumper_add_and_remove_are_single_named_exact_undo_steps` |
| Réordonner les bornes | `terminal.reorder` | F-06 | fait | `Order` = 10 × rang, ordre figé (ADR-0017) ; formulaire monter/descendre/rang pour une borne (déplacement de plusieurs bornes par paramètre seulement) ; `TerminalEditPlanTests.A4_move_puts_the_terminal_first_with_orders_10_20_and_keeps_numbers`, `TerminalEditPlanTests.A4_move_that_breaks_a_bridge_is_refused_unless_it_is_dropped_and_listed`, `TerminalCommandsUiTests.Reorder_is_one_step_and_a_bridge_breaking_move_is_refused_with_the_bridges_listed` |
| Vue schéma des bornes | `terminal.diagram.view` | F-06 | fait | folio du bornier mis à jour si besoin puis affiché ; ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Créer un connecteur | `connector.create` | F-06 | fait | repère unique parmi les borniers, genre, 1 à 1 000 broches nommées et verrouillées ; `ConnectorServiceTests.Create_is_one_named_undo_step_and_makes_locked_named_pins`, `ConnectorCommandsUiTests.Create_is_one_named_exact_undo_step_and_through_the_form_too` |
| Affecter une broche de connecteur | `connector.pin.assign` | F-06 | fait | niveau 1 de la broche lié au symbole sélectionné ; `ConnectorServiceTests.AssignPin_links_level_one_in_one_step_clears_with_null_and_refuses_non_connector_pins_and_unknown_symbols`, `ConnectorCommandsUiTests.Pin_assign_links_level_one_in_one_exact_step_and_refuses_a_non_connector_pin` |
| Apparier les connecteurs | `connector.mate` | F-06 | fait | `MateId` symétrique écrit en une transaction, ancien partenaire libéré, mâle/mâle et femelle/femelle refusés, None/Male autorisé (ADR-0017) ; appariements non dessinés (report) ; `ConnectorMatingTests.B1_mate_male_female_updates_both_connectors_symmetrically`, `ConnectorMatingTests.B2_mating_elsewhere_releases_the_former_partner_in_the_same_plan_and_lists_it`, `ConnectorMatingTests` et `ConnectorServiceTests` (B3, FsCheck : symétrie sous toute suite de Mate/Unmate/suppression/undo/redo), `ConnectorCommandsUiTests.Mate_and_unmate_are_single_named_exact_undo_steps_and_keep_the_symmetry` |
| Désapparier les connecteurs | `connector.unmate` | F-06 | fait | `ConnectorMatingTests.Unmate_clears_both_sides_and_is_empty_when_unmated_and_refused_when_unknown`, `ConnectorCommandsUiTests.Mate_and_unmate_are_single_named_exact_undo_steps_and_keep_the_symmetry` |
| Liste de connexions des connecteurs | `connector.connections.report` | F-06 | partiel | journal et export CSV/Excel (pas de fenêtre en grille) ; broches homologues par nom, cibles et fils ; `ConnectorMatingTests.B5_golden_connection_list_x10_123_with_x11_124_gives_two_matched_pins_and_two_unmatched`, `ConnectorMatingTests.B6_positive_wire_numbers_differ_on_the_two_sides`, `ConnectorCommandsUiTests.Connection_list_writes_no_change_set_and_exports_to_csv` |
| Liste des bornes | `terminal.strip.report` | F-06 | fait | plan de bornes (une ligne par borne et niveau, côtés A/B, fils, câbles), journal et export CSV/Excel, aucune transaction ; `TerminalStripReportTests.A6_golden_strip_plan`, `TerminalCommandsUiTests.Strip_report_and_check_write_no_change_set_and_the_report_exports_to_csv` |
| Contrôler la cohérence des bornes | `terminal.check` | F-06 | fait | symbole de borne non désigné, borne PE ↔ potentiel PE (À VALIDER), repère affiché périmé, cavaliers ; rapport seul ; `TerminalCoherenceTests.T1_terminal_symbol_designated_by_no_level`, `TerminalCoherenceTests.T3_displayed_tag_different_from_the_strip_tag`, `TerminalCommandsUiTests.Strip_report_and_check_write_no_change_set_and_the_report_exports_to_csv` |
| Ponts sur plusieurs rangs, fils par côté | `terminal.capacity` | F-06 | fait | rangs L1-L4 / R1-R4 et fils par côté (0-50) en une étape, refus sous un pont posé (ADR-0023) ; `TerminalV6Tests.Bridges_in_different_slots_may_overlap_but_not_in_the_same_slot`, `TerminalV6ServiceTests.Capacity_is_one_step_and_never_drops_a_placed_bridge`, `TerminalCoherenceTests.T6_a_side_with_more_wires_than_allowed_is_reported` |
| Convertir les cavaliers en ponts | `terminal.jumper.convert` | F-06 | fait | premier emplacement libre, non convertibles motivés ; `TerminalV6Tests.Jumpers_become_bridges_in_the_first_free_slot_and_unconvertible_ones_are_explained`, `TerminalV6UiTests.Commands_with_arguments_change_the_project_in_one_step` |
| Numérotation des étages | `terminal.levels.naming` | F-06 | fait | premier étage et trois enchaînements ; `TerminalV6Tests.Level_names_follow_the_strip_order`, `TerminalV6ServiceTests.Level_naming_renumber_from_and_jumper_conversion_are_single_named_steps` |
| Renuméroter à partir d'ici | `terminal.renumber.from` | F-06 | fait | numéros verrouillés, doublon refusé ; `TerminalV6Tests.Renumber_from_here_locks_the_tail_and_refuses_duplicates` |
| Méthodes de bornier par racine | `terminal.method.edit` | F-06 | fait | réglages `strip.root.*` appliqués à la création et aux bornes ajoutées ; `TerminalV6Tests.Root_defaults_round_trip_match_the_root_and_reject_bad_values`, `TerminalV6ServiceTests.Root_method_applies_at_creation_and_on_added_terminals` |
| Mettre à jour selon la méthode | `terminal.method.update` | F-06 | fait | une étape ; `TerminalV6ServiceTests.Update_from_method_is_one_step_and_refused_without_a_method`, `TerminalV6UiTests.Method_and_generation_forms_save_settings_and_update_applies_them` |
| Configurations de génération de folio | `terminal.genconfig` | F-06 | fait | formats nommés `strip.gen.*`, un par défaut utilisé par la génération ; `TerminalV6ServiceTests.Folio_configs_are_stored_in_settings_and_the_default_drives_generation` |
| Poser une borne depuis le bornier | `terminal.place` | F-06 | fait | pose et lien en une étape ; `TerminalV6UiTests.Placing_from_the_strip_arms_the_insert_tool_and_links_the_placed_symbol` |

## Automates

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Assistant d'entrées/sorties | `plc.io.wizard` | F-07 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Affecter une entrée/sortie | `plc.io.assign` | F-07 | fait | PlcCommandsUiTests.Io_assign_asks_before_forcing_and_edit_locks_the_address, PlcEditPlanTests.D5_input_channel_on_an_output_symbol_is_refused_and_force_applies_it_with_TypeMismatch |
| Ajouter un module d'automate | `plc.module.add` | F-07 | partiel | modèle choisi par sa clé (saisie), pas de liste déroulante ; PlcCommandsUiTests.Module_add_move_remove_each_one_transaction_and_undo_restores |
| Déplacer la carte | `plc.module.move` | F-07 | fait | PlcCommandsTests.D4_move_module_is_one_step_and_undo_restores_exactly_and_addresses_are_not_rewritten, PlcCommandsUiTests.Module_add_move_remove_each_one_transaction_and_undo_restores |
| Retirer la carte | `plc.module.remove` | F-07 | fait | PlcCommandsUiTests.Module_add_move_remove_each_one_transaction_and_undo_restores |
| Modifier la voie (adresse manuelle) | `plc.io.edit` | F-07 | fait | PlcCommandsTests.D3_manual_address_is_locked_refused_when_locked_elsewhere_and_released_when_empty |
| Rapport d'adresses | `plc.address.report` | F-07 | partiel | rapport en journal et export (pas de fenêtre en grille) ; PlcAddressMapTests.D1_golden_address_map_of_a_DI16_and_a_DO8_card |
| Adressage automatique | `plc.address.auto` | F-07 | partiel | ElectricalUiTests.Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo |
| Liste des entrées/sorties | `plc.io.list.report` | F-07 | partiel | journal et export seulement (pas de fenêtre en grille) ; PlcCommandsUiTests.Reports_and_check_write_nothing_and_export_when_a_path_is_given |
| Importer des entrées/sorties | `plc.io.import` | F-07 | partiel | adresse, signal, commentaire, type DI/DO/AI/AO ; conflits relevés (type, adresse en double, valeur remplacée, signal en double) ; une étape d'annulation ; ne crée pas de voie (les cartes les définissent) ; `FolioGenerationUiTests.Io_import_checks_the_type_reports_conflicts_and_stays_one_undo_step` |
| Lier un symbole à une entrée/sortie | `plc.symbol.link` | F-07 | fait | PlcConfiguratorUiTests.Symbol_link_cross_references_and_program_link_with_name_takeover_in_one_undo_step |
| Vérifier les entrées/sorties | `plc.io.check` | F-07 | fait | PlcCommandsUiTests.Reports_and_check_write_nothing_and_export_when_a_path_is_given |
| Table de références croisées | `plc.io.cross.reference` | F-07 | fait | journal et export ; PlcConfiguratorUiTests.Symbol_link_cross_references_and_program_link_with_name_takeover_in_one_undo_step |
| Lier un programme d'automate | `plc.program.link` | F-07 | fait | table des mnémoniques CSV/Excel comparée par adresse normalisée ; PlcProgramLinkTests, PlcConfiguratorUiTests.Symbol_link_cross_references_and_program_link_with_name_takeover_in_one_undo_step |

## Rapports

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Nomenclature (liste de matériel) | `report.bom` | F-08 | partiel | nomenclature groupée, totaux, prix inconnu vide, comparaison (`report.bom.compare`) ; manque : édition visuelle des colonnes ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates, ReportsUiTests.Bom_compare_needs_a_reference_then_lists_added_removed_and_changed_lines |
| Liste des câbles | `report.run` (`report.cable.list`) | F-08 | partiel | modèle « câbles » via `report.run` (clé `cables`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Liste des bornes | `report.run` (`report.terminal.list`) | F-08 | partiel | modèle « bornes » via `report.run` (clé `terminals`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Liste des entrées/sorties | `report.run` (`report.plc.io`) | F-08 | partiel | modèle « E/S » via `report.run` (clé `io`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Liste des fils | `report.run` (`report.wire.list`) | F-08 | partiel | modèle « fils » via `report.run` (clé `wires`) ; ReportsUiTests.Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates |
| Créer un rapport personnalisé | `report.custom.create` | F-23 | fait | formulaire en deux étapes (données, colonnes, tri, regroupement, totaux), définition `lammecad-report/1` enregistrable ; ReportsUiTests.Custom_report_is_built_from_two_forms_runs_and_can_be_saved_then_reloaded |
| Appliquer un modèle de rapport | `report.run` (`report.template.apply`) | F-23 | partiel | `report.run` (11 modèles) et `report.definition.load` (lammecad-report/1) ; manque : création graphique de définitions ; ReportsUiTests.Report_definition_load_and_errors |
| Exporter vers tableur | `report.export` (.xlsx) | F-23 | fait | commande unique `report.export`, format par extension, anti-injection de formules ; `ReportsUiTests.Report_export_writes_the_file` |
| Exporter en CSV | `report.export` (.csv) | F-23 | fait | commande unique `report.export`, format par extension ; `ReportsUiTests.Report_export_writes_the_file` |
| Index des feuilles | `report.run` (`report.sheet.index`) | F-08 | partiel | modèle « folios » ; insertion en folios `report.insert` (avertissement de régénération, une étape d'annulation) ; ReportsUiTests.Report_insert_warns_about_hand_written_text_is_one_undo_step_and_idempotent |

## Implantation

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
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
| Créer une zone | `layout.zone.create` | F-12 | fait | `LayoutProUiTests.Zone_create_is_one_undo_step` ; `LayoutProTests.Zone_bounds_the_arrangement_and_creates_no_overlap_nor_bill_of_materials_line` |
| Disposition automatique (rails, goulottes, nouvelle rangée, rapport des non placés) | `layout.auto.arrange` | F-22 | fait | `LayoutProTests.AutoArrange_fills_rows_with_new_rails_and_ducts_in_one_undo_step_and_the_check_is_clean` ; `LayoutProUiTests.AutoArrange_form_has_no_default_rail_section_asks_for_confirmation_and_remembers_the_settings` |
| Placer un appareil sur la plaque en un clic | `layout.component.autoplace` | F-12 | fait | `LayoutProUiTests.AutoArrange_form_has_no_default_rail_section_asks_for_confirmation_and_remembers_the_settings` |
| Supprimer les éléments orphelins (objet du schéma supprimé) | `layout.orphans.remove` | F-12 | fait | `LayoutProTests.Deleting_a_schematic_component_leaves_a_flagged_orphan_removed_only_on_request` |
| Contrôle des distances d'isolement | `layout.clearance.check` | F-22 | à faire | report (PROGRESS.md P8) : le contrôle P8 est géométrique sur seuils saisis, sans valeur normative |
| Synchroniser avec le schéma (À placer avec ou sans article, encombrements inconnus, orphelins) | `layout.bom.sync` | F-22 | fait | `LayoutProTests.Sync_lists_every_schematic_object_with_or_without_article_and_the_unknown_sizes` ; `LayoutProUiTests.Sync_logs_the_state_and_opens_the_window_and_orphans_are_removed_only_after_confirmation` |
| Exporter le plan d'implantation (DXF) | `layout.export.dxf` | F-22 | fait | `OutputUiTests.The_nine_commands_are_registered_and_open_their_windows_without_parameters` ; `DxfExportTests.G5_matches_the_versioned_reference_byte_for_byte` |
| Afficher / masquer la grille d'implantation | `layout.grid.toggle` | F-12 | fait | `LayoutUiTests.Tools_are_refused_on_a_folio_without_enclosure_view_and_the_grid_toggle_works` |

## Outils

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Recherche globale | `tools.search` | F-17 | partiel | Ctrl+K ; non vu à l'écran ; `GlobalSearchTests`, `ShellTests`, `EndToEndTests` |
| Vérifier le projet | `check.project` | F-15 | fait | VerificationRevisionUiTests.Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen |
| Repérage automatique | `tag.auto` | F-05 | fait | `TaggingUiTests.Acceptance_P4_two_folios_coil_and_three_contacts_tag_crossrefs_wire_numbers_undo_redo`, `TaggingUiTests.Tag_auto_with_renumber_replaces_existing_tags_in_one_undoable_step` |
| Ordre des aspects IEC 81346 | `tag.aspects.settings` | F-05 | fait | ordre fonction/localisation, préfixes normalisés imposés ; `AspectTests.Location_first_and_custom_prefixes_drive_the_tag`, `AspectUiTests.Settings_form_writes_order_and_prefixes_and_refuses_invalid_ones` |
| Sélecteur d'aspect en arbre | `tag.aspect.pick` | F-05 | fait | valeurs existantes en arbre ou nouvelle valeur, une étape pour la sélection ; `AspectUiTests.Pick_sets_the_aspect_of_several_devices_in_one_step_and_the_view_shows_the_tree` |
| Vue par aspect | `tag.aspect.view` | F-05 | partiel | arbre fonction ou localisation écrit dans le journal, pas de panneau dédié ; `AspectTests.Aspect_tree_splits_levels_on_dots_and_keeps_devices_without_value_at_the_root` |
| Renuméroter par feuille | `tag.renumber.sheet` | F-05 | fait | repères du folio actif, verrous respectés ; `SymbolBasesUiTests.Tags_of_the_active_folio_are_renumbered_and_locked_ones_stay` |
| Détecter les repères en double | `check.duplicate.tags` | F-15 | fait | VerificationRevisionUiTests.Check_settings_are_one_undo_step_and_duplicate_tags_command_filters_the_rules |
| Calcul de chute de tension | `power.calc` (`calc.voltage.drop`) | F-11 | partiel | via `power.calc` (indicatif, à valider) ; PowerServiceTests.Calculation_without_network_data_is_not_evaluable_with_a_reason_and_default_assumptions_are_traced |
| Dimensionnement de câble | `power.calc` (`calc.cable.sizing`) | F-11 | partiel | via `power.calc` (indicatif, à valider) ; PowerServiceTests.Calculation_with_network_data_runs_every_engine |
| Dimensionnement de disjoncteur | `power.calc` (`calc.breaker.sizing`) | F-11 | partiel | via `power.calc` (Icc réseau à saisir : `power.network.settings`) ; PowerServiceTests.Calculation_with_network_data_runs_every_engine |
| Équilibrage des charges | `power.balance` (`calc.load.balance`) | F-11 | partiel | commande `power.balance` (aperçu puis application, une étape d'annulation) ; PowerUiTests.Acceptance_P7_board_circuits_balance_calc_single_line_with_banner_and_full_undo_redo |
| Mettre à jour la bibliothèque | `library.update` | F-09 | partiel | mise à jour des références du projet depuis le catalogue d'articles (aperçu puis application, plan périmé refusé) ; la bibliothèque de symboles n'est pas concernée ; ReportsUiTests.Library_update_previews_then_applies_in_one_undo_step |
| Importer un catalogue fabricant (CSV, Excel) | `catalog.import.table` | F-09 | fait | fenêtre d'import réglée sur les articles, profils de correspondance enregistrés (`%APPDATA%\LammeCAD\import-mappings`), option « obsolètes absents » désactivée par défaut, doublons probables et clés de symbole inconnues signalés sans bloquer ; ExampleCatalogTests.B1_import_with_the_profile_gives_20_articles_one_version_and_two_probable_duplicate_warnings ; ImportMappingTests.Ten_thousand_byte_mutations_never_throw ; ImportMappingStoreTests.Hostile_files_are_omitted_and_logged_never_thrown ; CatalogCommandsUiTests.Import_table_opens_the_import_window_preset_on_articles |
| Versions du catalogue d'articles | `catalog.versions` | F-09 | fait | journal en ajout seul dans le `.vlib`, même transaction que les articles, rétention 200 ; CatalogVersioningTests.Each_write_adds_exactly_one_version_with_counters ; CatalogVersioningTests.B6_retention_keeps_200_versions_and_deletes_old_history_rows ; CatalogVersioningTests.B8_corrupted_history_row_opens_the_catalog_but_refuses_rollback ; CatalogCommandsUiTests.Versions_command_logs_the_journal_without_writing |
| Insérer par article | `article.insert` | F-09 | fait | symbole maître (canal maître, sinon premier canal à symbole), repéré, article et repères de broches en une étape ; `ConnectivityUiTests.Insert_by_article_places_the_master_symbol_with_the_article_and_its_pin_labels_in_one_step` |
| Contrôler les repères de broches | `article.pins.check` | F-09 | fait | repères de bornes par canal (une fois ou par emplacement), règle `article.pin-mismatch` ; `ConnectivityTests.Linker_reports_symbols_whose_pin_labels_differ_from_the_channel` |
| Appliquer les repères de l'article | `article.pins.apply` | F-09 | fait | une étape, rien si à jour ; `ConnectivityUiTests.Apply_pins_fixes_a_mismatch_in_one_step` |
| Revenir à une version du catalogue | `catalog.rollback` | F-09 | fait | retour = nouvelle version réversible, hors annulation du document, état attendu contrôlé dans la transaction ; CatalogRollbackTests.Restores_before_of_first_change_and_expects_after_of_last ; CatalogVersioningTests.B2_three_imports_then_rollback_to_version_one_restores_state_and_adds_a_rollback_version ; CatalogVersioningTests.Rollback_restores_the_exact_article_including_its_updated_date (propriété FsCheck B3 : CatalogVersioningTests) ; CatalogVersioningTests.B4_concurrent_modification_between_preview_and_apply_throws_stale_and_leaves_file_unchanged ; CatalogCommandsUiTests.Rollback_asks_confirmation_adds_a_version_and_leaves_the_document_history_alone |
| Doublons probables du catalogue | `catalog.duplicates` | F-09 | fait | référence compacte et référence fournisseur, jamais fusionnés ; ArticleDuplicatesTests.Finds_compact_reference_groups ; CatalogCommandsUiTests.Duplicates_command_lists_groups_in_the_log_and_writes_nothing |
| Réparer le projet | `project.repair` | F-23 | fait | liens vers un symbole ou un fil absent levés en une transaction après confirmation ; VerificationRevisionUiTests.Repair_lists_then_applies_the_fixes_in_one_undo_step_and_refusal_writes_nothing |

## Tableaux, circuits et unifilaire (F-10, F-11)

Les calculs sont indicatifs (« Calculs d'aide à la conception, à valider par une personne compétente ») : le bandeau d'avertissement est permanent sur tout écran et tout export affichant un résultat. Les ids ci-dessous sont les ids du registre (menu « Tableaux et circuits »).

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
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
| Synoptique multi-tableaux | `sld.synoptic.generate` | F-10 | partiel | arbre d'alimentation par `SupplyCircuit` en primitives sur `gen.syn`, pagination par sous-arbres ; hors périmètre : plan de masse et liaisons par câbles (report P15 § 10) ; SynopticGeneratorTests.S1_golden_one_page_four_frames_three_labelled_links ; SynopticServiceTests ; SynopticRenderTests |

## Environnement

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Réglages généraux | `env.settings.general` | F-21 | fait | fenêtre Paramètres ouverte sur la section Général ; HelpAndEnvironmentUiTests.Toolbar_refresh_settings_sections_units_and_drawing_standard |
| Choisir la langue | `env.language.set` | F-21 | partiel | fr/en, appliquée au démarrage ; messages Domain/Application en français (ADR-0013) ; `LocalizationUiTests.Language_command_persists_the_choice_without_changing_the_running_language` |
| Choisir le thème | `view.theme.toggle` (`env.theme.set`) | F-21 | partiel | clair / sombre / contraste élevé / système, par cycle (pas de sélecteur direct) ; chrome WPF non vérifié à l'écran ; Narrateur non exercé ; tests `ThemeTests` |
| Choisir les unités | `env.units.set` | F-21 | fait | unité d'affichage mm ou pouces (curseur, inspecteur) ; modèle et documents en mm ; HelpAndEnvironmentUiTests.Toolbar_refresh_settings_sections_units_and_drawing_standard |
| Choisir la norme de dessin | `env.standards.set` | F-21 | fait | base livrée de la norme choisie seule active, bases personnelles gardées, une étape ; HelpAndEnvironmentUiTests.Toolbar_refresh_settings_sections_units_and_drawing_standard |
| Configurer l'enregistrement automatique | `env.autosave.config` | F-21 | fait | formulaire générique (activé, intervalle borné, sauvegardes conservées) ; `FileCommandsUiTests.D5_config_clamps_interval_and_keep_and_rejects_non_numbers` |
| Configurer les raccourcis | `env.shortcuts.config` | F-21 | partiel | éditeur de raccourcis, profils import/export ; fenêtre non exercée à l'écran ; `ThemeAndShortcutTests.Shortcut_override_is_persisted_reloaded_and_shown_as_typed`, `ThemeAndShortcutTests.Shortcut_profile_export_import_round_trip_ignores_unknown_commands_and_survives_garbage` |
| Configurer les chemins | `env.paths.config` | F-21 | fait | fenêtre Paramètres ouverte sur la section Fichiers ; HelpAndEnvironmentUiTests.Toolbar_refresh_settings_sections_units_and_drawing_standard |
| Gérer les extensions | `env.plugins.manage` | F-21 | partiel | extensions déclaratives seulement (aucun code chargé) ; VerificationRevisionUiTests.Plugins_are_listed_pending_then_approved_by_hash_and_changed_ones_are_disabled |
| Vérifier les mises à jour | `help.update.check` | F-21 | fait | releases GitHub (v0.2.0) ; UpdateUiTests.The_command_reports_an_up_to_date_application |
| Rechercher les mises à jour au démarrage (installer / plus tard / ignorer) | `help.update.auto` | F-21 | fait | au plus une fois par 20 h, silencieux sans réseau ou à jour ; UpdateUiTests.At_startup_a_newer_version_is_offered_later_then_installed_and_checks_are_spaced_out, UpdateUiTests.A_skipped_version_is_no_longer_offered_at_startup_but_the_manual_check_still_offers_it, UpdateUiTests.Startup_check_is_silent_without_network_or_when_up_to_date_and_can_be_turned_off |

## Fenêtre

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Explorateur de données | `window.data.explorer` | F-20 | fait | listes, recherche, tri, double-clic, modification en masse avec aperçu ; ReportsUiTests.Bulk_edit_preview_apply_is_one_undo_step_and_reserved_fields_are_refused, ReportsUiTests.Bulk_edit_stale_plan_says_recalculate_and_changes_nothing |
| Aller à un élément | `window.goto` | F-20 | fait | Ctrl+G ; ReportsUiTests.GoTo_resolves_folio_numbers_shows_a_list_and_centres_the_view |
| Aller à l'élément lié | `window.goto.related` | F-20 | fait | Ctrl+Maj+G ; schéma ↔ bornier ↔ implantation ; `RelatedElementsTests`, `DailyCommandsUiTests.Cable_properties_form_and_goto_related` |
| Enregistrer l'espace de travail | `window.workspace.save` | F-20 | partiel | disposition AvalonDock des panneaux seulement (ni barres d'outils ni raccourcis) ; rendu non vérifié à l'écran ; `FileCommandsUiTests.D7_workspace_saved_then_loaded_applies_the_same_layout_and_remembers_the_name`, `WorkspaceStoreTests` |
| Charger un espace de travail | `window.workspace.load` | F-20 | partiel | fichier hostile refusé, panneaux inconnus ignorés, folios jamais touchés ; rendu non vérifié à l'écran ; `WorkspaceLayoutWindowTests.D7_layout_round_trips_ignores_unknown_panels_never_touches_folios_and_refuses_garbage`, `FileCommandsUiTests.Workspace_with_an_invalid_name_or_hostile_file_is_refused_and_the_layout_is_unchanged` |
| Supprimer un espace de travail | `window.workspace.delete` | F-20 | fait | `FileCommandsUiTests.Workspace_overwrite_asks_for_confirmation_and_deleting_asks_too` |
| Disposition par défaut | `window.workspace.reset` | F-20 | fait | `FileCommandsUiTests.D7_workspace_saved_then_loaded_applies_the_same_layout_and_remembers_the_name` |
| Mosaïque des fenêtres | `window.tile` | F-17 | fait | un panneau par folio ouvert, côte à côte, folio actif conservé ; MainLayoutTests.Tile_puts_each_open_sheet_in_its_own_pane_and_grouping_brings_them_back_as_tabs |
| Fenêtres en cascade | `window.cascade` | F-17 | fait | regroupe les folios en onglets dans un seul panneau (pas de fenêtres superposées : interface à onglets) ; MainLayoutTests.Tile_puts_each_open_sheet_in_its_own_pane_and_grouping_brings_them_back_as_tabs |
| Fermer toutes les fenêtres | `window.close.all` | F-17 | fait | ferme les onglets des autres folios (le folio actif reste) ; `SymbolBasesUiTests.Folios_are_renumbered_from_the_chosen_one_and_other_tabs_close` |
| Basculer vers une feuille | `window.switch.sheet` | F-17 | fait | liste des folios du projet par numéro, ou numéro / identifiant en paramètre ; MainLayoutTests.Tile_puts_each_open_sheet_in_its_own_pane_and_grouping_brings_them_back_as_tabs |
| Ouvrir la palette de commandes | `tools.command-palette` (`window.palette.open`) | F-17 | fait | Ctrl+Maj+P ; `ThemeAndShortcutTests.Command_palette_search_finds_commands_by_title_id_and_menu_and_runs_the_chosen_one` |
| Disposition de travail (4 préréglages) | `window.workspace.preset` | F-20 | partiel | Édition schématique, Implantation armoire, Vérification, Câblage ; noms réservés ; rendu non vu à l'écran ; `PresetTests` |
| Afficher / masquer le panneau Explorateur | `window.panel.explorer` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |
| Afficher / masquer le panneau Historique | `window.panel.history` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |
| Afficher / masquer le panneau Calques | `window.panel.layers` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |
| Afficher / masquer le panneau Diagnostic | `window.panel.results` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |
| Afficher / masquer le panneau Inspecteur | `window.panel.properties` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |
| Afficher / masquer le panneau Bibliothèque | `window.panel.library` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |
| Afficher / masquer le panneau Aperçu | `window.panel.preview` | F-17 | fait | `PresetTests.Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone` ; `EndToEndTests` |

## Aide

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Ouvrir la documentation | `help.docs.open` | F-17 | partiel | ouvre `docs/user/fr/index.md` par l'application associée du système (pas de rendu HTML) ; `HelpDocsTests.Docs_open_launches_index_when_present_and_warns_when_missing` |
| Afficher les raccourcis | `help.shortcuts.show` | F-17 | fait | `HelpDocsTests.Help_commands_are_registered_and_show_the_expected_information` ; `HelpDocGeneratorTests.Shortcuts_generator_lists_only_default_shortcuts_sorted_by_menu_with_french_titles` |
| Démarrer le didacticiel | `help.tutorial.start` | F-17 | fait | didacticiel en 5 étapes vérifiées sur le projet ; HelpAndEnvironmentUiTests.Tutorial_shows_the_first_step_not_yet_done_in_the_project |
| Rechercher dans l'aide | `help.search` | F-17 | fait | recherche plein texte dans les pages installées, sections classées ; HelpAndEnvironmentUiTests.Help_search_lists_sections_and_opens_the_best_page_whats_new_and_issue_page_open |
| Nouveautés de la version | `help.whats.new` | F-17 | fait | page nouveautes.md (4 langues) ; HelpAndEnvironmentUiTests.Help_search_lists_sections_and_opens_the_best_page_whats_new_and_issue_page_open |
| Ouvrir le journal d'événements | `help.log.open` | F-17 | fait | `events.log` dans le dossier des réglages, rotation à 2 Mo ; HelpDocsTests.The_event_log_keeps_the_journal_lines_and_opens_from_the_help_menu |
| Signaler un problème | `help.report.issue` | F-17 | fait | page « nouveau ticket » du dépôt préremplie (version, système, langue), rien n'est envoyé ; HelpAndEnvironmentUiTests.Help_search_lists_sections_and_opens_the_best_page_whats_new_and_issue_page_open |
| Informations sur la licence | `help.license.info` | F-17 | partiel | la licence de LammeCAD lui-même n'est pas définie ; composants tiers : `licences.md` généré ; `HelpDocGeneratorTests.E2_licences_md_equals_generator_output_and_no_commercial_license` |
| Licences des composants tiers | `help.license.thirdparty` | F-17 | fait | ouvre `THIRD-PARTY-NOTICES.txt`, à défaut `licences.md` ; `HelpDocsTests.About_opens_the_third_party_notices_shipped_next_to_the_application` |
| À propos | `help.about` | F-17 | fait | `HelpDocsTests.Help_commands_are_registered_and_show_the_expected_information` (version d'assemblage, mention QuestPDF Community à vérifier) |

## Raccourcis par défaut

Table d'objectif (plan initial), **pas** l'état du code : certaines commandes citées n'existent pas ou ont un autre raccourci (`view.refresh` à faire ; recherche = Ctrl+F / Ctrl+H ; rotation = R via `edit.rotate`). Raccourcis effectivement livrés : `docs/user/fr/raccourcis.md`, généré depuis le registre (`HelpDocsTests.E1_raccourcis_md_equals_generator_output`). Ils sont reconfigurables (`env.shortcuts.config`).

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

| Commande (nom générique) | Id registre LammeCAD | Module | Statut | Test |
|---|---|---|---|---|
| Exporter le rapport de vérification | `check.export` | F-15 | fait | VerificationRevisionUiTests.Check_export_recomputes_a_stale_report_and_writes_the_requested_format |
| Réglages de vérification | `check.settings` | F-15 | fait | VerificationRevisionUiTests.Check_settings_are_one_undo_step_and_duplicate_tags_command_filters_the_rules |
| Créer une révision | `project.revision.create` | F-14 | fait | VerificationRevisionUiTests.Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen |
| Liste des révisions | `project.revision.list` | F-14 | fait | VerificationRevisionUiTests.Windows_are_requested_through_the_ui_services |
| Comparer des révisions | `project.revision.compare` | F-14 | fait | VerificationRevisionUiTests.Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen |
| Restaurer une révision | `project.revision.restore` | F-14 | fait | VerificationRevisionUiTests.Restore_is_cancelled_by_the_user_and_identical_state_restores_nothing |
| Supprimer une révision | `project.revision.delete` | F-14 | fait | VerificationRevisionUiTests.Restore_is_cancelled_by_the_user_and_identical_state_restores_nothing |
| CLI `lammecad check` | (hors registre) | F-15 | fait | CheckCommandTests.G5_check_json_on_G1_exits_1_and_matches_the_reference_byte_for_byte |
| CLI `lammecad export` | (hors registre) | F-14 | fait | ExportCommandTests.G5_export_check_writes_then_refuses_to_overwrite_without_force |
| CLI `lammecad diff` | (hors registre) | F-14 | fait | DiffCommandTests.G5_diff_of_G3_from_revision_R1_exits_1_and_matches_the_reference |
