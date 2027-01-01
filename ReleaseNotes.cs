namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Correction du telechargement des mises a jour

- Correction 0.20.1 : les mises a jour KiwiHub suivent a nouveau la redirection officielle de GitHub vers release-assets.githubusercontent.com. Le telechargement et l'installation automatiques fonctionnent.
- Utilisateurs de la 0.20.0 : installe la 0.20.1 a la main (telecharge KiwiHub.exe depuis la release GitHub), car ta mise a jour automatique est bloquee.
- Securite inchangee : HTTPS uniquement, hotes autorises en egalite stricte (github.com, objects.githubusercontent.com, release-assets.githubusercontent.com), port 443 uniquement, redirections controlees (max 5), SHA256 obligatoire, plafond de taille et fichier temporaire supprime si le hash differe.
- Remplacement : sauvegarde KiwiHub.exe.old, restauration automatique en cas d'echec, aucune installation silencieuse.

## Thunderstore

- Verification MD5 quand l'API ou le CDN fournit l'empreinte ; un hash different refuse le telechargement.
- MD5 = integrite, pas authenticite : il ne remplace pas la confiance dans la source officielle.

## Confidentialite

- Les notes de version sont mémorisées dans les réglages ; aucune donnée personnelle n'est envoyée.
- Aucun jeton n'est utilise pour verifier les mises a jour.

## Limites connues

- Canal stable uniquement ; les pre-releases sont ignorees.
- Executable non signe : SmartScreen peut afficher un avertissement.
""";
}
