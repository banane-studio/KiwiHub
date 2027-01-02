# KiwiHub 0.24.0 — Confiance et sécurité

## Nouveautés

- Publication systématique du hash SHA-256 de l'exécutable.
- Sauvegarde automatique avant toute modification de profil.
- Journal des changements avec restauration en un clic.
- Canal de mise à jour stable et retour à la version précédente.
- Rapport de crash opt-in, sans donnée personnelle.

## Modifications

- `SECURITY.md`, `CHARTER.md` et `ROADMAP.md` ajoutés au dépôt.
- Procédure de release documentée.
- Messages d'erreur clarifiés pour la restauration et les mises à jour.

## Sécurité et confidentialité

- Aucun secret dans les journaux.
- Aucune télémétrie activée par défaut.
- Hashs publiés pour chaque release.
- Rappel : l'exécutable n'est pas encore signé, SmartScreen peut afficher un avertissement.

## Corrections

- À compléter.

## Limites connues

- La signature de code est préparée mais pas encore active.
- Le rapport de crash est manuel et opt-in.
- Le retour arrière restaure la version précédente, pas les données supprimées hors sauvegarde.

## Tests

- `npm run build` : à compléter.
- `dotnet build -c Release` : à compléter.
- Auto-tests : à compléter.
- E2E : à compléter.
