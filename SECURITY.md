# Sécurité

## Versions suivies

| Version | Support |
|---|---|
| 0.24.x | Oui |
| 0.23.x | Corrections critiques |
| 0.22.x et antérieures | Non |

## Signaler une vulnérabilité

N'ouvre pas d'issue publique pour une faille de sécurité.

Utilise l'onglet **Security > Report a vulnerability** du dépôt GitHub. Si ce canal n'est pas disponible, ouvre une issue minimale demandant un contact privé, sans détailler la faille.

Merci d'inclure :

- La version concernée.
- Les étapes de reproduction.
- L'impact estimé.
- Une preuve de concept minimale, si possible.

## Délais

Le projet est maintenu par une seule personne. Les délais sont donc donnés à titre indicatif :

- Accusé de réception : sous 7 jours.
- Première évaluation : sous 14 jours.
- Correctif : selon la gravité, dès que possible.

## Périmètre

Sont concernés :

- L'exécutable KiwiHub et son programme d'installation.
- Le pont entre l'interface web et l'application.
- La validation des URL, des modules et des archives.
- Le stockage des secrets.

Ne sont pas concernés :

- Les sites tiers (Thunderstore, Modrinth, CurseForge, Nexus, CheapShark).
- Les mods eux-mêmes.
- Les configurations système de l'utilisateur.

## Vérifier une release

Chaque release publie une empreinte SHA-256. Sous PowerShell :

```powershell
Get-FileHash .\\KiwiHub.exe -Algorithm SHA256
```

Compare l'empreinte obtenue avec celle de la release. En cas de différence, ne lance pas le fichier et signale-le.

## Signature de code

Les versions actuelles ne sont pas signées par un certificat reconnu. Windows SmartScreen peut donc afficher un avertissement. La préparation de la signature est suivie dans `ROADMAP.md` et documentée dans `docs/SIGNING.md`.

## Bonnes pratiques

- Télécharge uniquement depuis la page Releases officielle.
- Ne désactive pas SmartScreen de façon permanente.
- Ne communique jamais ta clé API Nexus ou ITAD.
- Signale toute release qui ne correspond pas au hash publié.
