# Écrire un essai

Pour l'IA (ou la personne) qui reprend MAUS. À lire quand la tâche est un essai, ou change un code qui n'est ni un constat, ni une correction, ni un texte (ceux-là ont leur guide).
Exemple suivi jusqu'au bout : `WindowsRegistryWriterTests`, dans `tests/Maus.Core.Tests/Platform`. Il essaie la seule classe de MAUS qui écrit dans le registre.

## Quoi essayer

1. Lis la classe en entier, et le commentaire de chaque méthode : c'est ce qu'elle promet.
2. Cherche qui s'en sert : `git grep -n "DeleteKeyIfEmpty" -- src`. Ce qui écrit, annule ou supprime chez la personne passe en premier.
3. Fais une liste : chaque méthode publique, et chaque cas où elle se conduit autrement (absent, vide, déjà là, refusé). Dans l'exemple : écrire une valeur, la retirer, retirer une clé vide, garder une clé qui ne l'est pas.
4. Écris un essai pour chaque ligne de la liste. Une ligne laissée de côté se dit, avec sa raison, dans l'essai et dans le compte rendu.

Un essai qui ne lance qu'une méthode sur trois n'est pas fini, même s'il est vert.

## Où l'écrire

| Ce qui est essayé | Où | Ce qui remplace le PC |
|---|---|---|
| un module, le moteur, un lecteur, un calcul | `tests/Maus.Core.Tests`, dossier du même nom que celui du code | `Fakes.cs` |
| un bouton, une page, ce que l'écran répond | `tests/Maus.App.Tests` | `TestBench.cs` |
| une page ou une fenêtre construite en entier | `tests/Maus.App.Pages.Tests` | `HiddenMaus.cs` |

Un fichier par classe : `NomDeLaClasseTests.cs`. Le nom d'un essai est une phrase en anglais qui dit ce qui est vrai : `Only_an_empty_key_is_removed`.

## Voir l'essai tomber

Sur un code déjà juste, l'essai est vert du premier coup : cela ne prouve rien. Remets un défaut exprès, un par ligne de la liste, l'un après l'autre.

1. `git status --short -- src` ne doit rien montrer. Si ta tâche a changé `src`, défais chaque défaut à la main : `git restore` effacerait aussi ton travail.
2. Change une seule chose dans `src` : une condition retirée, un type à la place d'un autre.
3. Lance l'essai seul : `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~WindowsRegistryWriterTests"`. Il doit tomber, et son message doit dire ce qui ne va pas.
4. `git restore src`, puis `git status --short -- src` : de nouveau rien.

L'essai reste vert malgré le défaut : il ne regarde pas la bonne chose. Corrige l'essai.

## Le faux d'abord, le vrai ensuite

- Un essai se sert des faux. Le vrai PC ne sert que pour la classe qui lui parle, comme dans l'exemple.
- Si cette classe a un faux, passe le même essai sur les deux (`On`, dans l'exemple). Un faux qui se conduit autrement fausse tous les essais qui s'en servent.
- Sur le vrai PC, un essai n'écrit que dans ce qu'il a créé : une clé `HKCU\Software\MAUS-essais-<Guid>`, ou un dossier temporaire. Il l'efface dans un `finally`. Jamais HKLM. Jamais les droits d'une clé : elle pourrait ne plus s'effacer.
- Le nom contient un `Guid` : `tools/verifier.ps1` joue chaque série deux fois en même temps, et un nom fixe servirait aux deux.
- Une de ces deux passes a le réglage régional anglais : un texte attendu ne dépend ni du format des dates ni de la virgule de ce PC.
- Ni fenêtre, ni son, ni carte graphique, ni connexion, ni `new App()`.

## Les gardes

- `SecurityGuardTests` ne lit que `src` : un essai peut ouvrir le registre sans figurer dans ses listes. N'y ajoute rien.
- `ProjectGuardTests` lit aussi `tests` : ni essai sauté, ni avertissement masqué.
- Un essai qui existait déjà ne se change pas pour passer. S'il semble faux, demande à l'auteur.

## Avant d'enregistrer

1. L'essai seul est vert et ne laisse rien : pour l'exemple, `reg query "HKCU\Software"` ne montre aucune clé `MAUS-essais-`.
2. `powershell -NoProfile -ExecutionPolicy Bypass -File tools/verifier.ps1` répond « PRÊT ».
