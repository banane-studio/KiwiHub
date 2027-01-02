# Maquettes visuelles KiwiHub 0.23.0 — Phase 1

Prototype isolé de validation visuelle. Aucun code applicatif, aucune version et aucun réglage réel ne sont modifiés. Toutes les données (jeux, boutiques, prix, suivis) sont fictives. Aucun appel réseau n’est effectué : les images sont des SVG générés localement, la police Inter et les mascottes sont des copies locales des assets existants.

## Ouvrir

- `bibliotheque.html` : jeu sélectionné en haut à gauche, bouton « Lancer » près du jeu, recherche, filtres par plateforme, tri et grille allégée.
- `promotions.html` : onglets « Offres du moment » / « Ma liste de suivi », recherche et filtres regroupés, offres en USD avec attribution CheapShark, fiche d’offre détaillée et suivi.

Ouvrir directement les fichiers dans Chrome. Le prototype fonctionne sans serveur ni dépendance.

## Interactions de démonstration

- Bibliothèque : cliquer une carte sélectionne le jeu sans le lancer. Les flèches, Tab, Entrée/Espace fonctionnent nativement sur les boutons. Le bouton « Lancer » affiche un message de garde-fou et n’exécute rien. Les états « Non configuré », « Non installé » et « Non pris en charge » affichent une raison explicite et adaptent les actions disponibles (`Installer`, `Dossier`).
- Promotions : les filtres, le tri et la recherche filtrent les 10 offres fictives. Les onglets se pilotent aux flèches gauche/droite, Début/Fin. Les cartes restent centrées sur l’offre : badge « Dans votre bibliothèque » et bouton « Voir l’offre » (garde-fou sans réseau), sans bouton « Lancer » systématique. La fiche offre s’ouvre au clic sur l’image, le titre ou l’icône fiche ; Échap ferme et rend le focus au déclencheur ; le focus est piégé dans la modale. Dans la fiche, « Lancer » n’est proposé que pour un jeu possédé dont la correspondance avec un jeu lançable est non ambiguë (ici Aube Sauvage et Dérive Néon) ; le bouton affiche un garde-fou sans lancement réel.
- Liste de suivi : ajout/mise à jour/retrait de cible en USD dans la fiche ou la liste (démonstration locale, sans persistance).

## États consultables par URL

Ajouter `?etat=…` au fichier :

- `bibliotheque.html?etat=chargement`
- `bibliotheque.html?etat=erreur`
- `bibliotheque.html?etat=vide`
- `promotions.html?etat=chargement`
- `promotions.html?etat=erreur`
- `promotions.html?etat=desactive`
- `promotions.html?etat=vide`
- `promotions.html?etat=suivi-vide`

## Captures

- `captures/bibliotheque-1280x720.png`
- `captures/bibliotheque-1920x1080.png`
- `captures/promotions-1280x720.png`
- `captures/promotions-1920x1080.png`
- `captures/bibliotheque-zone-selection.png` : gros plan ×2 de la zone du jeu sélectionné, recadré depuis la maquette 1280×720 (pas une vérification de mise à l’échelle système).

Captures Chrome headless, facteur d’échelle 1. La vérification à 125 % et 150 % de mise à l’échelle système n’est pas exécutée dans cet environnement.

## Contenu

- `styles.css` : langage visuel commun (jetons, boutons, champs, onglets, badges, états, modale).
- `mockup.js` : icônes SVG, illustrations fictives, données fixtures, interactions et modale.
- `assets/` : copies locales de `badge.png`, `pose-03/04/06/07.png`, `char-salut.png`, `char-question.png`, `emote-reflexion.png` et de la police Inter, issues des assets existants du dépôt.
