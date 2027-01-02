# Signature et réputation Windows

## Pourquoi signer

Un exécutable non signé déclenche SmartScreen chez la plupart des utilisateurs. C'est le premier frein à l'installation, avant même la découverte des fonctionnalités.

La signature ne supprime pas immédiatement l'avertissement : SmartScreen construit aussi une réputation dans le temps. Mais elle identifie l'éditeur et permet de vérifier l'intégrité du fichier.

## Options

| Option | Coût | Reconnaissance SmartScreen | Remarque |
|---|---|---|---|
| Certificat auto-signé | Gratuit | Non | Utile pour tester la chaîne de signature, pas pour distribuer |
| Certificat OV | Payant | Progressive | Réputation à construire |
| Certificat EV | Plus cher | Meilleure | Validation d'entreprise renforcée |
| Azure Trusted Signing | Abonnement | Selon le profil | Intégration CI possible, éligibilité à vérifier |

Les prix et éligibilités changent : vérifie les conditions actuelles auprès du fournisseur avant de t'engager.

## Chaîne minimale

1. Obtenir un certificat de signature de code.
2. Signer `KiwiHub.exe` avec `signtool`.
3. Horodater la signature.
4. Vérifier la signature.
5. Publier le hash SHA-256.

Exemple :

```powershell
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /f cert.pfx /p $env:CERT_PASSWORD .\\KiwiHub.exe
signtool verify /pa /v .\\KiwiHub.exe
Get-FileHash .\\KiwiHub.exe -Algorithm SHA256
```

## Intégration GitHub Actions

Le certificat ne doit jamais être commité. Stocke-le en secret base64 et son mot de passe dans un secret séparé. Le workflow de release décode le certificat dans un fichier temporaire, signe, puis supprime le fichier.

## Sans certificat : ce qu'il faut faire quand même

- Publier le hash SHA-256 de chaque release.
- Publier un fichier `SHA256SUMS.txt`.
- Documenter la procédure de vérification dans le README.
- Expliquer clairement pourquoi SmartScreen affiche un avertissement.
- Ne jamais demander à l'utilisateur de désactiver SmartScreen.

## Ordre de priorité

1. Hashs publiés et vérifiables.
2. Procédure de sécurité et de divulgation.
3. Certificat de signature.
4. Réputation SmartScreen dans le temps.
