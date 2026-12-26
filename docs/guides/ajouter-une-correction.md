# Ajouter une correction

Pour l'IA (ou la personne) qui reprend MAUS. Exemple suivi jusqu'aux essais : `M13.driver-blocklist`, « Réactiver la liste de blocage des pilotes vulnérables ».
Un constat seul, sans correction : [ajouter-une-regle.md](ajouter-une-regle.md). Un texte : [changer-un-texte.md](changer-un-texte.md).

## Avant de coder

1. Demande l'accord de l'auteur : une correction de plus donne un pouvoir de plus à MAUS.
2. Trouve la page de Microsoft (ou du fabricant) qui décrit la valeur. Note son adresse en commentaire. Pas de source, pas de correction.
3. Vérifie dans `CLAUDE.md` (« MAUS ne propose jamais ») que l'idée n'a pas déjà été refusée.
4. Prends pour modèle le module le plus proche. `git grep "un mot du titre"` trouve le code, puis ses essais.

## Le chemin d'une correction

`DetectAsync` lit et rend des `Finding` → `Plan` décrit des `PlannedChange` → `FixEngine` note la valeur d'origine, écrit, relit, et sait annuler.
Toi, tu écris seulement `DetectAsync` et `Plan`. Aucun des deux n'écrit quoi que ce soit.

| Étape | Dans l'exemple |
|---|---|
| Constat | `EvaluateDriverBlocklist`, dans `src/Maus.Core/Modules/M13Security/SecurityTradeoffModule.cs` |
| Correction | `Plan`, même fichier, `case "M13.driver-blocklist"` |
| Droit d'écrire | `src/Maus.Core/Fixes/SettingAllowlist.cs`, clé `SYSTEM\CurrentControlSet\Control\CI\Config` |
| Valeur sensible | `src/Maus.Core/Fixes/SensitiveSettings.cs` |
| Document public | `docs/store-security-design.md`, paragraphe 3.1, tableau « M13 » |
| Essais | `SecurityFixTests.cs` et `SecurityTradeoffModuleTests.cs`, dans `tests/Maus.Core.Tests/Modules/M13Security` |

L'écriture elle-même tient en une ligne :

```csharp
Writes = [new SettingWrite(SettingKey.Registry("HKLM", CodeIntegrityConfigKey, "VulnerableDriverBlocklistEnable"), SettingValue.Dword(1))]
```

## Les douze points

1. **Où l'écrire.** Une seule valeur de registre dans le Module 1, 4 ou 6 : une entrée du catalogue JSON suffit, avec son bloc `fix` (modèle : `M04.online-speech`, dans `src/Maus.Core/Catalog/m04-privacy-rules.json`). Tout le reste : la méthode `Plan` du module.
2. **Identifiant.** `Mxx.nom-en-kebab`, unique, définitif : le journal, les marques « voulu » et le suivi le gardent. Garde : `PublishedIdentifiersTests`.
3. **Constat d'un autre nom.** Si la correction n'a pas l'identifiant du constat, remplis `FindingId`. Sinon l'effet n'est jamais vérifié.
4. **Un constat, plusieurs corrections**, dont une porte son nom : ajoute-le à `SharedFindings`, dans `src/Maus.Core/Follow/WindowsUndid.cs`. Garde : `WindowsUndidTests`.
5. **Liste blanche.** Ajoute la clé **et** le nom exact de la valeur dans `SettingAllowlist.cs`, au plus étroit. Sans cela, le moteur refuse d'écrire. Garde : `SettingAllowlistTests`.
6. **Clé HKLM.** Elle lance un programme ou touche à une protection : `SensitiveSettings.cs`. Sinon : `OrdinaryOnPurpose`, dans `tests/Maus.Core.Tests/Fixes/SensitiveSettingsTests.cs`. Un doute : demande à l'auteur. Ne retire jamais une ligne de `SensitiveSettings.cs`.
7. **Document du Store.** Ajoute la ligne, en anglais, au paragraphe 3.1 de `docs/store-security-design.md`. Microsoft le lit. Garde : `SettingAllowlistTests`.
8. **Ce qui est dit.** `Effect` = quand l'effet se voit (`Immediate`, `ExplorerRestart`, `SignOut`, `Restart`). `Recommended` = sans danger connu, donc cochée d'avance. Un inconvénient sérieux : `Recommended = false`, avec `Risk`, `Advanced` ou `Warning`. Une affaire de goût ou d'usage : dans `Plan`, teste `finding.IsDeviation` (jamais `Status == Improvable`, qui oublie les choix), puis termine par `change.AsChoice()` quand `finding.IsChoice` est vrai ; la case est décochée et une phrase dit pourquoi. Un catalogue avec `"taste": true` le fait seul. Les profils (`src/Maus.Core/Fixes/FixProfiles.cs`) prennent des modules entiers : relis leurs listes.
9. **Stratégies** (clés `Policies`). Pour en retirer une, écris `null` : la valeur est supprimée. Pour en poser une, passe le risque par `PlannedChange.WithPolicyRisk`. Sur Windows Famille, l'effet n'est pas garanti : dis-le.
10. **Textes.** `Title`, `Description`, `Gain` et `Risk` dans `T("…")`. Le gain se lit après « Gain : » (n'y répète ni ce mot, ni les deux-points), sur la feuille de l'accueil, la seule confirmation, et sur la page Corrections. Une correction `Recommended` en a donc toujours un : ce qu'elle apporte, elle seule. Dis « sans gain de vitesse » quand c'est vrai, et « MAUS n'a pas mesuré… » quand tu ne sais pas. Ne nomme pas la valeur de registre dans `Description`, `Risk` ou `Advice` : sa place est dans `Explanation`. Garde des deux : `PlainAdviceTests`. Un conseil qui donne sa propre phrase à `OfferFix` ou `OfferText` donne aussi `withoutRights` : la même chose, pour un audit sans droits administrateur.
11. **Aller-retour.** Un essai avec `RoundTrip.AssertAsync` : après la correction, le constat est vert ; après l'annulation, le registre est identique à l'original.
12. **PC simulé.** Il faut un PC sain, un PC avec les écarts, et le même sans droits administrateur. Dossier : `tests/Maus.Core.Tests/Simple`.
    1. Ajoute chaque scénario à `All`, dans `FixableScenarios.cs`.
    2. Ajoute une ligne **du même nom** à `PlanBeforeK7`, dans `FixableMatchesPlanTests.cs`, avec un texte provisoire : `"a-remplir"`. Sans cette ligne, l'essai s'arrête sur `KeyNotFoundException`, sans afficher le plan.
    3. Lance `FixableMatchesPlanTests` : il échoue, affiche le plan et donne son empreinte.
    4. Relis chaque ligne du plan, puis remplace le texte provisoire par cette empreinte.

## Les essais, dans l'ordre

1. Écris d'abord l'essai, et regarde-le échouer. Modèle dans `SecurityFixTests.cs` :

   ```csharp
   var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, SecurityTradeoffModule.CodeIntegrityConfigKey, "VulnerableDriverBlocklistEnable", 0);
   var (plan, _) = await Fixes.RoundTrip.AssertAsync(new SecurityTradeoffModule(), TestContext.Create(registry), registry);
   ```

2. Ajoute le PC déjà bien réglé (aucune correction) et la clé illisible (`FakeRegistry.Deny` → constat gris). Modèles : `Protected_pc_gets_no_change` et `Unreadable_registry_keys_are_admin_required_not_problems`.
3. Lance ces essais seuls : `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~SecurityFixTests"`
4. Lance les gardes : `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~SettingAllowlistTests|FullyQualifiedName~SensitiveSettingsTests|FullyQualifiedName~FixableMatchesPlanTests|FullyQualifiedName~PlainAdviceTests"`
5. Ajoute les quatre traductions ([traduire.md](traduire.md)), puis les nouvelles lignes publiées ([ajouter-une-regle.md](ajouter-une-regle.md), étape 7).
6. Les quatre PC inventés changent aussi ([ajouter-une-regle.md](ajouter-une-regle.md), « Les essais de l'exemple », étape 4).
7. Lance tout : `powershell -NoProfile -ExecutionPolicy Bypass -File tools/verifier.ps1`. Il doit répondre « PRÊT ».
8. L'essai en vrai se fait dans Windows Sandbox, jamais sur le PC de l'auteur sans son accord.

## Pièges

- Le corrigeable (`Fixable`) et le plan doivent dire la même chose : `Fixable` à vrai = une correction cochée d'avance existe. Une exception : un réglage laissé au choix (`Finding.IsChoice`) a `Fixable` à vrai et une correction proposée, jamais cochée.
- Un constat gris, vert ou « voulu » ne produit jamais de correction.
- `SettingsAccessor.Write(key, null)` supprime la valeur : ne mets pas `ThrowIfNull` sur ce paramètre.
- Un champ ajouté au journal (`src/Maus.Core/Fixes/Journal.cs`) est facultatif : les anciens journaux doivent rester lisibles.
- Nouveau genre de réglage (ni registre, ni tâche, ni effet visuel, ni alimentation) : `SettingKind`, `SettingsAccessor`, un faux pour les essais et la liste blanche. Demande à l'auteur avant.
- Une correction qui en défait une autre s'essaie à part : `RoundTrip` applique tout le plan d'un coup.
- Un scénario existant de `FixableScenarios.cs` ne se renomme pas et ne se change pas : ajoutes-en un autre.
- Un essai se sert de `FakeRegistry`. Celui qui a vraiment besoin du registre travaille dans une clé d'essai à lui, sous `HKCU\Software`, et la supprime à la fin, même s'il échoue.
- Une garde tombe : corrige le code, ou demande à l'auteur. N'allonge pas une liste de garde pour la faire taire.
