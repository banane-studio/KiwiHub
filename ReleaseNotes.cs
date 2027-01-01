namespace KiwiHub;

/// <summary>Notes de la version installee, affichees une seule fois dans l'application.</summary>
public static class ReleaseNotes
{
    public const string Current = """
## Corrections

- Correction 0.20.2 : le processus auxiliaire de mise a jour est copie dans un dossier temporaire dedie a KiwiHub (%TEMP%\KiwiHub\UpdateHelper, nom unique) puis lance depuis cette copie. Il ne s'execute plus depuis KiwiHub.exe, donc Windows ne verrouille plus l'executable a remplacer : l'installation automatique fonctionne.
- Le chemin et l'empreinte SHA256 du helper sont verifies avant son lancement ; le dossier temporaire est supprime apres usage.
- En cas d'echec du remplacement : l'ancienne version est restauree et relancee, avec un message clair indiquant ce qui s'est passe (journal et fichier update-failed.txt).
- Utilisateurs de la 0.20.0 et de la 0.20.1 : installe la 0.20.2 a la main depuis la [release 0.20.2](https://github.com/banane-studio/KiwiHub/releases/tag/v0.20.2) (telecharge KiwiHub.exe), car la mise a jour automatique de ces versions echoue. Les versions suivantes se mettent a jour normalement.
- Securite inchangee : HTTPS uniquement, hotes autorises en egalite stricte (github.com, objects.githubusercontent.com, release-assets.githubusercontent.com), port 443 uniquement, redirections controlees (max 5), SHA256 obligatoire, plafond de taille et fichier temporaire supprime si le hash differe.
- Remplacement : sauvegarde KiwiHub.exe.old, aucune installation silencieuse.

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
