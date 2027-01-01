namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Mises a jour de KiwiHub

- Verification silencieuse au demarrage via les releases GitHub officielles (canal stable, desactivable dans Reglages, au plus une fois par 24 h).
- Banniere discrete « Version X disponible » avec consultation des notes et telechargement uniquement sur ton action.
- Telechargement verifie par SHA256, sauvegarde de l'ancienne version et restauration automatique en cas d'echec.
- Aucune installation silencieuse : tu confirmes toujours l'installation et la relance.

## Thunderstore

- Verification MD5 quand l'API ou le CDN fournit l'empreinte ; un hash different refuse le telechargement.
- MD5 = integrite, pas authenticite : il ne remplace pas la confiance dans la source officielle.

## Confidentialite

- Les notes de version sont mémorisées dans les réglages ; aucune donnée personnelle n'est envoyée.
- Aucun jeton n'est utilise pour verifier les mises a jour.

## Limites connues

- Canal stable uniquement ; les pre-releases sont ignorees.
- Les telechargements de mise a jour sont limites aux hôtes autorises.
- Executable non signe : SmartScreen peut afficher un avertissement.
""";
}
