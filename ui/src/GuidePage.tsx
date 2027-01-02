import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { AlertTriangle, ArrowRight, BookOpen, Coffee, Compass, Gamepad2, Globe, Info, Lightbulb, Package, Puzzle, RefreshCw, Search, Settings as SettingsIcon, ShieldCheck, Tag, Wrench, X } from "lucide-react";
import type { GameInfo, PageId } from "./types";
import { EmptyState, Fold, cn } from "./lib";
import { banane } from "./banane";

// ---------------------------------------------------------------------------
// Guide complet : sections, recherche, sommaire, liens vers les ecrans
// ---------------------------------------------------------------------------

type GuideBlock =
  | { t: "p"; text: string }
  | { t: "steps"; items: string[] }
  | { t: "list"; items: string[] }
  | { t: "tip"; text: string }
  | { t: "warn"; text: string }
  | { t: "keys"; items: [string, string][] };

type GuideSection = {
  id: string;
  title: string;
  icon: ReactNode;
  intro?: string;
  blocks: GuideBlock[];
  actions?: { label: string; page: string; primary?: boolean }[];
  more?: { title: string; page: string; text: string }[];
};

const SECTIONS: GuideSection[] = [
  {
    id: "demarrage",
    title: "Démarrage rapide en 5 étapes",
    icon: <Compass size={15} />,
    intro: "KiwiHub installe, organise et lance tes mods pour plusieurs jeux (jeux Unity via Thunderstore, Minecraft Java via Modrinth/CurseForge) sans jamais toucher à tes sauvegardes.",
    blocks: [
      {
        t: "steps",
        items: [
          "**Choisis ton jeu** en haut à droite (menu déroulant du nom du jeu). S'il n'apparaît pas : « Rechercher les jeux » ou l'onglet « Catalogue de jeux ».",
          "**Crée ou choisis un profil** (menu du profil, en haut à droite) : un profil est un dossier isolé qui contient les mods et les configurations d'une partie.",
          "**Parcours le catalogue** dans « Découvrir » et clique sur « Installer » : les dépendances et le pack loader nécessaire sont ajoutés automatiquement.",
          "**Vérifie ton profil** avec « Diagnostic » (dans Mods installés) : version, Java, fichiers, dépendances. Corrige en un clic si besoin.",
          "**Lance le jeu** avec « Lancer moddé ». Si quelque chose manque, KiwiHub explique quoi faire avant de démarrer."
        ]
      },
      { t: "tip", text: "Perdu à tout moment ? Ouvre cette page avec le bouton **?** en haut à droite, ou la palette **Ctrl+K** → « Guide »." }
    ],
    actions: [
      { label: "Ouvrir Découvrir", page: "discover", primary: true },
      { label: "Catalogue de jeux", page: "games" },
      { label: "Mods installés", page: "installed" },
      { label: "Réglages", page: "settings" }
    ]
  },
  {
    id: "comprendre",
    title: "Comprendre KiwiHub (vocabulaire de base)",
    icon: <BookOpen size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Jeu** : un jeu configuré dans KiwiHub. Chaque jeu a son type (Thunderstore/Unity ou Minecraft), son loader et ses profils.",
          "**Profil** : un dossier isolé (mods, configurations, loader) pour une partie. Tu peux en avoir plusieurs par jeu (ex. « Survie », « Test ») et basculer de l'un à l'autre sans rien perdre.",
          "**Catalogue** : la liste des mods disponibles pour le jeu : Thunderstore pour les jeux Unity, Modrinth et CurseForge pour Minecraft.",
          "**Loader** : l'outil qui charge les mods dans le jeu (BepInEx, MelonLoader, BepInEx 6 IL2CPP pour Unity ; Forge, NeoForge, Fabric, Quilt, OptiFine pour Minecraft).",
          "**Mods locaux** : des fichiers que tu ajoutes toi-même (.zip, .dll, .jar) ou que tu déposes dans le dossier du profil.",
          "**Données KiwiHub** : %APPDATA%\\KiwiHub (réglages, cache, profils, corbeille, journal). En mode portable : dossier KiwiHubData à côté de l'exécutable."
        ]
      },
      { t: "tip", text: "Règle d'or : **tes sauvegardes de jeu ne sont jamais modifiées par KiwiHub**. Les écritures dans le dossier d'un jeu Unity (injection) sont sauvegardées et réversibles." }
    ]
  },
  {
    id: "jeux",
    title: "Ajouter et gérer tes jeux",
    icon: <Gamepad2 size={15} />,
    blocks: [
      { t: "p", text: "KiwiHub détecte automatiquement les jeux **réellement moddables** : jeux Unity (Mono ou IL2CPP) disposant d'un catalogue Thunderstore avec assez de vrais mods, et Minecraft Java." },
      {
        t: "steps",
        items: [
          "Menu du jeu (en haut à droite) → « Rechercher les jeux » : KiwiHub inspecte Steam, Epic, Ubisoft, Xbox, Minecraft et tes disques.",
          "Coche les jeux à ajouter puis « Ajouter la sélection ». Les doublons (plusieurs copies du même jeu) sont regroupés et la version Steam est préférée.",
          "Un jeu absent du scan ? Onglet « Catalogue de jeux » → cherche-le → « Ajouter » (nom et catalogue pré-remplis), puis indique l'exécutable.",
          "Pour modifier un jeu : Réglages → « Modifier le jeu », ou Catalogue de jeux → « Modifier » sur la carte du jeu. Le champ « Jeu Nexus Mods » accepte le nom du jeu dans l'adresse nexusmods.com/..., par exemple sonsoftheforest."
        ]
      },
      { t: "warn", text: "Les jeux Unreal, Godot, GameMaker, les jeux sans catalogue et les jeux équipés d'un anti-triche (Easy Anti-Cheat, BattlEye…) ne sont pas proposés : le modding y est impossible ou risqué." },
      { t: "tip", text: "Un jeu proposé à tort ? Décoche-le : il sera ignoré définitivement. Un jeu ajouté par erreur ? Réglages → « Retirer le jeu » (le jeu et ses fichiers ne sont pas supprimés)." }
    ]
  },
  {
    id: "unity",
    title: "Jeux Unity (Thunderstore) : installer, activer, lancer",
    icon: <Package size={15} />,
    blocks: [
      { t: "p", text: "Pour les jeux Unity, un **loader** (BepInEx, MelonLoader…) est nécessaire dans le profil : il est fourni par un « pack loader » présent dans le catalogue du jeu." },
      {
        t: "steps",
        items: [
          "Dans « Découvrir », cherche un mod puis « Installer » : KiwiHub résout les dépendances et installe aussi le pack loader s'il en faut un.",
          "Va dans « Mods installés » : chaque mod a un interrupteur actif/inactif, un cadenas (verrouiller la version) et une corbeille (désinstaller).",
          "« Vérifier les mises à jour » compare tes versions au catalogue ; « Tout mettre à jour » applique les mises à jour disponibles (les mods verrouillés sont ignorés).",
          "« Lancer moddé » vérifie d'abord le profil (loader installé, mods actifs, fichiers présents, anti-triche) et demande confirmation si quelque chose cloche.",
          "« Lancer sans mods » démarre le jeu sans charger les mods (utile pour comparer ou jouer en ligne).",
          "L'icône terminal (à droite de la barre de lancement) affiche la commande exacte qui sera exécutée."
        ]
      },
      {
        t: "list",
        items: [
          "**Où vont les fichiers ?** Les mods sont extraits dans le dossier du profil (ex. BepInEx\\plugins, Mods\\) ; seul le strict nécessaire est copié dans le dossier du jeu (winhttp.dll, doorstop_config.ini, BepInEx\\core) pour que le jeu charge le loader.",
          "**Restaurer le dossier du jeu** (Réglages → Outils) retire l'injection et remet les fichiers d'origine du jeu.",
          "**Supprimer BepInEx\\interop** (Réglages → Outils) corrige les erreurs de types après une mise à jour du jeu ; le dossier est régénéré au prochain lancement."
        ]
      }
    ],
    actions: [
      { label: "Découvrir", page: "discover", primary: true },
      { label: "Mods installés", page: "installed" },
      { label: "Réglages", page: "settings" }
    ]
  },
  {
    id: "minecraft",
    title: "Minecraft : versions, Java, mémoire et lancement",
    icon: <Coffee size={15} />,
    blocks: [
      { t: "p", text: "KiwiHub lance Minecraft **directement en Java** avec la version que tu choisis (Forge, NeoForge, Fabric, Quilt, OptiFine ou vanilla). Le dossier du profil sert de dossier de jeu : les mods de `mods\\` du profil sont chargés et les sauvegardes restent propres au profil." },
      { t: "p", text: "KiwiHub lit les versions installées dans `.minecraft\\versions` (celles du launcher officiel ou d'un autre launcher) et complète tout seul les bibliothèques, le client.jar et les assets officiels manquants (Mojang, Forge, NeoForge, Fabric)." },
      {
        t: "steps",
        items: [
          "Ouvre **Réglages → Minecraft — lancement direct** (jeu Minecraft sélectionné) et choisis la **Version à lancer** (ex. ForgeOptiFine 1.19.2, NeoForge 1.21, Fabric…).",
          "Vérifie **Java** : l'onglet « Java » montre les Java 8/16/17/21/25 requis par tes versions et les installe en un clic depuis les runtimes officiels Mojang (SHA-1 vérifié, installés dans .minecraft\\runtime, partagés avec le launcher officiel).",
          "Choisis ton **pseudo hors-ligne**, la **mémoire** allouée (2 à 16 Go ; une alerte apparaît si tu dépasses la RAM du PC) et éventuellement les **arguments JVM** (G1GC, Aikar's flags, ZGC Java 21+ ou personnalisés).",
          "Enregistre. Le catalogue Modrinth/CurseForge et le loader du catalogue se synchronisent sur la version choisie (ex. Forge + MC 1.19.2).",
          "Installe des mods depuis « Découvrir » : seuls les mods compatibles avec cette version et ce loader sont proposés.",
          "« Lancer moddé » démarre Java avec la version choisie et le dossier du profil ; « Lancer sans mods » démarre la version vanilla correspondante (même version de Minecraft, sans loader)."
        ]
      },
      {
        t: "list",
        items: [
          "**Java utilisé** : « Automatique » prend le Java requis par la version (le plus proche de la version, runtime Mojang en priorité). Tu peux forcer un Java détecté : KiwiHub refuse s'il ne correspond pas au majeur requis.",
          "**Quel Java pour quelle version ?** 1.7.10 à 1.16.5 → Java 8 ; 1.17 → Java 16 ; 1.18 à 1.20.4 → Java 17 ; 1.20.5 à 1.21.x → Java 21 ; 26.x → Java 25.",
          "**Préparation au premier lancement** : si des fichiers manquent, une carte de progression « Préparation de Minecraft » s'affiche pendant le téléchargement (client, bibliothèques, assets).",
          "**Version par profil** : un profil de modpack peut imposer sa propre version (elle est prioritaire sur le réglage du jeu et le jeu s'y adapte quand tu actives le profil)."
        ]
      },
      { t: "warn", text: "Si Java requis manque, « Lancer moddé » ouvre un message avec le bouton « Ouvrir l'onglet Java » : installe le runtime (ex. Java 21), puis relance le lancement. Aucune version n'est téléchargée à ta place en dehors des fichiers officiels de la version choisie." }
    ],
    actions: [
      { label: "Onglet Java", page: "java", primary: true },
      { label: "Réglages Minecraft", page: "settings" },
      { label: "Découvrir", page: "discover" }
    ]
  },
  {
    id: "mods",
    title: "Gérer les mods : installer, verrouiller, réparer",
    icon: <Wrench size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Fiche mod** : clique sur une carte du catalogue pour voir la description officielle, les images, les dépendances et l'onglet « Versions ».",
          "**Installer une version précise** : onglet « Versions » de la fiche → bouton « Cette version » (la version actuellement installée est marquée « installée »).",
          "**Verrouiller un mod** : cadenas dans « Mods installés ». Sa version est ignorée par « Vérifier les mises à jour » et « Tout mettre à jour ».",
          "**Désinstaller** : la corbeille place les fichiers du mod dans la corbeille KiwiHub (restaurables 7 jours, Réglages → Corbeille).",
          "**Mods locaux** : onglet « Mods locaux » → importe un .zip, .7z, .rar, .dll/.jar ou un dossier (les installeurs .exe sont refusés et jamais lancés). Le gestionnaire de fichiers du profil (Liste ou Arborescence) permet de rechercher, filtrer, trier, créer un dossier, renommer, déplacer, copier, activer/désactiver (suffixe `.disabled`, dossiers : tous les .dll/.jar internes) et supprimer vers la Corbeille Windows. En cas de conflit : Annuler, Conserver les deux ou Remplacer, jamais d'écrasement silencieux. Un fichier verrouillé (jeu en cours) affiche un message clair et reste intact. Les .jar déposés directement dans `mods\\` (Minecraft) sont détectés automatiquement (« Mods détectés dans mods\\ ») → « Ajouter » ou « Tout ajouter ».",
          "**Glisser-déposer** : dépose un .zip, .7z, .rar, .jar ou .dll sur la fenêtre KiwiHub pour l'importer dans le profil actif (128 Mo max par fichier, 5 fichiers max) ; tu peux aussi déposer un dossier (300 fichiers, 64 Mo, 8 niveaux max).",
          "**Retour à la version précédente** : dans « Mods installés », le bouton « v… » d'un mod remet la version sauvegardée dans la corbeille lors de sa dernière mise à jour ou réinstallation (la version actuelle est retirée proprement). Disponible pour toutes les sources.",
          "**Notes personnelles** : dans la fiche d'un mod, « Ma note » enregistre un mémo local (non partagé, non envoyé sur le réseau)."
        ]
      },
      { t: "p", text: "**Diagnostic du profil (Mod Doctor)** — bouton « Diagnostic » dans « Mods installés » : vérifie la version Minecraft, Java requis, Java forcé, l'exécutable et l'anti-triche, le loader, les mods actifs, les fichiers présents, les dépendances manquantes ou désactivées et les conflits réels entre mods actifs (deux mods qui fournissent le même fichier DLL/jar, ou doublons d'identifiant)." },
      {
        t: "list",
        items: [
          "« Nettoyer » : retire de la liste les entrées dont le fichier n'existe plus (le .jar manquant n'est pas recréé).",
          "« Réactiver » : rallume les dépendances désactivées d'un mod actif.",
          "« Installer » : télécharge les dépendances manquantes depuis leur source officielle.",
          "« Désactiver <mod> » (en cas de conflit) : désactive uniquement le mod choisi ; l'autre reste actif et les fichiers partagés sont conservés. Rien n'est désactivé automatiquement et « Tout réparer » ne tranche jamais un conflit à ta place.",
          "« Tout réparer » applique toutes les réparations proposées (hors conflits)."
        ]
      }
    ],
    actions: [
      { label: "Mods installés", page: "installed", primary: true },
      { label: "Mods locaux", page: "local" },
      { label: "Découvrir", page: "discover" }
    ]
  },
  {
    id: "profils",
    title: "Profils, corbeille et sauvegardes",
    icon: <ShieldCheck size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Un profil = un dossier isolé** (mods, configurations, loader). Le profil actif est utilisé pour le catalogue, les installations et le lancement.",
          "**Changer de profil** : menu du profil en haut à droite, onglet « Profils » ou palette Ctrl+K. Le choix est mémorisé pour chaque jeu.",
          "**Créer, dupliquer, renommer, supprimer** un profil depuis l'onglet « Profils ».",
          "**Partager** : « Exporter le profil actif (.zip) » et « Importer un profil (.zip) » (onglet Mods locaux).",
          "**Partage léger** (Profils → « Partager » ou Mods locaux → « Partager par code ou fichier léger ») : génère un code `KH1:` (copiable dans un message) ou un fichier `.kiwiprofile` contenant la liste des mods avec leur version exacte et, en option, les petites configs texte. « Importer un code / fichier » affiche un aperçu puis recrée un nouveau profil en téléchargeant les mods depuis leurs sources officielles. Aucun binaire, les mods locaux ne sont pas partagés.",
          "**Sauvegardes de mondes Minecraft** (Découvrir → bouton archive de la barre de lancement) : archives zip des mondes du profil, sauvegarde automatique des mondes modifiés avant chaque lancement, rotation (5 par défaut), restauration avec copie de sécurité du monde courant. Les archives restent dans `%APPDATA%\\KiwiHub\\backups\\worlds` même si le profil est supprimé.",
          "**Corbeille KiwiHub** (Réglages → Corbeille) : les profils supprimés et les mods désinstallés sont conservés 7 jours ; « Restaurer » les remet en place (un profil restauré est réactivé)."
        ]
      },
      { t: "tip", text: "Les profils peuvent être stockés ailleurs (Réglages → Dossier des profils), par exemple sur un autre disque." }
    ],
    actions: [{ label: "Profils", page: "profiles", primary: true }]
  },
  {
    id: "catalogue",
    title: "Catalogue de jeux",
    icon: <Gamepad2 size={15} />,
    blocks: [
      { t: "p", text: "L'onglet « Catalogue de jeux » liste tous les jeux couverts par Thunderstore. « Ajouter » ouvre l'ajout avec le nom et le catalogue pré-remplis (la communauté est vérifiée automatiquement) ; il ne reste qu'à indiquer l'exécutable. « Modifier » ouvre la modale du jeu déjà configuré (nom, exécutable, catalogue, domaine Nexus)." }
    ],
    actions: [{ label: "Catalogue de jeux", page: "games", primary: true }]
  },
  {
    id: "bibliotheque",
    title: "Bibliothèque multi-lanceurs (Steam, Epic Games, Ubisoft Connect, Rockstar Games, EA)",
    icon: <Gamepad2 size={15} />,
    intro: "Depuis la 0.21.0, l'onglet « Bibliothèque » réunit tous tes jeux, ceux configurés dans KiwiHub et ceux installés dans les lanceurs externes. Depuis la 0.23.0, un panneau « Jeu sélectionné » en haut à gauche regroupe l'illustration, les informations, le bouton « Lancer » et les actions utiles ; les cartes servent à choisir le jeu sans le lancer.",
    blocks: [
      {
        t: "list",
        items: [
          "**Détection en lecture seule** : Steam (libraryfolders.vdf et appmanifest_*.acf), Epic Games (manifestes .item locaux), Ubisoft Connect, Rockstar Games et EA (clés d'installation standard du registre). KiwiHub n'écrit jamais dans les dossiers des lanceurs et ne lit aucun compte, cookie ou site de lanceur.",
          "**Sélection sans lancement** : un clic ou Entrée/Espace sur une carte sélectionne le jeu. L'état sélectionné combine une bordure, la coche « Sélectionné » et l'attribut accessible `aria-pressed` ; choisir un jeu ne lance jamais rien. Les jaquettes sont affichées en entier (proportions conservées) sur un fond de remplissage cohérent, avec un avatar de secours si l'image manque.",
          "**Panneau du jeu sélectionné** : titre, plateforme, état, profil actif, éventuel identifiant Steam et actions. Le bouton primaire « Lancer » est placé près du jeu ; s'il est indisponible, une raison explicite s'affiche (non configuré, non installé ou non pris en charge) et les actions compatibles restent adaptées (`Installer`, `Ouvrir dans le lanceur`, dossier, favori). Le prix, si l'option est activée, se consulte depuis ce panneau et non sur les cartes.",
          "**Recherche, filtres et tri** : recherche par nom, filtres par plateforme avec compteurs et tri (nom, plateforme, état, mods) sont regroupés au-dessus de la grille. Les favoris (étoile, mêmes favoris que le module Web) restent accessibles sur les cartes et dans le panneau.",
          "**Fusion sans doublon** : un jeu déjà configuré dans KiwiHub et détecté dans un lanceur n'apparaît qu'une fois, par dossier d'installation normalisé. Les jeux configurés gardent leur lancement KiwiHub (profil, loader, mods) ; les jeux seulement détectés utilisent le protocole du lanceur ou l'exécutable direct.",
          "**Lancer le jeu sélectionné** : Steam `steam://run/<id>`, Epic Games `com.epicgames.launcher://apps/<id>?action=launch&silent=true`, Ubisoft Connect `uplay://launch/<id>/0`. Les protocoles EA et Rockstar ne sont pas activés faute de format vérifié : lancement par exécutable direct s'il est trouvé, sinon « Non pris en charge ».",
          "**Installer** : bouton proposé dans le panneau du jeu sélectionné uniquement pour Steam et si la liste locale des jeux possédés est disponible (sans compte) ; sinon « Ouvrir dans le lanceur » reste proposé selon le lanceur.",
          "**Ouvrir le dossier d'installation** et **Ouvrir dans le lanceur** sont disponibles dans le panneau du jeu sélectionné quand le dossier ou l'exécutable du lanceur existe. Les lanceurs GOG, Xbox, Battle.net, Amazon Games et itch.io ne sont pas détectés automatiquement : leurs jeux restent visibles s'ils sont configurés dans KiwiHub."
        ]
      },
      { t: "warn", text: "Aucun identifiant de connexion n'est demandé, lu ou stocké. Les identifiants de lanceurs sont validés strictement (lettres, chiffres, tirets ; identifiants Steam numériques) et seuls les schémas steam, com.epicgames.launcher et uplay sont autorisés par liste blanche." }
    ],
    actions: [
      { label: "Ouvrir la Bibliothèque", page: "library", primary: true },
      { label: "Catalogue de jeux", page: "games" }
    ]
  },
  {
    id: "prix-promotions",
    title: "Prix et promotions (CheapShark, Steam, IsThereAnyDeal)",
    icon: <Tag size={15} />,
    intro: "Depuis la 0.22.0, KiwiHub affiche le meilleur prix courant d'un jeu sur sa fiche (module Web) et, à la demande, sur les cartes de la bibliothèque ; depuis la 0.23.0, l'accès aux prix de la Bibliothèque est regroupé dans le panneau du jeu sélectionné. Depuis la 0.22.1, une page Promotions permet aussi de parcourir les offres du moment et de chercher n'importe quel jeu ; sa présentation a été refondue en 0.23.0. Désactivé par défaut : active-le dans Réglages > Prix et promotions.",
    blocks: [
      {
        t: "list",
        items: [
          "**Activation et pays** : réglage « Activer les prix et promotions » (désactivé par défaut), pays des prix (France par défaut, utilisé par Steam et IsThereAnyDeal ; CheapShark publie en USD).",
          "**CheapShark (principal, sans clé)** : recherche par identifiant Steam s'il est connu, sinon par titre exact ou rapprochement prudent ; en cas de doute, « Jeu non trouvé ». Offres triées par prix, sans recommandation de magasin, avec remise en pourcentage et plus bas historique quand il est fourni. Les revendeurs de clés (Instant Gaming, G2A, Kinguin, Eneba, CDKeys, Gamivo, K4G, G2Play, HRK, MMOGA…) sont filtrés avant affichage. Attribution : « Prix fournis par CheapShark ».",
          "**Steam (secondaire, optionnel)** : utilisé seulement pour les jeux dont l'identifiant Steam est connu, avec le prix du magasin Steam pour le pays choisi ; désactivable. API publique non officielle, tolérée aux erreurs et aux changements de format. Attribution : « Prix fournis par Steam ».",
          "**IsThereAnyDeal (optionnel)** : inactif sans clé personnelle ; message « Clé IsThereAnyDeal non renseignée ». La clé se saisit dans Réglages > Prix et promotions et reste chiffrée par DPAPI dans `secrets\\isthereanydeal.dpapi`, jamais dans settings.json ni dans les journaux. Attribution : « Prix fournis par IsThereAnyDeal ».",
          "**Priorité des fournisseurs** : réordonne la liste (CheapShark, Steam, IsThereAnyDeal) ; un seul fournisseur actif est interrogé par recherche, sans fusion d'offres entre sources.",
          "**Cache et retenue** : cache local de 6 h dans `price-cache\\` (dossier des données KiwiHub, jamais settings.json), requêtes mises en file et espacées par fournisseur, aucune rafale sur la grille (chargement à la demande depuis le panneau du jeu sélectionné dans la Bibliothèque, automatique sur la fiche). Erreur réseau ou limite atteinte : message discret, aucune donnée n'est devinée.",
          "**Voir l'offre** : ouvre le lien dans ton navigateur par défaut, jamais dans le WebView2 du module. Le lien est validé avant ouverture : HTTPS uniquement, hôte en liste blanche exacte (égalité stricte, jamais suffixe), port 443, sans identifiants. Lien invalide : bouton masqué. Liens CheapShark : redirection officielle `https://www.cheapshark.com/redirect?dealID=...`, sans paramètre d'affiliation KiwiHub.",
          "**Offres** : le meilleur prix, le magasin, la remise, le plus bas historique éventuel et les autres offres triées par prix sont affichés tels que fournis après filtrage ; KiwiHub ne vend rien et ne recommande aucun magasin.",
          "**Page Promotions (0.22.1, refonte visuelle en 0.23.0)** : visible seulement si les prix sont activés. Onglets accessibles au clavier « Offres du moment » et « Ma liste de suivi ». Les cartes sont centrées sur l'offre (illustration entière, titre, boutique, prix en USD, prix normal barré, réduction, note), avec badge « Dans ma bibliothèque » si le jeu est détenu, bouton « Détails » pour la fiche et « Voir l'offre » pour l'action externe ; aucun bouton « Lancer » sur les cartes. À 1280×720, la recherche, la boutique et le tri restent visibles ; prix maximum, réduction minimale et note minimale sont dans le panneau « Filtres » repliable (déployé par défaut en grande largeur). Pagination par lots de 24. Le sélecteur global jeu/profil est masqué sur cette page, car il ne filtre pas le catalogue. Réseau indisponible : état vide avec mascotte et message discret.",
          "**Fiche d'offre et bibliothèque** : la fiche s'ouvre par « Détails » ou le titre du jeu ; elle présente toutes les boutiques triées par prix, plus bas historique si fourni, le suivi et le bouton « Voir l'offre » (jamais « Lancer », faute de correspondance fiable et non ambiguë avec un jeu lançable). La marque « Dans ma bibliothèque » (badge sur la carte, rappel dans la fiche) s'affiche quand le jeu correspond à un jeu détecté (identifiant Steam ou titre exact), sans lire de compte.",
          "**Liste de suivi** : ajoute ou retire un jeu, avec un prix cible facultatif. Elle est enregistrée dans `price-watchlist.json` du dossier des données KiwiHub, jamais dans settings.json. Vérification au démarrage et à l'ouverture de la page uniquement, au plus une fois par 6 h et par lots limités ; badge sur l'entrée Promotions si un prix passe sous la cible. Aucune tâche en arrière-plan, aucune notification système.",
          "**Devise et attribution** : CheapShark publie ses prix en USD, sans conversion ; la page affiche « Prix en USD » et « Prix fournis par CheapShark ». Les offres du moment couvrent le catalogue CheapShark (les jeux gratuits ou absents comme CS2 ne sont pas référencés)."
        ]
      },
      { t: "warn", text: "Aucun compte ni mot de passe n'est demandé pour les prix ; aucune clé n'est obligatoire (CheapShark fonctionne sans clé). IsThereAnyDeal reste facultatif et nécessite ta propre clé, dont l'enregistrement de nouvelles applications est actuellement en pause. Les prix sont indicatifs : vérifie le montant final sur le site du magasin avant tout achat." }
    ],
    actions: [{ label: "Réglages", page: "settings", primary: true }]
  },
  {
    id: "modpacks",
    title: "Modpacks (.mrpack, CurseForge .zip) et instances",
    icon: <Package size={15} />,
    intro: "Un modpack devient un profil dédié (une « instance ») : ses mods, ses configurations et sa version de Minecraft sont isolés des autres profils. Le profil d'origine et tes sauvegardes ne sont jamais touchés.",
    blocks: [
      {
        t: "steps",
        items: [
          "Onglet **Mods locaux** → carte « Partager un profil » → « Importer un modpack (.mrpack) » : choisis un fichier Modrinth (.mrpack).",
          "KiwiHub lit `modrinth.index.json`, télécharge les mods depuis les URLs officielles du pack en vérifiant les empreintes SHA-1/SHA-512, extrait `overrides/` et `client-overrides/`, puis reconnaît les mods Modrinth (les autres deviennent des mods locaux).",
          "Un profil au nom du pack est créé, avec la version de Minecraft, le loader et la version à lancer du pack. Si la version correspondante n'est pas installée dans `.minecraft\\versions`, KiwiHub le signale : installe-la (launcher officiel ou Réglages → installer un loader) puis choisis-la dans Réglages → Minecraft.",
          "« Importer un modpack CurseForge (.zip) » : KiwiHub lit `manifest.json` (version Minecraft, loader, fichiers `projectID`/`fileID`, overrides), télécharge chaque fichier via l'API CurseForge (clé API requise, hash vérifiés), applique les overrides et crée un profil dédié (les mods reconnus par empreinte sont marqués Modrinth, les autres sont locaux).",
          "« Importer une instance (Prism / CurseForge) » : sélectionne le dossier d'une instance Prism Launcher, MultiMC (`mmc-pack.json`) ou CurseForge (`minecraftinstance.json`) → mods, configs, resource packs et shaders sont copiés dans un nouveau profil.",
          "« Exporter en modpack (.mrpack) » : exporte le profil actif (mods Modrinth avec hash + dépendances, autres mods et configurations en overrides). « Exporter en pack serveur (.mrpack) » marque les mods comme requis côté serveur."
        ]
      },
      { t: "tip", text: "Quand tu actives un profil de modpack, le jeu (catalogue, Réglages, Diagnostic) suit la version et le loader de ce pack. Un lancement utilise toujours la version du profil en priorité." },
      { t: "warn", text: "Un modpack importé peut demander une version de Minecraft ou de loader que tu n'as pas encore : le profil est créé quand même, mais le lancement affichera un message clair tant que la version n'est pas installée." }
    ],
    actions: [{ label: "Mods locaux", page: "local", primary: true }]
  },
  {
    id: "console",
    title: "Console en direct et assistant de crash",
    icon: <Wrench size={15} />,
    blocks: [
      { t: "p", text: "Quand tu lances un jeu, KiwiHub suit le processus et affiche sa **console en direct** : les lignes du journal s'affichent au fil de l'eau (erreurs en rouge, avertissements en orange). La console s'ouvre automatiquement, se réduit en pastille en bas à droite (statut « En cours » / « Terminé ») et propose « Arrêter » pour fermer le jeu." },
      {
        t: "list",
        items: [
          "**Minecraft** : le journal suivi est `logs\\latest.log` du profil ; **BepInEx** : `BepInEx\\LogOutput.log` ; **MelonLoader** : `MelonLoader\\Latest.log`.",
          "Un code de sortie anormal déclenche un message avec le code et te renvoie vers l'assistant de crash.",
          "**Assistant de crash** (Mods installés → « Crash ») : lit `latest.log`, le dernier `crash-reports\\crash-*.txt` et les journaux BepInEx/MelonLoader, affiche le résumé de l'erreur, les extraits, et rapproche les lignes d'erreur des mods installés.",
          "Un mod cité dans une ligne d'erreur est marqué « cité dans une erreur » : le bouton « Désactiver » l'éteint dans le profil pour tester immédiatement. Relance ensuite « Ré-analyser » ou le jeu."
        ]
      },
      { t: "tip", text: "Après avoir désactivé un mod suspect, relance le jeu : si le crash disparaît, le coupable est confirmé ; sinon réactiver-le et désactive le suivant de la liste." }
    ],
    actions: [{ label: "Mods installés (Crash)", page: "installed", primary: true }]
  },
  {
    id: "loaders",
    title: "Installer un loader et migrer un profil",
    icon: <Coffee size={15} />,
    blocks: [
      { t: "p", text: "Pas de version moddée pour ta version de Minecraft ? KiwiHub peut créer la version pour toi avec le loader officiel, sans quitter l'application." },
      {
        t: "steps",
        items: [
          "**Réglages → Minecraft — lancement direct** → « Installer un loader… ».",
          "Choisis la **version Minecraft** (parmi tes versions vanilla installées), le **loader** (Fabric, Forge, NeoForge, Quilt) et sa **version** (la dernière est proposée).",
          "Clique « Installer » : Forge/NeoForge lancent l'installeur officiel en mode headless (Java requis vérifié automatiquement) ; Fabric/Quilt récupèrent le profil officiel depuis l'API du loader. La progression s'affiche.",
          "La nouvelle version apparaît ensuite dans « Version à lancer » (Réglages → Minecraft) et dans les versions cibles de la migration.",
          "**Migrer ce profil…** (même carte) : choisis une version + loader cibles installés → « Analyser » montre les mods compatibles, incompatibles (avec la raison) et les mods locaux non migrés → « Créer le profil migré » crée une copie avec les mods réinstallés dans leur version compatible. Le profil d'origine reste intact."
        ]
      },
      { t: "p", text: "**Loaders Unity (BepInEx 5 Mono, BepInEx 6 Mono, BepInEx 6 IL2CPP, MelonLoader)** : dans Mods installés, la carte « Loader du profil » indique la variante détectée, l'état (Complet, Absent, Incomplet, Mauvais loader), la version installée et les fichiers réellement manquants pour cette variante. La vérification lit `doorstop_config.ini` avec `target_assembly` (Doorstop 4) comme avec `targetAssembly` (anciens packs 5.4.21xx) ; un profil BepInEx 6 IL2CPP correct n'est plus signalé « incomplet » à tort et son lancement n'est plus bloqué. « Installer / Réparer » retélécharge le pack officiel Thunderstore (BepInExPack, BepInExPack_IL2CPP ou MelonLoader), le réextrait sans toucher aux mods ni aux configurations, remplace aussi `doorstop_config.ini`, `.doorstop_version` et `winhttp.dll` dans le dossier du jeu (avec sauvegarde), puis réinjecte le loader. « Mettre à jour » installe la dernière version officielle quand elle est plus récente. Le Mod Doctor signale aussi un écart de variante entre le profil et le dossier du jeu." },
      { t: "warn", text: "L'installation d'un loader télécharge des fichiers officiels dans `.minecraft\\libraries` et crée une version dans `.minecraft\\versions` (comme le launcher officiel). Le Java requis par la version cible doit être présent (onglet Java)." }
    ],
    actions: [
      { label: "Réglages Minecraft", page: "settings", primary: true },
      { label: "Onglet Java", page: "java" },
      { label: "Mods installés", page: "installed" }
    ]
  },
  {
    id: "recherche",
    title: "Recherche universelle, collections, comparaison et profils existants",
    icon: <Search size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Recherche universelle** (icône radar en haut à droite ou Ctrl+K → « Recherche universelle ») : cherche dans Modrinth, dans les catalogues Thunderstore de tes jeux configurés, dans CurseForge et Nexus Mods (si leur clé API est renseignée) et dans les mods installés du profil actif ; les sources sans clé ou en erreur sont signalées sans bloquer les autres. Les recherches récentes sont conservées localement.",
          "**Filtres avancés et tri** (Découvrir) : tri (téléchargements, nom, date, popularité…), sens, catégories, exclusions, loaders, types de contenu, seuil de téléchargements et fraîcheur selon ce que chaque source accepte ; les filtres sont envoyés à l'API de la source (ou appliqués localement pour Thunderstore), la pagination « Afficher plus » complète la liste. Les catégories s'ouvrent dans un menu déroulant à cases à cocher (recherche rapide au-delà de 10 catégories, option claire « Exclure les catégories sélectionnées ») ; les loaders et types de contenu sont masqués quand la source ne les gère pas (Thunderstore, Nexus), les autres filtres non pris en charge restent grisés avec une infobulle.",
          "**Nexus Mods dans Découvrir** : si le jeu n'est pas relié à Nexus, un message discret « Nexus n'est pas disponible pour ce jeu » propose « Relier à Nexus » ; ce bouton ouvre la modale du jeu sur le champ Nexus. Sons Of The Forest est relié automatiquement (domaine sonsoftheforest) quand son domaine Nexus est vide. Le flux nxm:// reste inchangé.",
          "**Aperçu rapide** : bouton « Aperçu » sur une ligne du catalogue pour voir la fiche, installer, ajouter aux favoris ou ouvrir la fiche complète sans quitter la liste.",
          "**Collections** : dans Découvrir, coche des mods → « Collection » → donne un nom. La collection apparaît dans Mods locaux → « Collections » : « Installer » réinstalle tous ses mods (dernières versions compatibles) en un clic, la corbeille la supprime.",
          "**Téléchargement hors-ligne** : coche des mods → « Hors-ligne » télécharge les mods et leurs dépendances dans le cache ; tu pourras les installer ensuite sans réseau (le cache est vérifié par empreinte).",
          "**Comparer deux profils** (onglet Profils → « Comparer ») : choisis A (référence) et B (à aligner) → liste des mods seulement dans A, seulement dans B et des versions différentes → « Aligner B sur A » ajoute, met à jour et retire (corbeille) les mods de B pour qu'il corresponde à A.",
          "**Profils existants** (Mods locaux → « Importer un profil existant ») : KiwiHub détecte les profils Thunderstore Mod Manager, r2modman, Gale, Prism/MultiMC et CurseForge présents sur le PC et les copie dans un nouveau profil KiwiHub (les originaux ne sont pas modifiés).",
          "**Filtre « Compatible serveur »** (Découvrir) : masque les mods qui ne fonctionnent pas en multijoueur/serveur (données Modrinth)."
        ]
      }
    ],
    actions: [{ label: "Découvrir", page: "discover", primary: true }]
  },
  {
    id: "configs",
    title: "Configurations, resource packs et shaders",
    icon: <SettingsIcon size={15} />,
    blocks: [
      { t: "p", text: "**Configs** (Mods installés → « Configs ») ouvre un éditeur pour les fichiers de configuration du profil actif : `config\\` pour Minecraft, `BepInEx\\config\\` pour BepInEx (ou `MelonLoader\\UserData\\`)." },
      {
        t: "steps",
        items: [
          "Choisis un fichier à gauche (filtre possible), modifie le texte à droite puis « Enregistrer » : l'ancienne version est conservée en `.bak`.",
          "En cas d'erreur, « Restaurer .bak » remet la version précédente. « Recharger » relit le fichier sur le disque.",
          "Ferme le jeu avant de modifier une configuration, sinon tes changements peuvent être écrasés par le jeu."
        ]
      },
      { t: "p", text: "**Resource packs & shaders** (Mods locaux, Minecraft) : liste les `.zip` des dossiers `resourcepacks\\` et `shaderpacks\\` du profil actif, permet d'importer un `.zip`, d'ouvrir le dossier ou de supprimer un pack. L'activation se fait dans les options de Minecraft." }
    ],
    actions: [{ label: "Mods installés", page: "installed", primary: true }]
  },
  {
    id: "outils",
    title: "Outils : Java, entretien, diagnostic, journal",
    icon: <SettingsIcon size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Onglet Java** : Java 8/16/17/21/25 requis par tes versions, installation depuis le manifeste officiel Mojang, désinstallation des runtimes installés par KiwiHub, ouverture du dossier.",
          "**Rapport de diagnostic** (Réglages → Outils) : crée un .zip avec le rapport (jeux, Java, versions), les réglages **sans la clé API**, le journal, les auto-tests et le dernier log Minecraft — pratique pour demander de l'aide.",
          "**Espace disque & entretien** : tailles du cache des catalogues, du cache WebView2, de la corbeille, des backups d'injection, des profils et du journal ; « Vider le cache des catalogues », « Vider le cache WebView2 » (cache disque du navigateur intégré, sans toucher aux réglages, profils ni localStorage), « Vider la corbeille », « Nettoyer les anciens backups » (le dernier backup par jeu est conservé).",
          "**Mises à jour des mods au démarrage** (Réglages → Général) : option désactivée par défaut ; une fois activée, KiwiHub vérifie silencieusement les mises à jour du profil actif au démarrage et affiche un badge avec le nombre de mises à jour disponibles, sans rien installer et sans télémétrie. Le bouton « Vérifier les mises à jour » reste disponible à tout moment.",
          "**Mises à jour de KiwiHub** (Réglages → Général) : activées par défaut, désactivables ; KiwiHub interroge silencieusement l'API publique GitHub Releases officielle (canal stable uniquement, sans jeton) au plus une fois par 24 h. Réseau indisponible = silence. Les pré-releases, brouillons et versions non stables sont ignorés.",
          "**Journal** : %APPDATA%\\KiwiHub\\kiwihub.log (ou KiwiHubData\\kiwihub.log en mode portable).",
          "**Clés API CurseForge / Nexus Mods** : facultatives, chiffrées par DPAPI (utilisateur Windows) dans %APPDATA%\\KiwiHub\\secrets\\ (curseforge.dpapi, nexus.dpapi), jamais en clair dans settings.json, les logs ni les captures. Une ancienne clé CurseForge en clair est migrée automatiquement au démarrage (sauvegarde settings.json.bak).",
          "**Apparence** (Réglages) : thème clair/sombre, densité d'affichage et taille de police ; enregistré localement et appliqué immédiatement."
        ]
      }
    ],
    actions: [
      { label: "Onglet Java", page: "java" },
      { label: "Réglages", page: "settings", primary: true }
    ]
  },
  {
    id: "raccourcis",
    title: "Raccourcis clavier",
    icon: <Lightbulb size={15} />,
    blocks: [
      {
        t: "keys",
        items: [
          ["Ctrl+K", "Palette de commandes (pages, actions, jeux, profils, mods)"],
          ["Ctrl+F", "Recherche dans le catalogue affiché"],
          ["F5 / Ctrl+R", "Rafraîchir la page ou le catalogue"],
          ["Échap", "Fermer la modale ou le menu en cours"],
          ["?", "Bouton ? en haut à droite : ouvrir ce guide"]
        ]
      },
      { t: "tip", text: "**Reprendre** (barre de lancement Minecraft) : relance directement une sauvegarde du profil (Minecraft 1.20+), sans passer par le menu du jeu." },
      { t: "tip", text: "**Raccourci Bureau** (onglet Profils) : crée un raccourci qui lance le jeu immédiatement avec le profil actif (`KiwiHub.exe --launch=jeu/profil`), sans ouvrir l'interface." }
    ]
  },
  {
    id: "faq",
    title: "Dépannage et questions fréquentes",
    icon: <Info size={15} />,
    blocks: [
      { t: "p", text: "**« Java 21 est requis pour cette version »** — Va dans l'onglet Java et clique « Installer (Mojang) » sur la ligne Java 21 (ou « Installer les manquants »), puis relance le lancement." },
      { t: "p", text: "**« Aucun mod actif dans ce profil »** — Le profil ne contient aucun mod activé : le jeu se lancera sans mods. Installe des mods depuis Découvrir ou active-les dans Mods installés ; confirme « Lancer » pour jouer sans mods." },
      { t: "p", text: "**« Choisis la version Minecraft à lancer »** — Réglages → Minecraft → Version à lancer. Le catalogue se synchronise ensuite sur cette version." },
      { t: "p", text: "**« Exécutable introuvable » (jeu Unity)** — Réglages → Modifier le jeu → indique le bon .exe. Pour Minecraft, l'exécutable est optionnel : KiwiHub lance Java directement." },
      { t: "p", text: "**Le jeu Unity ne démarre pas ou plante après une mise à jour du jeu** — Réglages → Outils → « Supprimer BepInEx\\interop », puis relance. Vérifie aussi le loader dans « Diagnostic »." },
      { t: "p", text: "**Un mod a disparu ou un .jar manque** — Ouvre « Diagnostic » : les entrées sans fichiers sont signalées et peuvent être nettoyées ; réinstalle le mod depuis le catalogue si besoin. Un mod désinstallé peut être restauré depuis la corbeille (7 jours)." },
      { t: "p", text: "**Windows SmartScreen / antivirus bloque winhttp.dll ou l'injection** — C'est le fonctionnement normal de BepInEx (proxy Doorstop). Autorise le fichier ou restaure le dossier du jeu depuis Réglages → Outils si tu ne veux plus modder ce jeu." },
      { t: "p", text: "**Le catalogue CurseForge est vide** — Ajoute ta clé API dans Réglages → Général (champ masqué). Sans clé, Modrinth reste disponible et CurseForge propose un repli manuel pour les téléchargements." },
      { t: "p", text: "**Opération annulée / installation impossible** — Une seule installation à la fois : attends la fin de l'opération en cours. Vérifie ta connexion ; les téléchargements viennent uniquement des sources officielles (Thunderstore, Modrinth, CurseForge, Mojang, Forge, NeoForge, Fabric)." },
      { t: "p", text: "**Où sont mes données / comment sauvegarder KiwiHub ?** — %APPDATA%\\KiwiHub (settings.json, profiles, cache, backups ; corbeille dans trash). En mode portable, tout est dans KiwiHubData à côté de l'exe. Le bouton « Dossier des données » (Réglages → Outils) l'ouvre." },
      { t: "p", text: "**Un modpack importé ne se lance pas / version introuvable** — Le pack demande une version de Minecraft et un loader précis. Installe-les (Réglages → « Installer un loader… » ou launcher officiel), puis choisis la version dans Réglages → Minecraft. Le profil du pack s'y adapte automatiquement." },
      { t: "p", text: "**Le jeu plante au démarrage** — Ouvre Mods installés → « Crash » : l'assistant lit les journaux et te propose de désactiver le mod cité dans l'erreur. Tu peux aussi suivre les lignes en direct dans la console pendant le lancement." },
      { t: "p", text: "**Un fichier de configuration ne semble pas pris en compte** — Vérifie que le jeu est fermé avant d'enregistrer (Configs), puis relance-le. « Restaurer .bak » remet la version précédente si besoin." }
    ]
  },
  {
    id: "glossaire",
    title: "Glossaire",
    icon: <BookOpen size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Loader** : programme qui charge les mods au démarrage du jeu (BepInEx, MelonLoader, Forge, NeoForge, Fabric, Quilt, OptiFine).",
          "**Pack loader** : paquet du catalogue qui installe le loader dans le profil (ex. BepInExPack, MelonLoader).",
          "**Dépendance** : mod requis par un autre mod ; KiwiHub les installe automatiquement.",
          "**Instance / Pack** : profil dédié à un modpack (version Minecraft, loader et mods propres).",
          "**Runtime Java** : l'environnement Java qui exécute Minecraft (Java 8, 16, 17, 21 ou 25).",
          "**Arguments JVM** : options passées à Java pour les performances (G1GC, ZGC, Aikar's flags…).",
          "**.minecraft** : dossier de Minecraft (%APPDATA%\\.minecraft) : versions, bibliothèques, assets, runtimes.",
          "**Cache** : copies locales des catalogues et du manifeste Java pour un affichage rapide / hors-ligne.",
          "**SHA-1** : empreinte de fichier utilisée pour vérifier qu'un téléchargement est intact.",
          "**SHA256** : empreinte plus forte, obligatoire pour les mises à jour de KiwiHub (comparée au champ digest de l'asset GitHub).",
          "**MD5** : empreinte Thunderstore vérifiée quand l'API ou le CDN la fournit ; elle contrôle l'intégrité du fichier, pas l'authenticité de la source.",
          "**Corbeille** : espace de 7 jours pour restaurer mods et profils supprimés."
        ]
      }
    ]
  },
  {
    id: "maj-kiwihub",
    title: "Mises à jour de KiwiHub et intégrité des téléchargements",
    icon: <RefreshCw size={15} />,
    blocks: [
      {
        t: "list",
        items: [
          "**Vérification au démarrage** : KiwiHub interroge uniquement `https://api.github.com/repos/banane-studio/KiwiHub/releases/latest` (HTTPS, hôte `api.github.com`, sans jeton), au plus une fois par 24 h, canal stable uniquement. Désactivable dans Réglages → Général ; réseau indisponible = silence.",
          "**Bannière discrète** : quand une version plus récente existe, une bannière « Version X disponible » propose « Voir les notes » (Markdown nettoyé) et « Télécharger et installer ». Rien n'est téléchargé ni installé sans ton action ; tu confirmes toujours l'installation et la relance.",
          "**Téléchargement vérifié** : HTTPS uniquement, port 443, hôtes autorisés en égalité stricte `github.com`, `objects.githubusercontent.com` et `release-assets.githubusercontent.com` (toute redirection vers un autre hôte est refusée, 5 redirections maximum), plafond de taille (256 Mo) et SHA256 obligatoire comparé au champ `digest` de l'asset. Empreinte absente ou différente = refus clair et fichier temporaire supprimé.",
          "**Remplacement sûr** : l'ancien exécutable est conservé dans `KiwiHub.exe.old`, le nouvel exécutable est placé à côté, puis un processus auxiliaire copié dans un dossier temporaire dédié (`%TEMP%\\KiwiHub\\UpdateHelper`, nom unique) remplace le fichier après la fermeture de KiwiHub et relance l'application. Le helper ne s'exécute jamais depuis le dossier de `KiwiHub.exe` ; son chemin et son SHA256 sont vérifiés avant lancement, et sa copie temporaire est supprimée après usage. Depuis la 0.20.3, ce nettoyage réessaie jusqu'à 20 fois (avec une courte pause) pour éviter de laisser un dossier vide résiduel dans `%TEMP%\\KiwiHub\\UpdateHelper`. En cas d'échec, l'ancienne version est restaurée et relancée, avec un message clair. Les réglages, profils et données utilisateur ne sont jamais touchés.",
          "**Notes de version** : affichées une seule fois au premier lancement de la version, fermables ; la version vue est mémorisée dans les réglages.",
          "**Signature** : optionnelle lors de la publication (signtool si les variables KIWIHUB_SIGN_CERT et KIWIHUB_SIGN_PASSWORD sont fournies). Sans signature, Windows SmartScreen peut afficher un avertissement au lancement.",
          "**Thunderstore (MD5)** : quand l'API ou l'ETag du CDN fournit un MD5, il est vérifié après téléchargement et lors de la réutilisation du cache. Un hash différent entraîne un refus avec message clair et la suppression du fichier temporaire. MD5 = intégrité, pas authenticité : il ne prouve pas que le fichier vient de l'auteur.",
          "**Mise à jour depuis la 0.20.0 ou la 0.20.1** : leur mise à jour automatique échoue (redirection refusée en 0.20.0, helper verrouillé par Windows en 0.20.1). Installe la 0.20.2 (ou une version plus récente) à la main depuis la [release GitHub](https://github.com/banane-studio/KiwiHub/releases/tag/v0.20.2) ; les versions suivantes se mettent à jour normalement."
        ]
      }
    ]
  },
  {
    id: "telechargements-nxm",
    title: "Téléchargements nxm://, archives et installeurs",
    icon: <Package size={15} />,
    intro: "KiwiHub 0.20.3 vérifie le contenu réel des fichiers téléchargés par un lien nxm:// avant de les installer.",
    blocks: [
      { t: "list", items: [
        "**Détection réelle** : ZIP (inchangé), 7z et RAR, installeur EXE (en-tête MZ), page HTML, fichier vide, archive invalide ou tronquée. L'extension annoncée ne suffit pas : seuls les premiers octets comptent.",
        "**Archives 7z et RAR** : extraites avec SharpCompress, avec la même liste blanche par loader que les ZIP, le refus du zip-slip et des chemins absolus, la limite de 20 000 entrées, 512 Mo par fichier, 2 Go au total, 64 Mo de ratio et un taux de compression maximal de 200 ; les archives chiffrées sont refusées.",
        "**Installeur EXE** : jamais lancé automatiquement. Le fichier est conservé dans le dossier `downloads` de KiwiHub ; la fenêtre « Installeur détecté » affiche le nom, la taille et le SHA256, avec « Ouvrir le dossier » et « Lancer l'installeur ». Chaque lancement demande une confirmation KiwiHub (Non par défaut). KiwiHub ne sait pas ce que l'installeur modifie : vérifie l'éditeur avant de l'ouvrir.",
        "**Téléchargement invalide** : une page HTML, un fichier vide ou une réponse tronquée par rapport au `Content-Length` annoncé est refusé, avec un message clair (type détecté) et le fichier temporaire supprimé.",
        "**Format non pris en charge** : un fichier inconnu ou une archive corrompue affiche « Format non pris en charge » avec le type détecté, sans jamais installer ni lancer quoi que ce soit.",
        "**Sécurité** : aucune clé nxm, clé API ou URL signée dans les messages, l'état ou les journaux. L'allowlist Nexus reste `files.nexus-cdn.com` (HTTPS uniquement, redirections refusées)."
      ] },
      { t: "tip", text: "Un lien nxm:// ne lance jamais d'installeur par lui-même : tu gardes la main depuis la fenêtre « Installeur détecté » ou le dossier `downloads`." }
    ]
  },
  {
    id: "modules",
    title: "Modules",
    icon: <Puzzle size={15} />,
    intro: "KiwiHub 0.20.3 améliore l'onglet Web : conservation de la page en arrière-plan, pages récentes de session, grille et profils de jeux, favoris persistants et réglages de confidentialité (protection contre les traqueurs et bloqueur de publicités). Le module Web reste activable ou désactivable dans Réglages > Modules.",
    blocks: [
      { t: "p", text: "**Format d'un module** : un dossier `Modules/<id>/` contenant un fichier `module.json` embarqué dans l'exécutable (ressource `modules/<id>/module.json`). Champs : `schemaVersion` (1), `id` (minuscules, chiffres et tirets), `name`, `version` (semver), `description`, `permissions` (parmi `browser`, `external-open`, `nxm-handoff`), `entry` (identifiant de page) et `menu` avec `id`, `label`, `icon` et `order` (ordre d'affichage). Exemple pour le module Web : `id: web`, `entry: web`, `menu.label: Web`, `permissions: browser, external-open, nxm-handoff`." },
      { t: "p", text: "**Seuls les modules livrés avec KiwiHub existent** : le registre ne lit que les descripteurs embarqués. Aucun module externe n'est découvert, téléchargé, installé ou signé pour l'instant (idées notées dans IDEAS.md). Valeur par défaut sûre : un module livré est actif sauf désactivation explicite dans **Réglages > Modules** ; un module désactivé ne charge rien (ni WebView2, ni requête) et son onglet disparaît du menu." },
      { t: "list", items: [
        "**Grille de jeux** : la page d'accueil de l'onglet Web affiche une carte par jeu (image de l'exe, jaquette locale, avatar KiwiHub de secours ou mascotte, nom, nombre de mods installés, loader, profil actif). Le jeu actif apparaît en premier, un champ de recherche filtre la grille et les favoris épinglés par une étoile sont conservés dans les réglages. Une mascotte Banane Asset Library illustre l'accueil, l'absence de jeu et une recherche vide.",
        "**Navigateur intégré** : barre d'adresse, précédent, suivant, recharger, accueil et « Ouvrir dans le navigateur par défaut ».",
        "**Conservation de la page Web en arrière-plan** : au changement d'onglet, la page est masquée sans détruire la WebView2 (URL, historique et position conservés) puis restaurée au retour. Le réglage « Conserver la page Web en arrière-plan » (Réglages > Modules > Web) est activé par défaut. Désactivé, le changement d'onglet libère la WebView2 (mémoire rendue) et le retour à l'onglet Web rouvre l'accueil.",
        "**Pages récentes** : section « Pages récentes » sur l'accueil, 20 entrées maximum (titre et domaine autorisé, jamais l'URL complète), en mémoire uniquement, vidée avec la WebView2 ou à la désactivation du module, jamais écrite sur disque. Un clic rouvre la page.",
        "**Domaines autorisés** (HTTPS uniquement, domaine exact ou sous-domaine précédé d'un point, revérifié à chaque navigation et redirection) : nexusmods.com, thunderstore.io, modrinth.com, curseforge.com et leurs sous-domaines officiels. La connexion Nexus utilise users.nexusmods.com (et OAuth users.nexusmods.com/oauth), déjà couvert ; aucun domaine tiers n'est nécessaire. Les autres liens http/https s'ouvrent dans le navigateur par défaut.",
        "**Isolation** : second WebView2 sans aucun accès au pont AppBridge, profil séparé `%LOCALAPPDATA%\\KiwiHub\\WebView2Modules\\web`, cookies de session conservés pour rester connecté à Nexus, mots de passe et autofill désactivés, popups, téléchargements et permissions refusés.",
        "**Profils de jeux** : un clic sur une carte ouvre la page du jeu (bandeau avec image et informations, boutons Nexus Mods, Thunderstore, Modrinth, CurseForge, retour à la grille). Sans domaine Nexus renseigné, le bouton devient « Configurer le domaine » et ouvre Réglages > Jeu sur le champ Nexus.",
        "**Confidentialité Web (Réglages > Modules > Web)** : niveau de protection contre les traqueurs Désactivée / Basique / Équilibrée (défaut) / Stricte via PreferredTrackingPreventionLevel, avec EnableTrackingPrevention activé à la création de l'environnement. Bloqueur de publicités et de traqueurs optionnel (activé par défaut) via WebResourceRequested et une liste courte embarquée ; les quatre domaines autorisés, la connexion Nexus (users.nexusmods.com, OAuth) et les CDN indispensables ne sont jamais bloqués. Compteur discret « X requêtes bloquées », sans journaliser d'URL complète. La protection et le bloqueur sont lus à la création ou au rechargement du WebView2 ; le réglage de conservation de la page s'applique immédiatement.",
        "**Liens nxm://** : un clic dans le navigateur intégré est transmis tel quel au flux nxm:// existant de KiwiHub, sans modification. Les clés et paramètres nxm ne sont ni journalisés, ni conservés dans l'historique, ni affichés dans les erreurs. Depuis la 0.20.3, le fichier reçu est analysé (ZIP, 7z, RAR, installeur EXE, HTML, vide ou tronqué) : voir la section « Téléchargements nxm://, archives et installeurs »."
      ] },
      { t: "tip", text: "Pour couper complètement le module Web : **Réglages > Modules** puis désactive le module. La WebView2 du module est détruite et plus aucune requête n'est émise par le module tant qu'il reste désactivé." }
    ]
  },
  {
    id: "autotests",
    title: "Auto-tests, mode portable et nouveautés",
    icon: <Search size={15} />,
    blocks: [
      { t: "p", text: "KiwiHub embarque des auto-tests accessibles en ligne de commande : `KiwiHub.exe --selftest`, `--selftest-install`, `--selftest-cw`, `--selftest-mc`, `--selftest-games`, `--selftest-scan`, `--selftest-bridge`, `--selftest-minecraft`, `--selftest-java`. Les résultats sont écrits dans %APPDATA%\\KiwiHub\\selftest*.txt (aucun jeu n'est lancé)." },
      { t: "p", text: "La 0.20.4 étend `--selftest-bridge` (312 contrôles OK) : variantes réelles BepInEx 5 Mono, BepInEx 6 Mono et IL2CPP (fichiers manquants ciblés, réparation Doorstop avec sauvegarde, lecture des deux formats de doorstop_config.ini, lancement non bloqué), gestionnaire de fichiers des Mods locaux (liste, dossiers, conflits Annuler/Conserver les deux/Remplacer, noms et chemins interdits, jonction refusée, copier/déplacer/renommer, activer/désactiver fichiers et dossiers, verrou, Corbeille Windows, imports 7z/RAR et dossier, refus des EXE, isolement du module Web)." },
      { t: "p", text: "La 0.21.0 étend `--selftest-bridge` (340 contrôles OK) : bibliothèque multi-lanceurs avec détection Steam multibibliothèques, manifestes Epic, entrées Ubisoft/Rockstar/EA sur dossiers synthétiques, fusion sans doublon par dossier normalisé, validation stricte des identifiants (injection refusée), liste blanche fermée des protocoles (steam, com.epicgames.launcher, uplay), installation Steam conditionnée à une liste locale des jeux possédés, favoris de bibliothèque et vérification qu'aucune écriture n'a lieu dans les dossiers des lanceurs." },
      { t: "p", text: "La 0.22.0 étend `--selftest-bridge` (377 contrôles OK) : prix et promotions avec serveurs simulés CheapShark, Steam et IsThereAnyDeal (aucun appel réseau dans les auto-tests), cache local de 6 h et expiration, espacement des requêtes et cooldown après HTTP 429, clé IsThereAnyDeal absente puis chiffrée DPAPI sans fuite dans l'état, le cache, settings.json ou le journal, jeu non trouvé et titres ambigus, revendeurs de clés filtrés, validation des liens (http refusé, hôte hors liste, suffixe usurpé, port inattendu, userinfo), ouverture dans le navigateur par défaut et jamais dans le WebView2." },
      { t: "p", text: "La 0.22.1 étend `--selftest-bridge` (407 contrôles OK) : catalogue de promotions avec serveurs simulés (offres, recherche, filtres, tris, pagination, cache 6 h, débit et 429, fiche multi-boutiques, marque « Dans ma bibliothèque », liste de suivi `price-watchlist.json` avec prix cible, badge et vérification par lots au plus une fois par 6 h, revendeurs filtrés, validation des liens, fonction désactivée, aucune fuite de clé, chemin ou secret dans l'état, le suivi, settings.json ou le journal)." },
      { t: "p", text: "La 0.23.0 applique une refonte visuelle ciblée à la Bibliothèque et à Promotions, ainsi qu'une harmonisation de la coque et de quelques composants communs (focus visible, états désactivés, boutons primaires, états vides). Les intérieurs des autres pages et la refonte dédiée des dialogues restent reportés ; `--selftest-bridge` reste à 407 contrôles OK. Limites de validation : mise à l'échelle système 125 % / 150 % non testée, parcours 0.23 exécutés dans l'exécutable portable avec pont simulé ; l'autotest hérité `--selftest-minecraft` lit en lecture seule les installations Minecraft/Java locales." },
      { t: "p", text: "Assets Banane 0.20.4 : 39 PNG supplémentaires (poses de la mascotte, icônes in-app, stickers, badges, bannière) sont intégrés localement dans l'interface — toasts, états vides, Guide, Réglages et À propos, notes de version, bannière de mise à jour et accueil. Les fichiers sont compressés (≤ 512 px, bannière 716×136 exceptée), sans métadonnée ni référence distante ; le détail et les poids figurent dans LISEZ-MOI.txt." },
      { t: "tip", text: "Mode portable : crée un fichier vide `portable.txt` à côté de KiwiHub.exe (ou variable KIWIHUB_PORTABLE=1) pour ranger toutes les données dans `KiwiHubData` à côté de l'exécutable. Pratique pour une clé USB." }
    ]
  }
];

// ---------------------------------------------------------------------------
// Rendu du texte enrichi : `code` et **gras**
// ---------------------------------------------------------------------------

function Rich({ text }: { text: string }) {
  const parts = useMemo(() => {
    const out: ReactNode[] = [];
    const re = /(`[^`]+`|\*\*[^*]+\*\*)/g;
    let last = 0;
    let m: RegExpExecArray | null;
    let i = 0;
    while ((m = re.exec(text))) {
      if (m.index > last) out.push(text.slice(last, m.index));
      const tok = m[0];
      if (tok.startsWith("`")) {
        out.push(
          <code key={i++} className="font-mono text-[11.5px] bg-white/[0.07] border border-line rounded-[5px] px-1 py-0.5 text-ink-soft break-all">
            {tok.slice(1, -1)}
          </code>
        );
      } else {
        out.push(
          <strong key={i++} className="text-ink font-semibold">
            {tok.slice(2, -2)}
          </strong>
        );
      }
      last = m.index + tok.length;
    }
    if (last < text.length) out.push(text.slice(last));
    return out;
  }, [text]);
  return <>{parts}</>;
}

function Block({ b }: { b: GuideBlock }) {
  if (b.t === "p") {
    return (
      <p className="text-[13px] text-ink-soft leading-relaxed">
        <Rich text={b.text} />
      </p>
    );
  }
  if (b.t === "tip") {
    return (
      <div className="rounded-[11px] border border-kiwi/25 bg-kiwi/[0.05] px-3.5 py-2.5 text-[12.5px] text-ink-soft leading-relaxed flex items-start gap-2.5">
        <Lightbulb size={15} className="text-kiwi mt-0.5 shrink-0" />
        <span>
          <Rich text={b.text} />
        </span>
      </div>
    );
  }
  if (b.t === "warn") {
    return (
      <div className="rounded-[11px] border border-warn/25 bg-warn/[0.05] px-3.5 py-2.5 text-[12.5px] text-ink-soft leading-relaxed flex items-start gap-2.5">
        <AlertTriangle size={15} className="text-warn mt-0.5 shrink-0" />
        <span>
          <Rich text={b.text} />
        </span>
      </div>
    );
  }
  if (b.t === "steps") {
    return (
      <ol className="flex flex-col gap-2">
        {b.items.map((it, i) => (
          <li key={i} className="flex items-start gap-2.5 text-[13px] text-ink-soft leading-relaxed">
            <span className="w-[22px] h-[22px] rounded-full bg-kiwi/12 border border-kiwi/25 text-kiwi text-[11.5px] font-extrabold flex items-center justify-center shrink-0 mt-[1px] tabular-nums">{i + 1}</span>
            <span className="min-w-0 flex-1">
              <Rich text={it} />
            </span>
          </li>
        ))}
      </ol>
    );
  }
  if (b.t === "list") {
    return (
      <ul className="flex flex-col gap-2">
        {b.items.map((it, i) => (
          <li key={i} className="flex items-start gap-2.5 text-[13px] text-ink-soft leading-relaxed">
            <span className="w-[6px] h-[6px] rounded-full bg-kiwi shrink-0 mt-[7px]" />
            <span className="min-w-0 flex-1">
              <Rich text={it} />
            </span>
          </li>
        ))}
      </ul>
    );
  }
  return (
    <div className="flex flex-col gap-2">
      {b.items.map(([k, v], i) => (
        <div key={i} className="flex items-start gap-3 text-[13px] text-ink-soft">
          <span className="kbd shrink-0 mt-[1px]">{k}</span>
          <span>
            <Rich text={v} />
          </span>
        </div>
      ))}
    </div>
  );
}

// ---------------------------------------------------------------------------

export default function GuidePage({ game, onNavigate }: { game: GameInfo | null; onNavigate: (page: string) => void }) {
  const [q, setQ] = useState("");
  const [active, setActive] = useState(SECTIONS[0].id);
  const refs = useRef<Record<string, HTMLElement | null>>({});

  const filtered = useMemo(() => {
    const t = Fold(q).trim();
    if (!t) return SECTIONS;
    return SECTIONS.filter((s) => {
      const hay = Fold([s.title, s.intro ?? "", ...s.blocks.flatMap((b) => (b.t === "keys" ? b.items.map(([k, v]) => k + " " + v) : b.t === "p" || b.t === "tip" || b.t === "warn" ? [b.text] : b.items))].join(" "));
      return t.split(/\s+/).every((w) => hay.includes(w));
    });
  }, [q]);

  useEffect(() => {
    const onScroll = () => {
      let cur = "";
      for (const s of filtered) {
        const el = refs.current[s.id];
        if (el && el.getBoundingClientRect().top <= 140) cur = s.id;
      }
      if (cur) setActive(cur);
    };
    window.addEventListener("scroll", onScroll, true);
    return () => window.removeEventListener("scroll", onScroll, true);
  }, [filtered]);

  const goto = (id: string) => {
    setActive(id);
    const el = refs.current[id];
    if (el) el.scrollIntoView({ behavior: "smooth", block: "start" });
  };

  return (
    <div className="grid grid-cols-1 xl:grid-cols-[260px_minmax(0,1fr)] gap-4 items-start">
      {/* Sommaire */}
      <div className="card p-4 xl:sticky xl:top-0">
        <div className="flex items-center gap-2 mb-3">
          <img src={banane.stickerIdee} alt="" draggable={false} data-asset="guide-idee" className="w-8 h-8 object-contain shrink-0 select-none" />
          <div className="min-w-0">
            <div className="text-[13px] font-bold tracking-tight">Guide KiwiHub</div>
            <div className="text-[11px] text-faint">Tout comprendre, pas à pas</div>
          </div>
        </div>
        <div className="relative mb-3">
          <Search size={14} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
          <input value={q} onChange={(e) => setQ(e.target.value)} placeholder="Rechercher dans le guide…" className="input h-9 pl-8 pr-8 text-[12.5px]" spellCheck={false} />
          {q.length > 0 && (
            <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setQ("")} title="Effacer">
              <X size={13} />
            </button>
          )}
        </div>
        <nav className="flex flex-col gap-0.5 max-h-[52vh] overflow-y-auto pr-1">
          {filtered.map((s) => (
            <button
              key={s.id}
              onClick={() => goto(s.id)}
              className={cn(
                "flex items-center gap-2 px-2.5 py-2 rounded-[9px] text-left text-[12.5px] transition-colors",
                active === s.id ? "bg-kiwi/[0.1] text-ink font-semibold" : "text-muted hover:bg-white/[0.04] hover:text-ink-soft"
              )}
            >
              <span className={active === s.id ? "text-kiwi shrink-0" : "text-faint shrink-0"}>{s.icon}</span>
              <span className="truncate">{s.title}</span>
            </button>
          ))}
          {filtered.length === 0 && <div className="text-[12px] text-faint px-2 py-3">Aucune section ne correspond à « {q} ».</div>}
        </nav>
        {game && (
          <div className="mt-3 pt-3 border-t border-line text-[11.5px] text-faint leading-relaxed">
            Jeu actif : <span className="text-ink-soft font-semibold">{game.name}</span>
            {game.isMinecraft ? " · Minecraft (Java)" : game.community ? ` · Thunderstore · ${game.community}` : ""}
          </div>
        )}
      </div>

      {/* Contenu */}
      <div className="flex flex-col gap-4 min-w-0">
        {!q.trim() && (
          <div className="card overflow-hidden p-4 flex flex-col sm:flex-row items-center gap-4" data-guide-hero>
            <img src={banane.banniere} alt="" draggable={false} data-asset="guide-banner" className="w-full sm:w-[340px] h-auto object-contain rounded-[10px] select-none" />
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-2 mb-1">
                <img src={banane.badgeBouclier} alt="" draggable={false} data-asset="guide-badge" className="w-7 h-7 object-contain select-none" />
                <div className="text-[14px] font-extrabold tracking-tight">Guide KiwiHub</div>
              </div>
              <div className="text-[12.5px] text-muted leading-relaxed">
                Tous les écrans expliqués pas à pas : prise en main, jeux Unity et Minecraft, loaders (dont BepInEx 6 Mono et IL2CPP), gestionnaire de fichiers des mods locaux, profils, sauvegardes, dépannage et confidentialité.
              </div>
            </div>
          </div>
        )}
        {filtered.length === 0 && (
          <div className="card">
            <EmptyState pose={2} title="Aucun résultat dans le guide" text={`Aucune section ne contient « ${q} ». Essaie un mot plus simple (java, profil, mod, lancer, corbeille…).`}>
              <button className="btn" onClick={() => setQ("")}>
                Effacer la recherche
              </button>
            </EmptyState>
          </div>
        )}
        {filtered.map((s) => (
          <section
            key={s.id}
            ref={(el) => {
              refs.current[s.id] = el;
            }}
            id={"guide-" + s.id}
            className="card p-5 scroll-mt-4"
          >
            <div className="flex items-start gap-3 mb-3">
              <div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">{s.icon}</div>
              <div className="min-w-0 flex-1">
                <h2 className="text-[15px] font-extrabold tracking-tight leading-snug">{s.title}</h2>
                {s.intro && (
                  <p className="text-[12.5px] text-muted leading-relaxed mt-1">
                    <Rich text={s.intro} />
                  </p>
                )}
              </div>
            </div>
            <div className="flex flex-col gap-3">
              {s.blocks.map((b, i) => (
                <Block key={i} b={b} />
              ))}
            </div>
            {s.actions && s.actions.length > 0 && (
              <div className="flex flex-wrap gap-2 mt-4 pt-3.5 border-t border-line">
                {s.actions.map((a) => (
                  <button key={a.page + a.label} className={cn("btn btn-sm", a.primary && "btn-primary")} onClick={() => onNavigate(a.page)}>
                    {a.label} <ArrowRight size={13} />
                  </button>
                ))}
              </div>
            )}
          </section>
        ))}
      </div>
    </div>
  );
}
