namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Nouveautés

- Bibliothèque multi-lanceurs : nouvel onglet « Bibliothèque » qui réunit les jeux configurés dans KiwiHub et ceux installés dans Steam, Epic Games, Ubisoft Connect, Rockstar Games et EA. Chaque carte affiche une image, le nom, le badge du lanceur, le nombre de mods et le profil actif, avec filtres par lanceur, recherche et favoris.
- Lancement depuis la bibliothèque : les jeux Steam, Epic Games et Ubisoft Connect utilisent le protocole vérifié de leur lanceur ; les jeux EA et Rockstar utilisent l'exécutable direct lorsqu'il est trouvé, car leur protocole n'est pas activé.
- Actions par jeu : « Ouvrir dans le lanceur » et « Ouvrir le dossier d'installation ». Pour Steam, « Installer » n'apparaît que si la liste locale des jeux possédés est disponible, sans compte.
- Détection en lecture seule : KiwiHub lit les manifestes Steam, les manifestes Epic et les clés d'installation standard d'Ubisoft, Rockstar et EA, sans jamais écrire dans les dossiers des lanceurs ni consulter de compte, de cookie ou de site de lanceur.
- Fusion sans doublon : un jeu déjà configuré dans KiwiHub et détecté dans un lanceur n'apparaît qu'une fois, avec son profil et ses mods.

## Modifications

- Nouvelle page « Bibliothèque » dans la barre latérale, avec filtres par lanceur, recherche et favoris partagés avec le module Web.
- Les jeux configurés dans KiwiHub conservent leur lancement KiwiHub (profil, loader, mods) depuis la bibliothèque ; les jeux seulement détectés utilisent le protocole du lanceur ou l'exécutable direct.
- Les favoris de jeux de la bibliothèque sont enregistrés dans le même mécanisme que les favoris du module Web et conservés au rechargement des réglages.
- Guide, LISEZ-MOI, IDEAS.md et notes de version mis à jour ; version 0.21.0 dans l'application, le module Web et l'exécutable.

## Sécurité et confidentialité

- Identifiants de lanceurs validés strictement avant toute construction d'URL : lettres, chiffres et tirets uniquement (64 caractères maximum), identifiants Steam numériques.
- Liste blanche fermée de protocoles : `steam`, `com.epicgames.launcher` et `uplay` avec formes strictes ; toute autre URI, y compris `http`, `rockstar` ou `origin2`, est refusée avant transmission à Windows.
- Aucun compte, cookie ou identifiant de connexion n'est lu ou stocké ; aucune interaction avec les sites des lanceurs et aucune donnée de lanceur n'est écrite.
- Aucune donnée des manifestes (champs inconnus, identifiants invalides) n'apparaît dans l'état de l'interface ou les journaux.

## Corrections

- Les favoris de jeux existants ne sont plus perdus lorsqu'un favori de bibliothèque est ajouté ou retiré.
- Le lancement configuré existant est inchangé pour les jeux KiwiHub ; la bibliothèque réutilise le même chemin et les mêmes vérifications.

## Limites connues

- Protocoles EA et Rockstar non activés faute de format vérifié : lancement par exécutable direct uniquement ; sans exécutable trouvé, le jeu est marqué « Non pris en charge ».
- Installation Steam indisponible sans liste locale fiable des jeux possédés : aucune liste n'est déduite d'un compte ou d'un cookie.
- Les lanceurs GOG, Xbox, Battle.net, Amazon Games et itch.io ne sont pas détectés automatiquement par la bibliothèque ; les jeux déjà configurés dans KiwiHub restent visibles.
- Canal stable uniquement ; les pré-releases sont ignorées. Exécutable non signé : SmartScreen peut afficher un avertissement.

## Tests

- `npm run build` et `dotnet build -c Release` : 0 erreur.
- `--selftest-bridge` : 340 OK, 0 échec (dont bibliothèque multi-lanceurs : détection Steam/Epic/Ubisoft/Rockstar/EA sur dossiers synthétiques, fusion sans doublon, validation d'identifiants, liste blanche de protocoles, aucune écriture dans les dossiers des lanceurs, aucune fuite dans l'état ou les journaux, favoris de bibliothèque).
- 9 auto-tests portables et parcours E2E (existant, Web, mises à jour, bibliothèque) : validés.
""";
}
