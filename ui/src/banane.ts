// Banane Asset Library (découpes universelles intégrées hors ligne, sans référence distante).
// Chaque import est résolu par Vite et embarqué dans l'exécutable.
import charDebout from "./assets/mascot/char-01-debout.png";
import charAssis from "./assets/mascot/char-02-assis.png";
import charMarche from "./assets/mascot/char-03-marche.png";
import charCourse from "./assets/mascot/char-04-course.png";
import charBravo from "./assets/mascot/char-05-bravo.png";
import charEtoiles from "./assets/mascot/char-06-etoiles.png";
import charQuestion from "./assets/mascot/char-question.png";
import charMeditation from "./assets/mascot/char-08-meditation.png";
import charTrebuche from "./assets/mascot/char-09-trebuche.png";
import charSalut from "./assets/mascot/char-salut.png";

import inappCheck from "./assets/mascot/inapp-check.png";
import inappCroix from "./assets/mascot/inapp-croix.png";
import inappQuestion from "./assets/mascot/inapp-question.png";
import inappCloche from "./assets/mascot/inapp-cloche.png";
import inappEngrenage from "./assets/mascot/inapp-engrenage.png";
import inappDossier from "./assets/mascot/inapp-dossier.png";
import inappCadenas from "./assets/mascot/inapp-cadenas.png";
import inappEtoile from "./assets/mascot/inapp-etoile.png";
import inappPlus from "./assets/mascot/inapp-plus.png";
import inappCorbeille from "./assets/mascot/inapp-corbeille.png";
import inappHorloge from "./assets/mascot/inapp-horloge.png";
import inappListe from "./assets/mascot/inapp-liste.png";
import inappFiltre from "./assets/mascot/inapp-filtre.png";
import inappImage from "./assets/mascot/inapp-image.png";
import inappLien from "./assets/mascot/inapp-lien.png";
import inappPartage from "./assets/mascot/inapp-partage.png";
import inappProfil from "./assets/mascot/inapp-profil.png";
import inappMaison from "./assets/mascot/inapp-maison.png";
import inappLoupe from "./assets/mascot/inapp-loupe.png";
import inappDownload from "./assets/mascot/inapp-download.png";
import inappCrayon from "./assets/mascot/inapp-crayon.png";

import stickerIdee from "./assets/mascot/sticker-idee.png";
import stickerGene from "./assets/mascot/sticker-gene.png";
import stickerPouce from "./assets/mascot/sticker-pouce.png";
import stickerFete from "./assets/mascot/sticker-fete.png";
import badgeEtoile from "./assets/mascot/badge-etoile.png";
import badgeCoeur from "./assets/mascot/badge-coeur.png";
import badgeEclair from "./assets/mascot/badge-eclair.png";
import badgeBouclier from "./assets/mascot/badge-bouclier.png";
import miniBananes from "./assets/mascot/mini-bananes.png";
import banniere from "./assets/mascot/banane-banniere.png";

export const banane = {
  charDebout,
  charAssis,
  charMarche,
  charCourse,
  charBravo,
  charEtoiles,
  charQuestion,
  charMeditation,
  charTrebuche,
  charSalut,
  inappCheck,
  inappCroix,
  inappQuestion,
  inappCloche,
  inappEngrenage,
  inappDossier,
  inappCadenas,
  inappEtoile,
  inappPlus,
  inappCorbeille,
  inappHorloge,
  inappListe,
  inappFiltre,
  inappImage,
  inappLien,
  inappPartage,
  inappProfil,
  inappMaison,
  inappLoupe,
  inappDownload,
  inappCrayon,
  stickerIdee,
  stickerGene,
  stickerPouce,
  stickerFete,
  badgeEtoile,
  badgeCoeur,
  badgeEclair,
  badgeBouclier,
  miniBananes,
  banniere
};

// Poses historiques (PoseImg / EmptyState) : chaque numéro pointe vers une pose Banane.
export const POSE_ASSETS: Record<number, string> = {
  1: charDebout,
  2: charMarche,
  3: charQuestion,
  4: charCourse,
  5: charBravo,
  6: charTrebuche,
  7: charMeditation,
  8: charAssis,
  9: charEtoiles,
  10: charSalut
};
