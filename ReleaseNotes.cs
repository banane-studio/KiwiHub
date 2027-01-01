namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Nouveautés

- Loader BepInEx 6 : la vérification tient compte de la variante réelle (BepInEx 5 Mono, BepInEx 6 Mono, BepInEx 6 IL2CPP, fichiers communs BepInEx 6, MelonLoader). Le faux message « Loader BepInEx 6 IL2CPP incomplet » est corrigé : seuls les fichiers réellement attendus par la variante du profil sont contrôlés, et `doorstop_config.ini` est lu avec `target_assembly` (Doorstop 4) comme avec `targetAssembly` (anciens packs 5.4.21xx).
- Réparation du loader : `Doorstop` remplace aussi `doorstop_config.ini`, `.doorstop_version` et `winhttp.dll` (sauvegarde puis copie de la version du profil), et retire les anciens packs loader du profil avant réinstallation.
- Lancement : la vérification « loader présent » délègue à la même détection par variante ; un profil BepInEx 6 IL2CPP correctement installé n'est plus bloqué à tort.
- Gestionnaire de fichiers dans « Mods locaux » : vue Liste ou Arborescence, recherche, filtres par type et par état, tri, multi-sélection, clavier (Suppr, F2, Ctrl+A, Entrée), création de dossier, renommage, déplacement, copie, activation/désactivation (`.disabled`), suppression vers la Corbeille Windows.
- Conflits du gestionnaire : Annuler, Conserver les deux (`(2)`, `(3)`…) ou Remplacer, jamais d'écrasement silencieux. Les fichiers verrouillés (jeu en cours) affichent un message clair et restent intacts.
- Import local étendu : archives 7z et RAR en plus des ZIP, import d'un dossier déposé (limites 300 fichiers, 64 Mo, 8 niveaux) et refus clair des installeurs EXE, jamais lancés.
- Interface enrichie avec les assets Banane Asset Library intégrés hors ligne : poses de la mascotte dans les états vides et chargements, icônes de toasts (succès, erreur, avertissement, information), bannière d'accueil, illustrations du Guide, icônes des Réglages, carte À propos, notes de version et bannière de mise à jour. PNG compressés, métadonnées supprimées, aucune référence distante.

## Modifications

- Les commandes du gestionnaire de fichiers (`localFiles*`) ne sont disponibles que sur le pont principal ; le WebView2 isolé du module Web reste sans aucun accès au pont.
- La suppression utilise la Corbeille Windows (annulation possible) ; les jonctions et liens symboliques ne sont jamais suivis.
- Guide, notes de version, idées et LISEZ-MOI mis à jour (tableau des assets intégrés).

## Sécurité et confidentialité

- Aucune clé API, clé nxm ou URL signée dans les messages, l'état ou les journaux.
- Les noms et chemins du gestionnaire sont validés (refus des chemins absolus, `..`, noms réservés Windows, lecteurs et UNC) et confinés au dossier de plugins du profil actif.
- Les archives et dossiers importés restent contrôlés (formats, EXE refusé, limites de taille et de fichiers) ; aucune exécution automatique.

## Corrections

- Faux « incomplet » sur BepInEx 6 IL2CPP : variantes réelles, fichiers de variante, lecture des deux formats de `doorstop_config.ini`, réparation complète de Doorstop.
- Le lancement n'est plus bloqué par une vérification de loader trop stricte.

## Limites connues

- Le gestionnaire de fichiers agit dans le dossier de plugins du profil actif (`BepInEx\plugins`, `Mods`, `mods` ou `plugins`) ; il ne modifie pas le contenu des mods.
- Canal stable uniquement ; les pré-releases sont ignorées.
- Exécutable non signé : SmartScreen peut afficher un avertissement.

## Tests

- `npm run build` et `dotnet build -c Release` : 0 erreur.
- `--selftest-bridge` : 312 OK, 0 échec (dont variantes BepInEx 5/6 Mono/6 IL2CPP, réparation Doorstop, lancement, gestionnaire de fichiers, conflits, verrous, corbeille, imports 7z/RAR et dossier, refus EXE, isolement du module Web).
- 9 auto-tests portables et parcours E2E (existant, Web, mises à jour, 0.20.3 et 0.20.4) : validés.
""";
}
