namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Nouveautés

- Téléchargements nxm:// : KiwiHub détecte le type réel du fichier téléchargé (ZIP, 7z, RAR, installeur EXE, page HTML, fichier vide, archive invalide ou tronquée) avant toute installation.
- Archives 7z et RAR : installation prise en charge via SharpCompress, avec les mêmes contrôles que les ZIP (chemins sûrs contre le zip-slip, liste blanche par loader, limites de taille, de ratio et de nombre d'entrées, archives chiffrées refusées).
- Installeur EXE : jamais lancé automatiquement. Le fichier est conservé dans le dossier `downloads` de KiwiHub, la fenêtre « Installeur détecté » affiche son nom, sa taille et son SHA256, et propose « Ouvrir le dossier » ou « Lancer l'installeur » avec une confirmation KiwiHub à chaque fois.
- Onglet Web : au changement d'onglet, la page est masquée sans détruire WebView2 (URL, historique et position conservés) puis restaurée au retour. Le réglage « Conserver la page Web en arrière-plan » (activé par défaut) libère la mémoire et ramène à l'accueil quand il est désactivé.
- Onglet Web : section « Pages récentes » limitée à 20 entrées (titre et domaine autorisé), en mémoire uniquement, vidée avec WebView2 ; un clic rouvre la page.
- Nouveaux assets Banane Asset Library : icône de l'application, badge KiwiHub, mascottes et avatars de secours intégrés au thème sombre et vert.

## Modifications

- Les réponses nxm:// indiquent clairement « Téléchargement invalide » (HTML, fichier vide, tronqué) ou « Format non pris en charge » (type détecté) au lieu d'un refus générique.
- Les téléchargements sont contrôlés en taille : une réponse HTTP tronquée par rapport au `Content-Length` annoncé est refusée et le fichier temporaire est supprimé.
- L'onglet Web affiche une mascotte sur l'accueil, un état vide sans jeu et une illustration pour une recherche sans résultat ; les cartes sans jaquette utilisent un avatar KiwiHub au lieu d'initiales.
- Guide, notes de version, idées et LISEZ-MOI mis à jour.

## Sécurité et confidentialité

- Aucune clé nxm, clé API ou URL signée n'apparaît dans les messages, l'état ou les journaux.
- L'allowlist de téléchargement Nexus reste `files.nexus-cdn.com` (HTTPS uniquement, redirections refusées).
- Le second WebView2 du module Web reste sans aucun accès au pont AppBridge ; allowlist HTTPS inchangée ; permissions, téléchargements, mots de passe et autofill toujours désactivés.
- Les pages récentes ne quittent jamais la mémoire : aucun stockage sur disque, aucune URL complète dans les journaux.

## Corrections

- Nettoyage du helper de mise à jour : le dossier temporaire est supprimé par une boucle de réessai (20 tentatives) après la mise à jour, pour éviter de laisser un dossier vide dans `%TEMP%\KiwiHub\UpdateHelper`.

## Limites connues

- KiwiHub ne sait pas ce que l'installeur EXE modifie ; vérifie l'éditeur avant de l'ouvrir. Aucun lancement automatique n'est effectué.
- Les pages récentes du module Web sont limitées à la session en cours et disparaissent à la fermeture de WebView2 ou à la désactivation du module.
- Canal stable uniquement ; les pré-releases sont ignorées.
- Exécutable non signé : SmartScreen peut afficher un avertissement.

## Tests

- `npm run build` et `dotnet build -c Release` : 0 erreur.
- `--selftest-bridge` : 270 OK, 0 échec (dont détection ZIP/7z/RAR/EXE/HTML/tronqué, zip-slip, plafond, installeur non lancé automatiquement, aucune fuite de clé, conservation et pages récentes du module Web).
- 9 auto-tests portables et parcours E2E (existant, Web, mises à jour et 0.20.3) : validés.
""";
}
