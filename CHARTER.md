# Charte KiwiHub

Cette charte décrit les principes durables du projet. Elle n'est pas un contrat commercial : c'est un engagement public, vérifiable, qui guide les décisions techniques et les choix de produit.

## 1. Local-first

Les profils, sauvegardes et réglages appartiennent à l'utilisateur et restent sur sa machine. Aucune synchronisation cloud n'est imposée. Un export/import manuel doit rester possible.

**Preuve :** les données sont stockées dans le dossier de données KiwiHub, et un export de profil produit un fichier lisible et réimportable.

## 2. Transparence vérifiable

Le code est public. Chaque release publie son hash SHA-256 et un changelog détaillé. Les limites connues sont documentées, pas cachées.

**Preuve :** les releases contiennent une empreinte vérifiable et les notes listent les limites.

## 3. Réversibilité

Toute modification d'un profil ou d'une installation de mods doit pouvoir être annulée. Une sauvegarde précède une opération risquée.

**Preuve :** sauvegarde automatique, journal des changements et action de restauration.

## 4. Sobriété

Pas de publicité, pas de compte obligatoire, pas de télémétrie cachée, pas de surcouche inutile. L'application fait son travail et se ferme.

**Preuve :** aucune requête réseau sans action de l'utilisateur, aucun service tiers obligatoire au démarrage.

## 5. Sécurité et moindre privilège

KiwiHub demande uniquement les droits nécessaires. Les entrées externes (URL, archives, modules) sont validées. Les secrets sont chiffrés et jamais journalisés.

**Preuve :** validation stricte des liens, listes blanches d'hôtes, stockage DPAPI, refus par défaut des entrées invalides.

## 6. Respect des sources et des auteurs

Les mods restent attribués à leurs auteurs et à leurs plateformes. Aucun contournement de conditions d'utilisation, aucun repack, aucun lien d'affiliation déguisé.

**Preuve :** attribution visible, liens vers les pages d'origine, aucune modification des fichiers de mods sans nécessité.

## 7. Accessibilité et clarté

L'interface doit rester lisible, cohérente et utilisable sans documentation externe. Les messages d'erreur expliquent quoi faire, pas seulement ce qui a échoué.

**Preuve :** navigation cohérente, libellés explicites, états vides utiles.

## 8. Gouvernance ouverte

La roadmap est publique. Les décisions structurantes sont expliquées. Les retours sont lus, même quand ils ne sont pas suivis.

**Preuve :** `ROADMAP.md` mis à jour, issues et discussions ouvertes, changelog honnête.

## Ce que la charte ne promet pas

- Une compatibilité immédiate avec tous les jeux.
- Une version signée disponible immédiatement.
- Un support 24/7.
- Une synchronisation cloud.

Ces sujets sont suivis dans `ROADMAP.md`, avec leur statut réel.
