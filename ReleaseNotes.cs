namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Nouveautés

- Bibliothèque (refonte visuelle ciblée) : panneau du jeu sélectionné en haut à gauche avec illustration entière, titre, plateforme, état et actions. Le bouton primaire « Lancer » est placé près du jeu ; lorsqu'il est indisponible, une raison explicite est affichée et les actions secondaires existantes restent adaptées (Installer, Ouvrir dans le lanceur, dossier, favori, prix). Choisir un jeu ne lance rien.
- Bibliothèque : cartes simplifiées pour la sélection, avec un état sélectionné qui ne repose pas uniquement sur la couleur ; recherche, filtres par plateforme et tri regroupés. L'accès aux prix passe des cartes au panneau du jeu sélectionné. Les états chargement, vide, erreur et filtre sans résultat sont harmonisés.
- Promotions (refonte visuelle ciblée) : cartes centrées sur l'offre (illustration entière, titre, boutique, prix en USD, prix normal barré, réduction et note), badge « Dans ma bibliothèque » pour les jeux détenus et accès « Détails » explicite. « Voir l'offre » reste l'action externe (navigateur par défaut) et aucun bouton « Lancer » n'est affiché sur les cartes.
- Promotions : à 1280×720, la recherche, la boutique et le tri restent visibles et les filtres supplémentaires (prix maximum, réduction minimale, note minimale) sont repliables ; la longue mention explicative est déplacée hors du bloc principal. Les onglets sont accessibles au clavier et la liste de suivi est harmonisée. La fiche d'offre détaille les boutiques, le plus bas historique, le suivi et l'appartenance à la bibliothèque ; elle ne propose pas de lancement, faute de correspondance fiable et non ambiguë avec un jeu lançable.
- Coque et composants communs : barre latérale, barre supérieure et zone de contenu harmonisées dans l'identité sombre et verte ; focus clavier visible, états désactivés, boutons primaires et états vides (EmptyState) harmonisés. Le sélecteur global jeu/profil est masqué sur Promotions, où il ne filtre pas le catalogue.
- Illustrations : les jaquettes et vignettes de la Bibliothèque et de Promotions sont affichées en entier, proportions conservées, avec un fond de remplissage cohérent. Les cas de jaquette verticale, carrée ou absente, de titre long et de métadonnée manquante ont été vérifiés. Aucun asset de mascotte n'a été modifié.

## Périmètre de la version

- Refonte visuelle ciblée : Bibliothèque et Promotions.
- Harmonisation commune : coque de l'application et quelques composants partagés (focus visible, états désactivés, boutons primaires, EmptyState).
- Reportés : intérieurs des autres pages (Découvrir, Catalogue de jeux, Mods installés, Profils, Mods locaux, Java, Réglages, Guide, Web) et refonte dédiée des dialogues et modales. Seule la fiche d'offre de Promotions a été adaptée dans le cadre de la page. Les autres pages et dialogues héritent uniquement de la coque et des styles communs, sans refonte visuelle dédiée.
- Aucun changement fonctionnel des systèmes de détection, d'installation, de lancement, des fournisseurs de prix, du cache ou du comportement réseau ; aucune nouvelle dépendance. Le module Web conserve son fonctionnement et son intérieur actuels.

## Limites connues et validation

- Mise à l'échelle système Windows 125 % et 150 % : non exécutée ; validation limitée à 96 DPI (100 %). Un zoom navigateur n'a pas été utilisé comme substitut. Point à arbitrer avant publication.
- Parcours 0.23 : exécutés dans l'exécutable portable avec un pont simulé (fixtures fictives de jeux et d'offres), pas sur une instance réelle.
- L'autotest hérité `--selftest-minecraft` lit en lecture seule les installations Minecraft/Java locales.
- Promotions : prix indicatifs en USD sans conversion, aucune tâche d'arrière-plan ni notification système, liste de suivi vérifiée au démarrage et à l'ouverture de la page au plus une fois par 6 h ; aucun achat dans KiwiHub. Exécutable non signé : SmartScreen peut afficher un avertissement.

## Tests

- Version 0.23.0 alignée dans le projet .NET (`Version` 0.23.0, `FileVersion` 0.23.0.0, `ProductVersion` 0.23.0), `AppVersion`, l'interface, le module Web et la documentation (Guide, LISEZ-MOI, IDEAS).
- `npm run build` (interface) et publication Release dans un dossier temporaire : 0 erreur (1 avertissement préexistant `AppBridgeMore.cs(432,92) CS8602`).
- 9 auto-tests portables : SUCCES, 685 OK / 0 KO, dont `--selftest-bridge` 407 OK / 0 KO.
- Parcours E2E existants et parcours 0.23 adapté sur l'exécutable portable avec pont simulé : OK, 0 erreur JavaScript, aucun jeton sensible dans les réglages ou journaux portables. Écritures vérifiées dans le dossier portable uniquement : réglages, suivi, cache et journaux.
- Contrôle des autres pages (Découvrir, Catalogue de jeux, Web, Mods installés, Profils, Mods locaux, Java, Guide, Réglages) : 9 pages OK, sans erreur JavaScript ni débordement horizontal ; aucune régression visuelle constatée de la coque, des états vides ou du focus.
- Appels réseau hérités des tests (Thunderstore, Modrinth, CheapShark sur données fictives, Nexus Web) : réussis, aucun échec observé. Aucun jeu réel lancé ; réglages réels non lus ni modifiés.
""";
}
