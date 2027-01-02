namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Nouveautés

- Prix et promotions : la fiche d'un jeu (module Web) et la grille de la bibliothèque affichent le meilleur prix courant, le magasin, la remise en pourcentage et, quand le fournisseur le donne, le plus bas historique. Désactivé par défaut : active-le dans Réglages > Prix et promotions.
- CheapShark (principal, sans clé) : recherche par identifiant Steam ou par titre validé, offres triées par prix, filtre des revendeurs de clés (Instant Gaming, G2A, Kinguin, Eneba, CDKeys, Gamivo, K4G, G2Play, HRK, MMOGA…).
- Steam (secondaire, optionnel) : prix public du magasin Steam pour les jeux dont l'identifiant Steam est connu, selon le pays choisi.
- IsThereAnyDeal (optionnel) : actif uniquement si tu enregistres ta propre clé API, chiffrée par DPAPI dans `secrets\isthereanydeal.dpapi`. Sans clé : « Clé IsThereAnyDeal non renseignée ».
- Bouton « Voir l'offre » : ouvre le navigateur par défaut après validation stricte du lien (HTTPS, hôte en liste blanche exacte, port 443, sans identifiants). Lien invalide : bouton masqué.

## Modifications

- Réglages > Prix et promotions : activation, pays des prix (France par défaut), ordre de priorité des fournisseurs (un seul interrogé par recherche), activation de Steam, clé IsThereAnyDeal et vidage du cache.
- Cache local de 6 h dans `price-cache\` du dossier des données KiwiHub, jamais dans settings.json ; requêtes espacées et mises en file par fournisseur ; erreurs réseau silencieuses avec message discret.
- Guide, LISEZ-MOI, IDEAS.md et notes de version mis à jour ; version 0.22.0 dans l'application, le module Web et l'exécutable.

## Sécurité et confidentialité

- Aucun compte, mot de passe, coffre-fort ou clé obligatoire ; aucune donnée de paiement. La clé IsThereAnyDeal reste en DPAPI, jamais dans settings.json, l'état, le cache ou les journaux.
- Liens d'offre validés en égalité exacte d'hôte (jamais EndsWith/Contains) ; validation identique côté interface et côté pont avant ouverture dans le navigateur par défaut, jamais dans le WebView2.
- Aucun paramètre d'affiliation KiwiHub ajouté ; les liens de redirection officiels CheapShark sont utilisés tels quels et les URL IsThereAnyDeal ne sont pas modifiées. Aucun scraping.
- Offres des revendeurs de clés filtrées avant affichage. Attribution visible : « Prix fournis par CheapShark », « Prix fournis par Steam » ou « Prix fournis par IsThereAnyDeal ».

## Corrections

- Aucune régression connue des fonctions existantes ; les lancements, profils et catalogues restent inchangés lorsque les prix sont désactivés.
- Le pont des prix renvoie « Jeu non trouvé » quand aucun jeu ne correspond, sans deviner une offre.

## Limites connues

- CheapShark publie ses prix en USD, sans conversion ; le pays ne s'applique qu'à Steam et IsThereAnyDeal.
- L'API Steam appdetails n'est pas officiellement documentée : elle peut changer ; le fournisseur est secondaire, limité aux jeux avec identifiant Steam et désactivable.
- IsThereAnyDeal exige une clé personnelle ; l'enregistrement de nouvelles applications est en pause. Bouton « Voir l'offre » masqué si l'URL ITAD pointe hors de la liste blanche de magasins. Test réel ITAD non exécuté (clé absente).
- Test réel CheapShark unique : requête `games?steamAppID=730` -> HTTP 404 avec corps `[]` (aucun résultat exploitable) ; le format des réponses est couvert par les serveurs simulés des auto-tests.
- Les prix sont indicatifs et peuvent différer au moment de l'achat ; KiwiHub n'achète rien et ne recommande aucun magasin.

## Tests

- `npm run build` et `dotnet build -c Release` : 0 erreur.
- `--selftest-bridge` : 377 OK, 0 échec (dont prix : réponses CheapShark/Steam/ITAD simulées, cache 6 h, espacement et 429, clé ITAD absente, jeu non trouvé, revendeurs filtrés, validation des liens http/hôte usurpé/port, aucune fuite de clé).
- 9 auto-tests portables et parcours E2E (existant, Web, mises à jour, bibliothèque, prix) : validés.
""";
}
