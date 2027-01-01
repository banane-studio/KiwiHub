- Thunderstore : le MD5 fourni par l'API (ou l'ETag du CDN) est vérifié depuis la 0.20.0 ; un hash différent refuse le téléchargement et supprime le temporaire. Limite : MD5 = intégrité, pas authenticité, et l'absence de MD5 n'empêche pas le téléchargement (HTTPS + hôte + plafond). Une signature éditeur des paquets serait nécessaire pour l'authenticité.
- Mises à jour KiwiHub : depuis la 0.20.1, la liste blanche stricte des assets accepte `github.com`, `objects.githubusercontent.com` et `release-assets.githubusercontent.com` (redirection officielle des releases GitHub). Les hôtes sont comparés en égalité stricte, HTTPS et port 443 uniquement, redirections contrôlées (5 maximum), SHA256 obligatoire. La signature de l'exécutable reste optionnelle (signtool si certificat fourni par l'environnement de publication).

## Modules (idées pour la suite, non implémentées)

- Téléchargement de modules externes : dépôt ou paquet signé, installation dans un dossier de données dédié, mise à jour et désinstallation. Aujourd'hui seuls les modules embarqués dans l'exécutable existent.
- Signature des modules : vérification d'une signature ed25519 (ou équivalent) de l'auteur avant toute activation, empreinte du paquet affichée dans Réglages > Modules, refus des modules modifiés ou non signés.
- Permissions granulaires : consentement explicite à l'installation/activation pour chaque permission déclarée (browser, external-open, nxm-handoff), révocation, journal des permissions utilisées, et politique de liste blanche de domaines propre à chaque module plutôt qu'une liste codée en dur.
- Cadre générique : descripteur de module avec icône/ordre de menu déjà en place, à étendre plus tard à des pages et commandes fournies par des modules externes sans jamais exposer le pont AppBridge au contenu web d'un module.

- Confidentialité Web : extension uBlock Origin Lite via `CoreWebView2.AddBrowserExtensionAsync` envisagée pour remplacer la liste courte embarquée ; licence GPL à vérifier avant toute intégration. Non implémentée.
- Coffre-fort de mots de passe : écarté volontairement, non implémenté ; l'enregistrement des mots de passe et l'autofill restent désactivés dans le module Web.
