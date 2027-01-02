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

## Modifications

- Périmètre : refonte visuelle ciblée Bibliothèque et Promotions ; harmonisation de la coque et de quelques composants partagés (focus visible, états désactivés, boutons primaires, EmptyState).
- Reportés : intérieurs des autres pages (Découvrir, Catalogue de jeux, Mods installés, Profils, Mods locaux, Java, Réglages, Guide, Web) et refonte dédiée des dialogues et modales. Seule la fiche d'offre de Promotions a été adaptée dans le cadre de la page. Les autres pages et dialogues héritent uniquement de la coque et des styles communs, sans refonte visuelle dédiée.
- Aucun changement fonctionnel des systèmes de détection, d'installation, de lancement, des fournisseurs de prix, du cache ou du comportement réseau ; aucune nouvelle dépendance. Le module Web conserve son fonctionnement et son intérieur actuels.
- Versions alignées sur 0.23.0 : projet .NET (`Version` 0.23.0, `FileVersion` 0.23.0.0, `ProductVersion` 0.23.0), `AppVersion`, interface, module Web, documentation (Guide, LISEZ-MOI, IDEAS) et notes de version.

## Sécurité et confidentialité

- Aucun nouveau compte, secret, identifiant, télémétrie ou dépendance.
- Validation réalisée avec des fixtures et un dossier portable isolé ; les réglages réels n'ont pas été lus ni modifiés et aucun jeu réel n'a été lancé.
- Aucun secret ni chemin personnel dans le dépôt, les commits, les captures ou les notes.
- Les protections existantes sont conservées : « Voir l'offre » ouvre exclusivement le navigateur par défaut après validation stricte du lien ; le module Web et son WebView2 isolé restent inchangés.

## Limites connues

- Mise à l'échelle système Windows 125 % et 150 % non testée ; validation limitée à 96 DPI (100 %), sans zoom de substitution. Limite acceptée pour cette livraison.
- Parcours 0.23 exécutés dans l'application portable avec pont UI simulé et fixtures fictives, pas sur une instance réelle ; ils ne remplacent pas les vérifications du pont réel côté .NET.
- L'autotest hérité `--selftest-minecraft` lit en lecture seule les installations Minecraft/Java locales ; cet accès n'a pas été répété pour la finalisation.
- Promotions : prix indicatifs en USD sans conversion, aucune tâche d'arrière-plan ni notification système, liste de suivi vérifiée au démarrage et à l'ouverture de la page au plus une fois par 6 h ; aucun achat dans KiwiHub. Exécutable non signé (signature hors périmètre) : SmartScreen peut afficher un avertissement.

## Tests

- Validation locale antérieure à la finalisation : les neuf autotests portables ont réussi, total 685 OK / 0 KO (dont `--selftest-bridge` 407 OK / 0 KO). `--selftest-bridge` vérifie le pont réel côté .NET avec hôtes et réseau simulés.
- Exécutable final 0.23.0 : `--selftest-bridge` réexécuté sur l'exécutable portable, 407 OK / 0 KO. Les huit autres autotests n'ont pas été rejoués après finalisation.
- Parcours E2E existants (Catalogue/Nexus, Web avec accès réseau réel, mises à jour) exécutés sur l'exécutable portable : OK, 0 erreur JavaScript.
- Parcours 0.23 adapté : exécuté dans l'exécutable portable avec pont UI simulé et fixtures fictives ; sélection silencieuse, « Lancer » via `libraryLaunch`, prix dans le panneau sélectionné, Promotions centrées sur l'offre avec « Détails » et « Voir l'offre » externe, filtres repliables à 1280×720, fiche et suivi. OK, 0 erreur JavaScript ; aucun jeton sensible dans les réglages ou journaux portables ; écritures confinées au dossier portable (réglages, suivi, cache, journaux).
- Contrôle des neuf autres pages (Découvrir, Catalogue de jeux, Web, Mods installés, Profils, Mods locaux, Java, Guide, Réglages) : OK, sans erreur JavaScript ni débordement horizontal ; aucune régression visuelle constatée de la coque, des états vides ou du focus.
- `npm run build` (interface) et publication Release single-file dans un dossier temporaire : 0 erreur (un avertissement préexistant `AppBridgeMore.cs(432,92)` CS8602).
- Appels réseau hérités des tests (Thunderstore, Modrinth, CheapShark sur données fictives, Nexus Web) : réussis, aucun échec observé. Aucun jeu réel lancé ; réglages réels non lus ni modifiés.
""";
}
