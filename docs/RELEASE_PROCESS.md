# Procédure de release

## Avant de commencer

- La branche `main` est propre.
- Les tests passent localement.
- Le numéro de version est cohérent dans `KiwiHub.csproj`, l'interface et l'exécutable.
- Aucun secret, chemin personnel ou jeton n'est présent dans le diff.

## Construction

```powershell
cd ui
npm ci
npm run build
cd ..
dotnet build -c Release
```

## Tests

```powershell
.\\bin\\Release\\net10.0-windows\\KiwiHub.exe --selftest
.\\bin\\Release\\net10.0-windows\\KiwiHub.exe --selftest-bridge
```

Exécute aussi les auto-tests portables et les parcours E2E prévus pour la version.

## Empreinte

```powershell
Get-FileHash .\\KiwiHub.exe -Algorithm SHA256 | Format-List
```

Copie l'empreinte dans les notes de release et dans `SHA256SUMS.txt`.

## Publication

1. Créer le tag `v0.24.0`.
2. Rédiger les notes de release à partir de `docs/RELEASE_NOTES_0.24.0.md`.
3. Joindre `KiwiHub.exe` et `SHA256SUMS.txt`.
4. Publier la release.
5. Vérifier que le hash affiché par GitHub correspond au fichier téléchargé.

## Après publication

- Mettre à jour `ROADMAP.md`.
- Ajouter l'entrée dans `CHANGELOG.md`.
- Ouvrir les issues de suivi pour les limites connues.
- Annoncer la release avec un résumé court et honnête.

## Rollback

Si une release casse un parcours critique :

1. Dépublier ou marquer la release comme problématique.
2. Publier un correctif ou réactiver la version précédente dans le canal stable.
3. Documenter l'incident et la cause.
4. Ajouter un test de non-régression.
