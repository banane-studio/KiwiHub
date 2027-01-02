# Architecture

## Vue d'ensemble

KiwiHub est une application Windows en .NET 10 (WinForms) qui embarque une interface web construite avec Vite. L'interface communique avec l'application via un pont (`AppBridge`).

## Composants

- `Program.cs` : point d'entrée et mode portable.
- `AppHost.cs` : hôte de la fenêtre et du WebView2.
- `AppBridge*.cs` : surface exposée à l'interface web.
- `Services.cs` : logique métier et orchestration.
- `ModManager.cs` : installation, activation et profils.
- `ProfileShare.cs` : export et import de profils.
- `WorldBackups.cs` : sauvegardes de mondes Minecraft.
- `Updater.cs` : mises à jour et canal stable.
- `BridgeSecurity.cs` et `WebModulePolicy.cs` : validation et politiques de sécurité.
- `ui/` : interface Vite/React.

## Données

Les données vivent dans le dossier de données KiwiHub. Les secrets sont chiffrés via DPAPI. Les réglages ne doivent jamais contenir de clé en clair.

## Tests

- `--selftest` et variantes : tests portables par domaine.
- `--selftest-bridge` : contrôles du pont et des parcours simulés.
- E2E : parcours sur exécutable portable, avec captures.

## Règles

- Toute entrée externe est validée avant usage.
- Les liens sont validés par égalité exacte d'hôte.
- Aucune requête réseau sans action de l'utilisateur.
- Toute opération risquée est précédée d'une sauvegarde.
