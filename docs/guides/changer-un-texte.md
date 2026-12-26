# Changer un texte affiché

Pour l'IA (ou la personne) qui reprend MAUS. Deux exemples réels : un titre retouché, puis un texte « Constaté » changé.
**Le texte français écrit dans le code est la clé de ses quatre traductions.** Une lettre changée, et les quatre sont perdues, sauf avec la commande `rename`.

## Trouver le texte

1. Cherche un bout de phrase sans accent ni guillemet : `git grep -n "temps forts de la recherche" -- src tests`
2. Il est dans une de ces trois places :
   - le code C#, dans `T("…")` ; les textes fixes des fenêtres sont dans `src/Maus.App/Ui.cs` ;
   - un catalogue, `src/Maus.Core/Catalog/*.json` ;
   - les fichiers `src/Maus.Core/Localization/i18n/*.json` : ce sont les traductions. Ne les ouvre pas en entier (près d'un Mo) et ne les modifie pas à la main : l'outil `tools/i18n.cs` s'en charge.
3. Regarde qui d'autre s'en sert : un essai le recopie souvent, un bouton est souvent cité dans une autre phrase.

## De quel texte s'agit-il ?

- Le constat le montre à « Constaté » (`Finding.Current`) : va à « Changer un texte Constaté ».
- C'est un texte ordinaire (titre, explication, bouton) : suis « Changer un texte ordinaire ».
- Il est nouveau : écris-le dans `T("…")`, puis traduis-le ([traduire.md](traduire.md)).

## Changer un texte ordinaire

Exemple : `M04.search-highlights`, dans `src/Maus.Core/Modules/M04Privacy/PrivacyPlanner.cs`. « points forts » est devenu « temps forts », le mot que Windows affiche. Le sens est le même : les traductions restent bonnes.

1. Change le texte dans le code, et dans les essais qui le recopient.
2. Écris un fichier JSON hors du dépôt, en UTF-8 : `{"Couper les points forts de la recherche": "Couper les temps forts de la recherche"}`
3. Lance `dotnet run tools/i18n.cs -- rename fichier.json`, **avant** tout `prune`.
4. Relis les quatre traductions affichées : elles doivent rester justes.
5. Lance `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~Localization|FullyQualifiedName~RepairTrialTests"`. Un essai de `RepairTrialTests` tombe ? GitHub cherche ce texte à l'écran, dans chaque nouvel installateur : change-le aussi dans `tools/essai-reparation.ps1`. Garde l'ancien à côté tant qu'une version publiée qui l'affiche est essayée.
6. Lance `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~PcImaginaireTests"`. S'il tombe, il montre la ligne d'avant et celle d'après : est-ce bien ce que tu voulais ? Oui : lance la commande du message, puis relis chaque ligne changée.
7. Lance tout : `powershell -NoProfile -ExecutionPolicy Bypass -File tools/verifier.ps1`

**Le sens change ?** Pas de `rename`. Change le code, puis pour chaque langue (`en`, `es`, `de`, `pt-BR`) :
`dotnet run tools/i18n.cs -- missing en` (ce qui manque), `-- merge en fichier.json` (ajoute), `-- prune en` (retire l'ancien et l'affiche : lis ce qu'il retire).

`rename` refuse, sans rien écrire : un texte qui n'est pas dans le code, des `{0}` différents, deux anciens textes pour un nouveau, un texte sans traduction ou déjà traduit. Corrige le fichier JSON et relance.

## Changer un texte « Constaté »

Quand une personne clique « C'est voulu », MAUS garde ce texte mot pour mot. S'il change, ou si une traduction change, sa marque saute et l'écart revient.

Exemple : une valeur absente s'écrivait « absente ». Elle s'écrit « réglage de Windows par défaut ».

1. Le texte est fixe : ajoute la paire exacte ancien → nouveau, **dans chaque langue changée**, dans `src/Maus.Core/Preferences/FormerCurrentTexts.cs`. L'exemple y a cinq lignes. N'enlève aucune paire ancienne.
2. Le texte se calcule (une date, une liste) : remplis `FormerCurrent` dans le constat, avec le texte tel que l'ancienne version l'écrivait. Modèle : `M05.fast-startup`, dans `src/Maus.Core/Modules/M05Power/PowerModule.cs`. `FormerCurrent` ne garde qu'un ancien texte : mets-y le plus récent, et relie-lui les plus anciens par des paires dans `FormerCurrentTexts.cs` (modèle : `M01.firewall`).
3. Ajoute un essai dans `tests/Maus.Core.Tests/Preferences/FormerCurrentTextsTests.cs`, sur le modèle de `A_mark_on_a_missing_value_still_holds_and_gets_no_correction` : la marque tient dans la même situation, et saute dans une autre.
4. Ajoute le nouveau texte à la liste publiée. L'essai `Every_text_read_today_is_in_the_published_list` échoue et donne la commande (la même que l'étape 7 de [ajouter-une-regle.md](ajouter-une-regle.md)). N'enlève aucune ligne de `constates-publies.tsv`.
5. Limite : cette liste ne connaît que les textes qu'un PC simulé affiche. Pour un cas rare, l'étape 3 est ta seule garde.

## Ajouter une phrase à une question, ou refuser une action

Exemple : « Audit automatique chaque semaine ». MAUS refuse de le programmer depuis une clé USB ; depuis un autre dossier que Program Files ou le Store, sa question a une phrase de plus. Ce sont `ScheduleRefusal` et `ScheduleRisk`, dans `src/Maus.App/ViewModels/MainViewModel.Schedule.cs`.

1. Cherche tout ce qui lance la même action, par l'opération du moteur : `git grep -n "SetScheduleAsync" -- src/Maus.App`. Ici, la liste des jours et le bouton « Remettre en place » : le refus et la phrase vont aux deux.
2. **Le refus** vient avant la question, et avant la demande de droits de Windows. Il dit pourquoi, et quoi faire à la place. Ce qui arrête, retire ou annule n'est jamais refusé : ici, « Désactivé ».
3. **La phrase en plus** passe par `risk`, dans `ConfirmationText.Build` : elle a son propre paragraphe, « À savoir : … ». Au bout d'un long texte, personne ne la lirait. La question garde tout ce qu'elle disait déjà.
4. `{0}` est ce que la phrase nomme : « un lecteur » se dit `E:\`, « ce dossier » se dit `D:\Outils\MAUS`.
5. Ce qui se lit sur le PC (dossier de MAUS, type de lecteur) passe par une propriété que les essais remplacent : `CurrentExecutable`, `DriveTypeOf`. `tests/Maus.App.Tests/TestBench.cs` place MAUS dans Program Files : sinon, les essais dépendraient de l'endroit où est le dépôt. Pense à ce qui ne se lit pas : un partage réseau, `\\serveur\partage`, n'a pas de lettre, et .NET répond par une erreur.
6. Un essai par cas : refusé, accepté avec la phrase, **et accepté sans la phrase**. Puis retire du code chaque condition, une à la fois : un essai doit tomber à chaque fois. Modèles : les essais `Weekly_audit_…`, dans `MainViewModelTests.cs`.
7. Regarde la question en image ([images-des-pages.md](images-des-pages.md), « Ajouter une page ou une fenêtre »).
8. Note le changement dans `CHANGELOG.md`, sous « À venir ». Puis relis, en français **et en anglais**, chaque phrase des documents qui parle de cette action : `git grep -n -i -E "audit automatique|audit de la semaine|weekly audit" -- README.md PRIVACY docs installer`. Est-elle encore vraie ? `docs/store-security-design.md` est lu par Microsoft : il doit rester exact, avec « since » et le numéro de la prochaine version. Ici, trois endroits : ce que la fenêtre lit (§2.6), le dossier de MAUS (§7) et les questions (§8).

## Ajouter une phrase à une ligne de l'écran

Ce qui se voit doit aussi s'entendre avec un lecteur d'écran. Exemple : le gain, sur une ligne de la feuille « Réparer / Optimiser ». Les deux boutons ouvrent la même feuille : la phrase s'affiche dans les deux.

1. Les données : `SimpleRow`, dans `src/Maus.App/ViewModels/SimpleHomeViewModel.cs`. `Why`, `Gain`, `Risk`, `Warning` et `Effect` sont affichés l'un sous l'autre, dans cet ordre.
2. Le remplissage : `new SimpleRow(…)`, dans `src/Maus.App/ViewModels/MainViewModel.SimpleHome.cs`. Lis ensuite, une par une, les phrases que la feuille va montrer : à cette place, l'une peut manquer, se répéter ou être fausse. Pour le gain, la garde est `A_fix_of_the_confirmation_sheet_says_what_it_brings` (`PlainAdviceTests`).
3. L'écran : `src/Maus.App/Views/SimpleHome.xaml`, un `TextBlock` par phrase, caché quand elle est vide, avec `TextWrapping="Wrap"`.
4. Le lecteur d'écran : la propriété `Help` de `SimpleRow`. La phrase y prend la même place qu'à l'écran.
5. Ne raccourcis jamais un risque ni un avertissement pour faire de la place.
6. Deux essais à ajouter dans `tests/Maus.App.Tests`, sans changer ceux qui existent :
   - `SimpleRepairTests.cs` : la phrase part de la correction et arrive sur la ligne (étape 2). Modèle : `Each_line_of_the_sheet_says_what_the_fix_brings`.
   - `SimpleHomeTests.cs` : l'écran montre la phrase, et `Help` la dit au même endroit (étapes 3 et 4). Modèle : `The_sheet_line_says_what_the_fix_brings_under_its_reason_and_for_screen_readers`.
7. Vérifie ces essais : défais l'étape 2, lance-les, un essai doit tomber ; refais-la. Même chose pour les étapes 3 et 4. Un essai qui reste vert ne protège rien. Le piège : un essai qui fabrique la ligne lui-même ne voit pas que MAUS a oublié de la remplir, ou de l'afficher.
8. Finis par « Après un changement visible », ci-dessous.

## Ajouter un bouton ou un titre

- Un bouton ou un dépliant qui se répète (une carte, une ligne, une correction de l'Historique) porte un nom pour le lecteur d'écran : son texte, puis ce dont il parle, `T("{0} : {1}", libellé, titre)`. Exemples : `FixName`, `AcknowledgeName` et `DetailsName` dans `FindingViewModel`, `RevertName` et `ChangesName` dans `SessionViewModel`, `RecheckName` dans `SimpleRow`. Un dépliant `QuietExpander` prend le texte de son en-tête si la page ne donne pas de nom. Ajoute ce nom à la liste de l'essai `The_repeated_buttons_say_what_they_are_about` (`XamlConsistencyTests`).
- Un titre de page, de zone ou de carte prend le style `PageTitle`, `ZoneTitle` ou `CardTitle` (niveaux 1, 2 et 3). Un titre écrit à la main reçoit `AutomationProperties.HeadingLevel`.
- Un bouton au texte long, dans `MainWindow.xaml`, prend `ContentTemplate="{StaticResource WrappedText}"` : son texte passe à la ligne quand la place manque, par exemple avec le texte de Windows agrandi à 150 %.

## Après un changement visible

Pour tout ce que la personne voit ou entend de nouveau :

1. **Regarde l'écran** en images, à la taille normale et dans la plus petite fenêtre ([images-des-pages.md](images-des-pages.md)). Aucune fenêtre ne s'ouvre et la carte graphique ne sert pas : tu peux le faire pendant que quelqu'un se sert du PC.
2. **Corrige les documents qui décrivent cet écran.** Cherche ses mots, en français et en anglais : `git grep -n -i -w -E "gains?|feuille|sheet" -- README.md PRIVACY docs installer/msix/README.md`. La feuille « Réparer / Optimiser » et les questions posées avant d'agir sont décrites, en anglais, au paragraphe 8 de `docs/store-security-design.md`. Microsoft le lit : il doit rester exact, avec « since » et le numéro de la prochaine version. Les images de `docs/captures` se refont à la publication.
3. **Note-le dans `CHANGELOG.md`**, tout en haut, sous « À venir » : une ligne, avec les mots de quelqu'un qui se sert de MAUS.

## Pièges

- `T(condition ? "a" : "b")`, `T($"…")`, `T(@"…")` et `T("…" + valeur)` sont refusés. Écris `condition ? T("a") : T("b")` ou `T("… {0}", valeur)`. Deux morceaux fixes, `T("a " + "b")`, sont permis.
- Dans une méthode générique `<T>`, écris `Texts.T(…)`.
- Un champ `static readonly` qui contient `T(…)` garde la première langue : fais-en une propriété (`=>`).
- Un pourcentage : `T("{0} %", valeur)`, jamais un « % » collé à la main.
- Un pluriel : `Texts.Plural`. « 0 » est au singulier en français et en portugais, au pluriel ailleurs.
- L'adresse d'une page Paramètres ne s'affiche pas : dis le nom de la page, l'adresse va dans `SettingsPage`.
- À l'écran, un texte passe par `ShownText.For`, ou `ShownText.WithSignsKept` s'il contient un nom lu sur le PC. Ce qui est gardé, comparé ou écrit dans un fichier reste l'original.
- Changer de langue rouvre la fenêtre. Un résultat que MAUS garde en mémoire (test, relevé, séance de corrections) y est repris par `KeepMoreToolsOf` ou `WorkshopViewModel.KeepResultsOf` : ajoute-le là, sinon il est effacé. S'il ne peut pas être repris, nomme-le dans `LostWithLanguage` (`MainViewModel.Choices.cs`) : MAUS demande alors avant de l'effacer.
- Ne décide jamais rien d'après un texte affiché : il change avec la langue. Compare un identifiant.
- Un bouton renommé : cherche son ancien nom avec `git grep` (aussi dans `README.md`, `docs` et `.github/ISSUE_TEMPLATE`) et corrige chaque phrase qui le cite, dans les cinq langues. `TranslationQualityTests` le vérifie pour les traductions.
- L'outil s'arrête sur NU1903 : cette alerte vient du SDK de .NET. En PowerShell, `$env:NuGetAudit='false'` pour cette commande seulement, puis `$env:NuGetAudit=$null`.
- Un texte neutre envers Microsoft, sans jargon, qui ne promet ni gain chiffré ni « tout est annulable ».
