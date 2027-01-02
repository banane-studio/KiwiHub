# Prompt agent — KiwiHub 0.24.0 « Confiance et sécurité »

## Contexte

Tu travailles dans le dépôt `banane-studio/KiwiHub`, branche `main`, dossier local `C:\\\\Users\\\\Thomas\\\\KiwiHub`. La dernière version publiée est la 0.22.1. La 0.23.0 (refonte visuelle) est en cours ou terminée : vérifie l'état réel avant de commencer. La mission porte sur la 0.24.0.

L'objectif n'est pas d'ajouter des fonctionnalités visibles. L'objectif est de rendre KiwiHub digne de confiance : releases vérifiables, données utilisateur protégées, mises à jour réversibles, documentation claire.

## Règles absolues

- Ne touche pas aux réglages réels de l'utilisateur. Ferme KiwiHub avant de commencer et relève le hash de `settings.json` comme baseline. Ne restaure jamais une ancienne version de ce fichier.
- Aucun secret, jeton, clé API, e-mail ou chemin personnel dans le code, les documents, les captures, les commits ou les notes de release.
- Ne publie aucune release avant validation explicite de l'utilisateur.
- Ne modifie pas le comportement des fonctions existantes sans nécessité.
- Respecte le style existant, le français des documents et la structure du dépôt.
- Chaque affirmation dans la documentation doit être vraie et vérifiable dans le code.

## Phase 1 — Audit

1. Vérifier l'état de `main`, la propreté du dépôt et la version dans `KiwiHub.csproj`.
2. Identifier comment les profils, les backups et les mises à jour sont actuellement gérés.
3. Identifier les risques : opérations non réversibles, absence de hash, messages d'erreur flous.
4. Produire un diagnostic court, limité aux points observés.

## Phase 2 — Documentation de confiance

Créer ou mettre à jour :

- `README.md` : présentation, fonctionnalités, installation, vérification du hash, limites.
- `CHARTER.md` : principes durables et preuves associées.
- `ROADMAP.md` : 0.23.0, 0.24.0, 0.25.0 et ensuite.
- `SECURITY.md` : versions suivies, signalement privé, délais, périmètre, vérification.
- `docs/SIGNING.md` : options de signature et procédure sans certificat.
- `docs/RELEASE_PROCESS.md` : construction, tests, hash, publication, rollback.
- `docs/ARCHITECTURE.md` : composants et règles.
- `CHANGELOG.md` : entrée 0.24.0 et rappel 0.22.1.
- `.github/PULL_REQUEST_TEMPLATE.md`, modèles d'issue et workflow CI.

Adapter les chemins et commandes à la réalité du dépôt. Ne pas inventer de fonctionnalité.

## Phase 3 — Sauvegarde et restauration

Implémenter ou renforcer :

- Sauvegarde automatique avant toute modification d'un profil.
- Journal des changements lisible (date, action, fichiers concernés).
- Restauration en un clic vers l'état d'avant l'opération.
- Message clair si la sauvegarde échoue, avec blocage de l'opération risquée.
- Test de non-régression : modifier un profil, restaurer, vérifier l'état.

Contraintes :

- Les backups restent locaux.
- Pas de suppression silencieuse.
- Pas de chemin personnel dans les journaux.

## Phase 4 — Canal stable et rollback

Implémenter ou renforcer :

- Distinction entre canal stable et canal de développement.
- Téléchargement et vérification du hash avant installation d'une mise à jour.
- Possibilité de revenir à la version précédente.
- Message explicite si le hash ne correspond pas : mise à jour refusée.
- Aucune mise à jour forcée.

## Phase 5 — Rapport de crash opt-in

Ajouter un bouton « Envoyer un rapport » après un crash :

- Aperçu du contenu avant envoi.
- Aucune donnée personnelle, aucun chemin, aucun secret.
- Envoi uniquement après action explicite.
- Possibilité de copier le rapport localement.

Si l'envoi réseau n'est pas réalisable sans service externe, se limiter à un rapport local copiable et le documenter.

## Phase 6 — Tests et rapport

Exécuter :

```powershell
cd ui
npm ci
npm run build
cd ..
dotnet build -c Release
.\\bin\\Release\\net10.0-windows\\KiwiHub.exe --selftest
.\\bin\\Release\\net10.0-windows\\KiwiHub.exe --selftest-bridge
```

Exécuter les auto-tests portables et les parcours E2E concernés. Vérifier que le hash de `settings.json` est identique à la baseline.

Rapport final attendu :

- Fichiers créés et modifiés.
- Fonctionnalités réellement implémentées.
- Tests exécutés et résultats.
- Limites restantes.
- Hash de `settings.json` début et fin.
- Confirmation qu'aucun secret n'a été exposé.

Terminer par : « 0.24.0 prête à valider. Aucune publication effectuée. »

Puis STOP et attendre la validation de l'utilisateur avant de commit, push et release.
