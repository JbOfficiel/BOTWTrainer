# BOTWTrainer

Trainer Windows 11 pour **The Legend of Zelda: Breath of the Wild – Savage Wind Recomp** (jeu 1.9.0, portage PC natif).

## Utilisation

1. Lancer `dist\1.0.0\BOTWTrainer.exe` (rien à installer), avant ou après le jeu.
2. Le trainer se connecte seul dès que le jeu est chargé, et se reconnecte après une fermeture.
3. Activer la triche avec l'interrupteur ou la touche **Num 1** (modifiable ; Verr. Num doit être actif).

| État affiché | Signification |
|---|---|
| ACTIVE | Effet vérifié dans le jeu : des ennemis sont actifs et aucun ne perçoit Link |
| EN ATTENTE | Modification en place, mais rien ne permet encore de confirmer l'effet (menu, aucun ennemi proche) |
| ERREUR / INDISPONIBLE | Triche non appliquée ou effet non confirmé ; la raison est affichée |

## Indétectabilité totale

Dans le jeu, la vue, l'ouïe, la proximité, la « terreur » et l'« inquiétude » d'une créature passent toutes par une même question :
« cette source, est-ce moi ? » (fonction `main+0x10E0A00`). Le trainer répond oui quand l'observateur est un ennemi et que la source est Link.
Silent Link, dans le portage, met seulement à zéro le bruit des pas : il n'est pas utilisé ici.

**Non concernés, volontairement** : Ombres de Ganon, Ganon, mini-Gardiens des sanctuaires, Grand Kohga, duel Yiga de quête, et deux boss
d'*Ode aux Prodiges* (Moldarquor géant, Lithorok de lave géant). La liste est dans `DetectionHook.cs` (`Excluded`).

**Limites**
- Un ennemi déjà en combat garde sa cible quelque temps ; il abandonne après l'avoir perdue.
- Bombes, flèches et objets lancés restent perceptibles ; frapper un ennemi peut le faire réagir.
- Les animaux sauvages (ours, loups…) ne sont pas des ennemis pour le jeu : ils réagissent normalement.

## Sécurité

Seule la mémoire du jeu en cours est modifiée (4 appels de fonction, rétablis à la désactivation et à la fermeture du trainer).
Aucun fichier du jeu ni aucune sauvegarde n'est écrit.

`swgame.dll` est compilée sur chaque PC : les fonctions sont retrouvées par la table que la bibliothèque exporte, sans adresse fixe.
Si une version (Stable ou Nightly) change ce code, le trainer le détecte et refuse d'activer la triche.

## Compiler

SDK .NET 10 requis.

```powershell
dotnet publish src/BOTWTrainer -c Release -o dist/1.0.0
```

## Publier une mise à jour

Le trainer lit `https://github.com/JbOfficiel/BOTWTrainer/releases/latest/download/update.json`. Après avoir augmenté `<Version>` dans `BOTWTrainer.csproj` :

```powershell
dotnet run --project tools/ReleaseTool -- sign "$env:APPDATA\BOTWTrainer-Release\keys\release-signing-key.pem" dist\1.0.1\BOTWTrainer.exe 1.0.1 https://github.com/JbOfficiel/BOTWTrainer/releases/download/v1.0.1/BOTWTrainer.exe dist\1.0.1\update.json "Notes"
```

Joindre ensuite `BOTWTrainer.exe` et `update.json` à la version GitHub `v1.0.1`. La clé privée reste dans `%APPDATA%\BOTWTrainer-Release` : la sauvegarder, ne jamais la publier.
