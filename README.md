# KiwiHub

**Le hub local pour modder, sauvegarder et lancer tes jeux PC.**

KiwiHub rassemble dans une seule application Windows ce que les moddeurs installent souvent en trois ou quatre outils : gestion de mods multi-jeux, profils, sauvegardes, vérification d'intégrité, outils serveur et catalogue de jeux.

## Fonctionnalités

- Gestion de mods pour jeux Unity via Thunderstore et pour Minecraft via Modrinth, CurseForge et Nexus Mods.
- Profils séparés par jeu, avec activation/désactivation des mods.
- Sauvegardes locales et vérification d'intégrité.
- Outils serveur et lancement des jeux depuis l'application.
- Catalogue de jeux et page Promotions optionnelle (désactivée par défaut).
- Interface locale, sans compte obligatoire.

## Statut

La version stable actuelle est la **0.22.1**. La **0.23.0** prépare la refonte visuelle. La **0.24.0** est consacrée à la confiance, à la sécurité des données et à la stabilité des mises à jour.

## Installation

1. Télécharge `KiwiHub.exe` depuis la page Releases.
2. Vérifie le hash SHA-256 publié avec la release (voir `SECURITY.md`).
3. Lance l'exécutable. Windows peut afficher un avertissement SmartScreen tant que l'application n'est pas signée.

## Vérifier une release

Chaque release publie son empreinte SHA-256. Sous PowerShell :

```powershell
Get-FileHash .\\KiwiHub.exe -Algorithm SHA256
```

Compare le résultat avec le hash indiqué dans la release. Si les deux diffèrent, ne lance pas le fichier.

## Confidentialité

KiwiHub est local-first : profils, sauvegardes et réglages restent sur ta machine. Aucun compte n'est requis. Les clés d'API éventuelles sont stockées chiffrées via DPAPI et ne sont jamais écrites dans les journaux.

## Documentation

- `CHARTER.md` : les principes du projet.
- `ROADMAP.md` : ce qui est prévu et dans quel ordre.
- `SECURITY.md` : signalement de vulnérabilité et vérification des releases.
- `docs/SIGNING.md` : signature et réputation Windows.
- `docs/RELEASE_PROCESS.md` : procédure de publication.
- `IDEAS.md` : idées et pistes non engagées.

## Licence

Voir `LICENSE`.
