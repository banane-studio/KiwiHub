- Thunderstore ne fournit que du MD5, téléchargement sans vérification de hash (HTTPS + hôte + plafond seulement) ; à revoir.
- Clé API CurseForge actuellement en clair dans settings.json : à migrer vers DPAPI (comme la clé Nexus), hors périmètre de la version 0.16.

## Modules (idées pour la suite, non implémentées)

- Téléchargement de modules externes : dépôt ou paquet signé, installation dans un dossier de données dédié, mise à jour et désinstallation. Aujourd'hui seuls les modules embarqués dans l'exécutable existent.
- Signature des modules : vérification d'une signature ed25519 (ou équivalent) de l'auteur avant toute activation, empreinte du paquet affichée dans Réglages > Modules, refus des modules modifiés ou non signés.
- Permissions granulaires : consentement explicite à l'installation/activation pour chaque permission déclarée (browser, external-open, nxm-handoff), révocation, journal des permissions utilisées, et politique de liste blanche de domaines propre à chaque module plutôt qu'une liste codée en dur.
- Cadre générique : descripteur de module avec icône/ordre de menu déjà en place, à étendre plus tard à des pages et commandes fournies par des modules externes sans jamais exposer le pont AppBridge au contenu web d'un module.

- Confidentialité Web : extension uBlock Origin Lite via `CoreWebView2.AddBrowserExtensionAsync` envisagée pour remplacer la liste courte embarquée ; licence GPL à vérifier avant toute intégration. Non implémentée.
- Coffre-fort de mots de passe : écarté volontairement, non implémenté ; l'enregistrement des mots de passe et l'autofill restent désactivés dans le module Web.
