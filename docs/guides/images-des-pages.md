# Relire les pages en images

Pour l'IA (ou la personne) qui reprend MAUS. À faire après un changement d'écran, de texte long ou de traduction : une image montre ce qu'un essai ne voit pas.
Aucune fenêtre ne s'ouvre, MAUS n'est pas lancé et rien n'est lu dans ses dossiers. Le PC montré est inventé. C'est le processeur qui dessine, sans la carte graphique et sans aucun son : tu peux le faire pendant que quelqu'un se sert du PC, même pour jouer.

## La commande

PowerShell, à la racine du dépôt. Choisis un dossier hors du dépôt, en chemin complet :

```powershell
$env:MAUS_PAGES_IMAGES='X:\Images'; dotnet test tests/Maus.App.Pages.Tests --filter "FullyQualifiedName~Images_of_every_page"; $env:MAUS_PAGES_IMAGES=$null
```

Compte une à deux minutes après la compilation. Sans la variable, l'essai ne dessine rien et n'écrit rien.
Si quelqu'un se sert du PC, tape d'abord `(Get-Process -Id $PID).PriorityClass='Idle'` : tout ce que cette fenêtre PowerShell lance ensuite laisse passer ses programmes.

| Variable | Valeurs | Sans elle |
|---|---|---|
| `MAUS_PAGES_IMAGES` | dossier, en chemin complet | rien n'est dessiné |
| `MAUS_PAGES_LANGUE` | `fr`, `en`, `es`, `de`, `pt-BR` | `fr` |
| `MAUS_PAGES_THEME` | `sombre`, `clair` | `sombre` |
| `MAUS_PAGES_TAILLE` | taille de la fenêtre principale, sans sa barre de titre ni ses bords : largeur, `x`, hauteur ; 9999 au plus | `1240x820` |

Une valeur fausse arrête l'essai et nomme la variable. Remets les variables à `$null` après usage : elles restent dans la fenêtre PowerShell.

**Voir la plus petite fenêtre** : `$env:MAUS_PAGES_TAILLE='944x561'`. MAUS ne descend pas sous 960 x 600, barre de titre et bords compris.

**Voir une page longue en entier** : `$env:MAUS_PAGES_TAILLE='1240x4000'`, et `1240x7000` pour Constats. Une barre de défilement à droite veut dire que la page continue : augmente la hauteur. Corrections, et Constats avec ses parties ouvertes, dépassent même 9999 : leur fin n'est pas dans l'image. Les autres fenêtres ne suivent pas cette taille : celles qui défilent ont d'office une image `…-entiere.png`.

L'allemand (`de`) a les textes les plus longs : c'est la langue à regarder en plus du français. Les noms inventés (« Processeur d'essai », « Carte graphique d'essai »…) restent en français exprès : ce ne sont pas des oublis de traduction.

## Ce que tu obtiens

Un sous-dossier par choix, par exemple `fr-sombre-1240x820`. Refaire la même commande remplace ses images.

| Fichiers | Contenu |
|---|---|
| `accueil….png` | l'accueil à chaque étape : première fois, test, constat, feuille de « Réparer » (`accueil-reparer`), feuille de « Optimiser » (`accueil-optimiser`), points à faire soi-même, fin ; et l'accueil complet |
| `constats`, `corrections`, `historique`, `benchmark`, `suivi` | les autres pages |
| `atelier-….png` | une image par sous-partie de l'Atelier, et une par famille de tests : `atelier-tests-disque.png` |
| `technicien-….png` | les mêmes, en mode technicien |
| `fenetre-….png` | les autres fenêtres, à leur taille d'ouverture ; les Paramètres ont une image par onglet, de `-1` à `-3` |
| `fenetre-…-entiere.png` | une fenêtre qui défile, assez haute pour montrer tout son contenu |
| `…-deplie.png` | la page avec ses parties repliées ouvertes, si cela change l'image |
| `controles.txt` | ce que l'œil rate facilement, page par page |

`controles.txt` signale un texte coupé, raccourci par « … » (avec ou sans info-bulle), une ligne vide qui garde sa place, un mot coupé en deux et un signe seul au bord d'une ligne. Ce sont des endroits à regarder, pas des erreurs : l'essai reste vert. Une remarque n'est donnée que pour la première page où elle apparaît.

## Ce que les images ne montrent pas

- La barre de titre, les info-bulles, les listes ouvertes et les animations.
- Dix fenêtres, construites par les essais mais pas dessinées : `ChoiceWindow`, `EngineConfirmationWindow`, `FpsOverlayWindow`, `HelpSummaryWindow`, `InputTestWindow`, `NotificationWindow`, `RefreshTrialWindow`, `ScreenTestWindow`, `ShareCardWindow` et `ToolWindow`. Pour en relire une, ajoute-la d'abord à `DrawOtherWindowsAsync`.
- La couleur tirée du PC : les images ont toujours le bleu de MAUS.
- Les droits administrateur : le bandeau « Mode limité » est normal ici.
- L'habillage des images de `docs/captures` (fond et légende) : celles-ci servent au README et sont faites autrement. Celles d'ici servent à relire.

## Aucune donnée de ce PC

Avant d'écrire une image, l'essai cherche dans ses textes le nom du compte, le nom du PC, la version de Windows, le modèle du PC, et le nom du processeur, de la carte mère et des cartes graphiques. Il ne cherche ni l'écran, ni les disques, ni les barrettes de mémoire, ni la carte réseau. Si Windows ne donne pas le nom du processeur, l'essai s'arrête avant la première image. S'il trouve un de ces mots, l'image n'est pas écrite et l'essai échoue en nommant la page. Remplace alors la donnée lue par une donnée inventée, dans `InventedPc.cs` ou dans `UseInventedPc` (`PagesTests.Images.cs`). N'enlève jamais un mot de la liste. Cette recherche ne connaît pas tout : regarde chaque image avant de la montrer à quelqu'un.

## Ajouter une page ou une fenêtre

Tout est dans `tests/Maus.App.Pages.Tests`. Les contrôles : `PageChecks.cs`. L'écriture des images : `PageImages.cs`. La liste des pages : `PagesTests.Images.cs`.

- Une page de la fenêtre principale : une ligne dans `Parts`.
- Une étape de l'accueil simple : dans `DrawMainWindowAsync`, amène l'accueil à cette étape, puis `await Draw("accueil-…")`. Modèle : `accueil-optimiser`.
- Une sous-partie de l'Atelier : son nom dans `Sections`, à la place de son numéro, et la fin de la boucle dans `DrawMainWindowAsync` si elle vient après la dernière.
- Une page ou une sous-partie ajoutée après la dernière : change aussi la fin des deux boucles de `VisitAsync` (`PagesTests.cs`), sinon cet essai ne la construit pas.
- Une famille de tests : son nom dans `TestFamilies`, à la place de son numéro, et la fin de la boucle dans `DrawMainWindowAsync` si elle vient après la dernière.
- Une fenêtre : une ligne dans `DrawOtherWindowsAsync` ; ses onglets sont trouvés seuls. Donne-lui des données inventées, et ne l'affiche jamais.
- Une question : `QuestionWindow` y est dessinée avec un seul paragraphe, « Message d'essai. ». Pour relire la tienne, mets ses paragraphes à la place, le temps d'une image, puis remets celui-là.
- Une donnée que MAUS lit lui-même sur le PC, sans passer par le moteur (lecteurs, Corbeille, cartes graphiques, batterie, version de Windows) : donne sa réponse inventée dans `UseInventedPc`. La recherche faite avant d'écrire une image ne connaît que des noms : elle ne verrait pas une taille.
