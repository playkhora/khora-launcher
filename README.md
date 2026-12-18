# Khôra launcher

*English below.*

Le launcher de [Khôra](https://playkhora.com), un serveur Minecraft Java sur une planète cube. C'est un petit programme Windows qui installe le jeu puis ouvre le launcher officiel de Minecraft. Ce dépôt contient tout son code.

**Ne télécharge le launcher que sur [playkhora.com](https://playkhora.com/#jouer) ou dans les [Releases de ce dépôt](https://github.com/playkhora/khora-launcher/releases).** Personne de l'équipe n'envoie de fichier en message privé.

**Sans .exe :** le modpack gratuit **Khora Server Pack** installe Khôra en un clic avec l'[application CurseForge](https://www.curseforge.com/minecraft/modpacks/khora-server-pack) ou dans Prism. C'est le plus simple pour rejoindre le serveur.

## Ce qu'il fait

1. Il lit sur `play.playkhora.com` (https) la liste des fichiers de la version en cours. Cette liste est signée : le launcher vérifie la signature avec les deux clés publiques de [`keys/public_keys.txt`](keys/public_keys.txt) et refuse une liste qui ne l'est pas.
2. Il télécharge ce qui manque ou a changé (Fabric, le mod Khôra, les fichiers de la planète) et compare chaque fichier à son empreinte SHA-256 inscrite dans la liste. Un fichier différent est refusé.
3. Il ajoute une installation « Khôra » dans le launcher officiel de Minecraft, avec le serveur Khôra.
4. Il ouvre le launcher officiel. Tu t'y connectes avec ton compte Microsoft, comme d'habitude.
5. Si une nouvelle version du launcher est inscrite dans la liste signée, il la télécharge, vérifie son empreinte et se remplace.

Il télécharge aussi le film de fond de sa fenêtre, vérifié comme les autres fichiers par la liste signée (depuis la version 18). Il ouvre ensuite le launcher Minecraft du Microsoft Store. S'il ne démarre pas, ou si tu choisis « classique » dans le réglage « Launcher Minecraft » sous la barre de la fenêtre, il télécharge le launcher classique de Mojang depuis launcher.mojang.com et vérifie sa signature Windows avant de le lancer. Ce choix est gardé par le fichier `launcher-classique\utiliser.txt` du dossier du jeu : le supprimer, ou cliquer à nouveau sur le réglage, ramène au launcher du Store.

Il ne lit ni mot de passe, ni jeton de connexion, ni données de navigateur. Il ne s'installe pas au démarrage de Windows et ne laisse rien tourner en arrière-plan. Le détail des dossiers qu'il écrit est sur [playkhora.com/securite](https://playkhora.com/securite/).

## Version Microsoft Store

Le même fichier `launcher/KhoraLauncher.cs` donne aussi la version publiée sur le Microsoft Store, compilée avec `/define:STORE` et empaquetée en MSIX. Les différences sont toutes dans les blocs `#if STORE` :
- le dossier du jeu d'un nouveau joueur est `C:\Users\<nom>\Khora` (un dossier `%APPDATA%\khora` déjà présent est gardé) ;
- elle ne se met jamais à jour elle-même : c'est le Store qui la met à jour ;
- elle ne télécharge pas le launcher classique de Mojang : sans Minecraft, elle affiche un écran d'accueil avec un lien vers minecraft.net ;
- un bouton « Retirer Khôra de ce PC » envoie le dossier du jeu à la Corbeille et retire l'installation « Khôra » du launcher officiel ;
- une ligne en bas de la fenêtre rappelle que ce n'est pas un produit officiel, avec les liens du règlement et des conditions.

## Vérifier le fichier téléchargé

À partir de la version 18, le `KhoraLauncher.exe` distribué est compilé par GitHub Actions à partir de ce dépôt ([`.github/workflows/build.yml`](.github/workflows/build.yml)). GitHub signe une attestation de provenance qui relie l'exe au commit exact dont il vient.

- **Empreinte :** dans PowerShell, `Get-FileHash KhoraLauncher.exe`. Le résultat doit être celui indiqué sur playkhora.com et dans la Release.
- **Provenance :** avec [GitHub CLI](https://cli.github.com), `gh attestation verify KhoraLauncher.exe --repo playkhora/khora-launcher`. Les attestations sont aussi visibles dans l'onglet *Actions* → *Attestations* du dépôt.

Ce que cela prouve : l'exe a été produit par GitHub à partir du code public de ce dépôt. Ce que cela ne prouve pas : que ce code est sans défaut (il faut le lire), ni ce que contiennent le mod et le serveur, qui ne sont pas publics. Les versions 17 et antérieures ont été compilées sur le PC du développeur et n'ont pas d'attestation.

## Compiler soi-même

Windows avec le .NET Framework 4 (déjà présent sur Windows 10 et 11) et Python avec Pillow :

```
python tools/build_exe.py --url https://play.playkhora.com/ --keys keys/public_keys.txt --icon launcher/icon.png --out KhoraLauncher.exe
```

Le compilateur du .NET Framework inscrit la date dans l'exe : deux compilations du même code ne donnent pas exactement la même empreinte. C'est pour cela que l'exe distribué est celui de GitHub Actions, avec son attestation.

Pour les essais :
- `KhoraLauncher.exe --check` fait la vérification et la mise à jour des fichiers sans ouvrir de fenêtre ni lancer le jeu, et écrit le résultat dans `launcher.log` ;
- `KhoraLauncher.exe --shot <image.png> [0|1|2|3][:<langue>]` dessine la fenêtre dans une image, sans rien télécharger ;
- les variables d'environnement `KHORA_APPDATA`, `KHORA_MC_DIR` et `KHORA_GAME_DIR` changent les dossiers utilisés.

Aucune de ces options ne retire une vérification.

## Ce qui n'est pas ici

Le mod Khôra, le serveur, et la clé privée qui signe la liste des fichiers. Cette clé reste hors ligne, chez le développeur.

## Licence

Le code est sous licence [Apache 2.0](LICENSE). Le nom Khôra, l'icône et l'image de fond ne sont pas couverts par cette licence : voir [ASSETS.md](ASSETS.md).

## Signaler un problème

Voir [SECURITY.md](SECURITY.md), ou contact@playkhora.com. Pour l'aide au jeu : [playkhora.com/discord](https://playkhora.com/discord).

---

# Khôra launcher (English)

The launcher of [Khôra](https://playkhora.com), a Minecraft Java server on a cube planet. It is a small Windows program that installs the game and then opens the official Minecraft launcher. This repository holds all of its code.

**Only download the launcher from [playkhora.com](https://playkhora.com/#jouer) or from the [Releases of this repository](https://github.com/playkhora/khora-launcher/releases).** Nobody on the team sends files by direct message.

**No .exe needed:** the free **Khora Server Pack** modpack installs Khôra in one click with the [CurseForge app](https://www.curseforge.com/minecraft/modpacks/khora-server-pack) or in Prism. It is the simplest way to join the server.

## What it does

1. It reads from `play.playkhora.com` (https) the list of files of the current version. The list is signed: the launcher checks the signature with the two public keys in [`keys/public_keys.txt`](keys/public_keys.txt) and refuses an unsigned list.
2. It downloads what is missing or changed (Fabric, the Khôra mod, the planet files) and compares each file with its SHA-256 written in the list. A different file is refused.
3. It adds a "Khôra" installation to the official Minecraft launcher, with the Khôra server.
4. It opens the official launcher. You sign in with your Microsoft account as usual.
5. If a new launcher version is listed in the signed list, it downloads it, checks its hash and replaces itself.

It also downloads the background film of its window, checked like the other files against the signed list (since version 18). It then opens the Microsoft Store Minecraft launcher. If that does not start, or if you pick "classic" in the "Minecraft launcher" setting under the progress bar, it downloads Mojang's classic launcher from launcher.mojang.com and checks its Windows signature before running it. The choice is kept by the file `launcher-classique\utiliser.txt` in the game folder: deleting it, or clicking the setting again, goes back to the Store launcher.

It does not read passwords, login tokens or browser data. It does not start with Windows and leaves nothing running in the background. The folders it writes are listed on [playkhora.com/securite](https://playkhora.com/securite/).

## Microsoft Store version

The same `launcher/KhoraLauncher.cs` also gives the version published on the Microsoft Store, compiled with `/define:STORE` and packaged as MSIX. All the differences are in the `#if STORE` blocks:
- a new player's game folder is `C:\Users\<name>\Khora` (an existing `%APPDATA%\khora` folder is kept);
- it never updates itself: the Store updates it;
- it does not download Mojang's classic launcher: without Minecraft, it shows a welcome screen with a link to minecraft.net;
- a "Remove Khôra from this PC" button sends the game folder to the Recycle Bin and removes the "Khôra" installation from the official launcher;
- a line at the bottom of the window says it is not an official product, with links to the rules and terms.

## Checking the downloaded file

From version 18 on, the distributed `KhoraLauncher.exe` is compiled by GitHub Actions from this repository ([`.github/workflows/build.yml`](.github/workflows/build.yml)). GitHub signs a provenance attestation that ties the exe to the exact commit it was built from.

- **Hash:** in PowerShell, `Get-FileHash KhoraLauncher.exe`. It must match the one shown on playkhora.com and in the Release.
- **Provenance:** with [GitHub CLI](https://cli.github.com), `gh attestation verify KhoraLauncher.exe --repo playkhora/khora-launcher`. Attestations are also listed under *Actions* → *Attestations*.

What this proves: the exe was produced by GitHub from the public code of this repository. What it does not prove: that the code has no flaws (read it), or what the mod and the server contain, as they are not public. Versions 17 and earlier were compiled on the developer's PC and have no attestation.

## Building it yourself

Windows with the .NET Framework 4 (already on Windows 10 and 11) and Python with Pillow:

```
python tools/build_exe.py --url https://play.playkhora.com/ --keys keys/public_keys.txt --icon launcher/icon.png --out KhoraLauncher.exe
```

The .NET Framework compiler writes the build date into the exe, so two builds of the same code do not have exactly the same hash. That is why the distributed exe is the one from GitHub Actions, with its attestation.

For testing:
- `KhoraLauncher.exe --check` checks and updates the files without opening a window or starting the game, and writes the result to `launcher.log`;
- `KhoraLauncher.exe --shot <picture.png> [0|1|2|3][:<language>]` draws the window into a picture, without downloading anything;
- the environment variables `KHORA_APPDATA`, `KHORA_MC_DIR` and `KHORA_GAME_DIR` change the folders used.

None of these options removes a check.

## Not in this repository

The Khôra mod, the server, and the private key that signs the file list. That key stays offline with the developer.

## License

The code is under the [Apache 2.0](LICENSE) license. The Khôra name, the icon and the background picture are not covered by it: see [ASSETS.md](ASSETS.md).

## Reporting a problem

See [SECURITY.md](SECURITY.md), or contact@playkhora.com. For help with the game: [playkhora.com/discord](https://playkhora.com/discord).
