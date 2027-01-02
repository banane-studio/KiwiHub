namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Nouveautés

- Page Promotions (0.22.1) : nouvel onglet, visible seulement quand les prix sont activés, pour parcourir les offres du moment et chercher n'importe quel jeu. Désactivé par défaut, comme depuis la 0.22.0.
- Offres du moment : grille avec vignette, titre, prix actuel, prix normal, pourcentage de réduction, boutique et note lorsqu'elle est fournie. Recherche par titre avec anti-rebond, filtres (boutique, prix maximum, réduction minimale, note minimale), tris (popularité, prix, réduction, récence) et pagination par lots de 24.
- Fiche d'offre d'un jeu : toutes les boutiques triées par prix, plus bas historique lorsqu'il est fourni et bouton « Voir l'offre ». Marque « Dans ma bibliothèque » si le jeu correspond à un jeu détecté (identifiant Steam ou titre exact), sans lire de compte.
- Liste de suivi : ajouter ou retirer un jeu, avec un prix cible facultatif. Elle est enregistrée dans `price-watchlist.json` du dossier des données KiwiHub, jamais dans settings.json. Vérification au démarrage et à l'ouverture de la page uniquement, au plus une fois par 6 h et par lots limités ; badge sur l'entrée Promotions si un prix passe sous la cible. Aucune tâche en arrière-plan ni notification système.

## Modifications

- CheapShark : diagnostic du 404 de la 0.22.0 (`games?steamAppID=730` absent du catalogue, jeu gratuit) ; les offres du moment utilisent l'endpoint documenté `/deals` et la fiche `/games?id=`. Prix affichés en USD, sans conversion ni paramètre d'affiliation ajouté. Attribution « Prix fournis par CheapShark » visible sur la page et dans le Guide.
- La page Promotions n'apparaît que si « Activer les prix et promotions » est coché dans Réglages > Prix et promotions ; les réglages existants (pays, priorité des fournisseurs, Steam, clé IsThereAnyDeal) restent inchangés.
- Cache local de 6 h dans `price-cache\` (offres et fiches), file d'attente et espacement des requêtes par fournisseur, cooldown après HTTP 429, erreurs silencieuses avec message discret. Réseau indisponible : état vide avec mascotte.
- Guide, LISEZ-MOI, IDEAS.md et notes de version mis à jour ; version 0.22.1 dans l'application, le module Web et l'exécutable.

## Sécurité et confidentialité

- Aucun compte, mot de passe, coffre-fort ou clé obligatoire ; aucune donnée de paiement. La clé IsThereAnyDeal reste chiffrée par DPAPI, jamais dans settings.json, l'état, le cache, la liste de suivi ou les journaux.
- Liens d'offre validés en égalité exacte d'hôte (jamais EndsWith/Contains) : HTTPS uniquement, hôte en liste blanche, port 443, sans identifiants. « Voir l'offre » ouvre le navigateur par défaut, jamais le WebView2. Un lien invalide masque le bouton.
- Vignettes limitées à une liste blanche HTTPS d'hôtes d'images Steam ; toute autre URL est ignorée. Les revendeurs de clés sont filtrés des offres et de la liste des boutiques. Aucun scraping.

## Corrections

- Diagnostic CheapShark : le 404 `[]` de `games?steamAppID=730` signifie « jeu absent du catalogue » (CS2 est gratuit et non référencé) et non une erreur d'endpoint ou de paramètre ; `games?steamAppID=400` (Portal) répond 200. Le 404 reste mappé sur « Jeu non trouvé ».
- Aucune régression connue des fonctions existantes ; les lancements, profils et catalogues restent inchangés lorsque les prix sont désactivés.

## Limites connues

- CheapShark publie ses prix en USD, sans conversion ; la devise renvoyée est affichée telle quelle et la mention « Prix en USD » figure sur la page. L'API ne couvre pas tous les jeux (jeux gratuits ou absents du catalogue) et les paramètres avancés (âge maximal, etc.) ne sont pas exposés dans l'interface.
- Les offres du moment proviennent de CheapShark ; Steam et IsThereAnyDeal restent disponibles pour les prix des jeux de la bibliothèque, selon les réglages.
- La liste de suivi est vérifiée au démarrage et à l'ouverture de la page, au plus une fois par 6 h, sans tâche en arrière-plan ni notification système ; le prix cible n'est pas une alerte instantanée.
- Exécutable non signé : SmartScreen peut afficher un avertissement.

## Tests

- `npm run build` et `dotnet build -c Release` : 0 erreur.
- `--selftest-bridge` : 407 OK, 0 KO (dont promotions : serveurs simulés, offres, recherche, filtres, tris, pagination, cache 6 h, débit et 429, fiche, liste de suivi et badge, revendeurs filtrés, validation des liens, fonction désactivée, aucune fuite).
- 9 auto-tests portables, E2E existants et parcours Promotions : validés.
- Requêtes réelles CheapShark : `deals?storeID=1&pageSize=2&sortBy=Recent&desc=1` HTTP 200 ; `games?steamAppID=400` HTTP 200 ; `games?steamAppID=730` HTTP 404 `[]` (jeu absent).
""";
}
