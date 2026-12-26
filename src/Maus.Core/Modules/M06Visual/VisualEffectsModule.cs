using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Rules;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M06Visual;

/// <summary>
/// Module 6 — Interface et effets visuels. Garde 4 effets utiles (miniatures, contenu des fenêtres déplacées,
/// sélection translucide, lissage des polices) et laisse les autres au choix : une affaire de goût (<see cref="Finding.IsChoice"/>),
/// jamais un défaut.
/// </summary>
public sealed class VisualEffectsModule : IFixableModule
{
    /// <summary>Personnalisation > Barre des tâches (Microsoft Learn, « Launch Windows Settings ») : interrupteur « Widgets ».</summary>
    internal const string TaskbarSettingsPage = "ms-settings:taskbar";

    /// <summary>Paquet « Windows Web Experience Pack », qui porte les Widgets (nom relevé sur le PC du porteur le 1/11/2026).</summary>
    private const string WidgetsPackage = "MicrosoftWindows.Client.WebExperience";

    /// <summary>
    /// Choix affiché par la fenêtre « Options de performances » (<c>VisualFXSetting</c>), sans effet par lui-même : simple information,
    /// corrigée seulement avec un autre effet de cette fenêtre, pour qu'elle affiche « Paramètres personnalisés ».
    /// </summary>
    private const string ModeId = "M06.visualfx-mode";

    private static string Category => T("Effets désactivés");

    /// <summary>Effets pilotés par SystemParametersInfo : code GET, libellé Windows, valeur attendue.</summary>
    private static (string Id, uint Action, string Title, bool Expected, string Explanation)[] SpiEffects =>
    [
        ("M06.keep.drag", SpiGet.DragFullWindows, T("Contenu des fenêtres pendant leur déplacement"), true,
            T("Voir le contenu d'une fenêtre qu'on déplace est plus confortable ; cet effet fait partie des 4 conservés.")),
        ("M06.keep.fonts", SpiGet.FontSmoothing, T("Lissage des polices d'écran"), true,
            T("Sans lissage, le texte devient crénelé et fatigant à lire ; cet effet fait partie des 4 conservés.")),
        ("M06.client-animation", SpiGet.ClientAreaAnimation, T("Animations dans les fenêtres"), false,
            T("Couvre « Animer les contrôles et les éléments à l'intérieur des fenêtres » et l'interrupteur « Effets d'animation » des Paramètres.")),
        ("M06.menu-animation", SpiGet.MenuAnimation, T("Fondu ou glissement des menus"), false,
            T("Les menus s'ouvrent instantanément sans cette animation.")),
        ("M06.tooltip-animation", SpiGet.TooltipAnimation, T("Fondu des infobulles"), false,
            T("Les infobulles apparaissent instantanément sans cette animation.")),
        ("M06.selection-fade", SpiGet.SelectionFade, T("Disparition progressive des éléments de menu"), false,
            T("Effet décoratif après un clic dans un menu.")),
        ("M06.cursor-shadow", SpiGet.CursorShadow, T("Ombre sous le pointeur"), false,
            T("Effet décoratif sous le pointeur de la souris.")),
        ("M06.window-shadow", SpiGet.DropShadow, T("Ombre sous les fenêtres"), false,
            T("Effet décoratif autour des fenêtres.")),
        ("M06.combobox-animation", SpiGet.ComboBoxAnimation, T("Animation des listes déroulantes"), false,
            T("Les listes s'ouvrent instantanément sans cette animation.")),
        ("M06.smooth-scrolling", SpiGet.ListBoxSmoothScrolling, T("Défilement doux des listes"), false,
            T("Le défilement doux ralentit la navigation dans les longues listes.")),
    ];

    /// <summary>Code SPI_SET* de chaque effet ; la valeur passe par uiParam pour le glisser des fenêtres et le lissage des polices.</summary>
    internal static readonly Dictionary<uint, (uint Set, bool UiParam)> SpiSetters = new()
    {
        [SpiGet.DragFullWindows] = (SpiSet.DragFullWindows, true),
        [SpiGet.FontSmoothing] = (SpiSet.FontSmoothing, true),
        [SpiGet.ClientAreaAnimation] = (SpiSet.ClientAreaAnimation, false),
        [SpiGet.MenuAnimation] = (SpiSet.MenuAnimation, false),
        [SpiGet.TooltipAnimation] = (SpiSet.TooltipAnimation, false),
        [SpiGet.SelectionFade] = (SpiSet.SelectionFade, false),
        [SpiGet.CursorShadow] = (SpiSet.CursorShadow, false),
        [SpiGet.DropShadow] = (SpiSet.DropShadow, false),
        [SpiGet.ComboBoxAnimation] = (SpiSet.ComboBoxAnimation, false),
        [SpiGet.ListBoxSmoothScrolling] = (SpiSet.ListBoxSmoothScrolling, false),
    };

    private static Dictionary<string, string> ActionTitles => new(StringComparer.Ordinal)
    {
        ["M06.keep.drag"] = T("Réafficher le contenu des fenêtres pendant leur déplacement"),
        ["M06.keep.fonts"] = T("Réactiver le lissage des polices"),
        ["M06.client-animation"] = T("Désactiver les animations dans les fenêtres"),
        ["M06.menu-animation"] = T("Désactiver l'animation des menus"),
        ["M06.tooltip-animation"] = T("Désactiver le fondu des infobulles"),
        ["M06.selection-fade"] = T("Désactiver la disparition progressive des menus"),
        ["M06.cursor-shadow"] = T("Désactiver l'ombre sous le pointeur"),
        ["M06.window-shadow"] = T("Désactiver l'ombre sous les fenêtres"),
        ["M06.combobox-animation"] = T("Désactiver l'animation des listes déroulantes"),
        ["M06.smooth-scrolling"] = T("Désactiver le défilement doux des listes"),
    };

    private static readonly Lazy<IReadOnlyList<RegistryRule>> Rules = new(() => EmbeddedCatalog.LoadRegistryRules("m06-visual-rules.json"));

    public string Id => "M06";

    public string Title => T("Interface et effets visuels");

    public int Order => 60;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var findings = new List<Finding>(RegistryRuleEvaluator.EvaluateAll(Rules.Value, context.Registry).Select(ModeAsInformation))
        {
            DetectWidgets(context.Registry, context.Packages, context.Windows),
            DetectMinimizeAnimation(context.SystemParameters),
        };

        if (VisualEffectDefaults.Detect(context, SpiSetters) is { } defaults)
        {
            findings.Add(defaults);
        }

        foreach (var effect in SpiEffects)
        {
            var current = context.SystemParameters.GetBool(effect.Action);
            if (current is null)
            {
                findings.Add(Finding.Unknown(effect.Id, effect.Title, T("Lecture du paramètre système impossible."), Category));
                continue;
            }

            var finding = new Finding
            {
                Id = effect.Id,
                Title = effect.Title,
                Category = IsKept(effect.Id) ? T("Effets conservés") : Category,
                Status = current == effect.Expected ? FindingStatus.Ok : FindingStatus.Improvable,
                Severity = Severity.Low,
                Current = OnOff(current.Value),
                Expected = OnOff(effect.Expected),
                Explanation = effect.Explanation,
                Fixable = current != effect.Expected,
                ReadInProfile = true,
            };
            findings.Add(finding.IsDeviation && !IsKept(effect.Id) ? finding.AsChoice() : finding);
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    /// <summary>
    /// Corrections : SPI par les mêmes API que Windows, registre par le catalogue, Widgets par la stratégie (Pro et plus).
    /// Le mode « personnalisé » (<c>VisualFXSetting</c> = 3) passe en dernier, à part, et accompagne les corrections des autres effets de la même fenêtre.
    /// </summary>
    public IReadOnlyList<PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);

        var byId = findings.ToDictionary(f => f.Id, StringComparer.Ordinal);
        bool Deviates(string id) => byId.TryGetValue(id, out var f) && f.IsDeviation;

        var changes = new List<PlannedChange>();
        foreach (var effect in SpiEffects.Where(e => Deviates(e.Id)))
        {
            var (set, uiParam) = SpiSetters[effect.Action];
            var change = Change(
                effect.Id,
                ActionTitles[effect.Id],
                effect.Explanation,
                IsKept(effect.Id) ? T("Effets conservés") : Category,
                new SettingWrite(SettingKey.Spi(effect.Action, set, uiParam), SettingValue.Bool(effect.Expected))) with
            {
                // Les navigateurs transmettent ce réglage aux sites (prefers-reduced-motion), MAUS le suit aussi :
                // https://developer.mozilla.org/en-US/docs/Web/CSS/@media/prefers-reduced-motion
                Risk = effect.Action == SpiGet.ClientAreaAnimation
                    ? T("Des sites web et d'autres logiciels suivent ce réglage : leurs animations peuvent s'arrêter aussi, celles de MAUS comprises.")
                    : null,
            };
            changes.Add(byId[effect.Id].IsChoice ? change.AsChoice() : change);
        }

        if (Deviates("M06.minimize-animation"))
        {
            changes.Add(Change(
                "M06.minimize-animation",
                T("Désactiver l'animation de réduction et d'agrandissement"),
                T("Les fenêtres réduites ou agrandies apparaissent instantanément."),
                Category,
                new SettingWrite(SettingKey.MinimizeAnimation, SettingValue.Bool(false))).AsChoice());
        }

        if (Deviates("M06.widgets") && !context.Windows.IsHomeEdition)
        {
            changes.Add((Change(
                "M06.widgets",
                T("Désactiver les Widgets"),
                T("Coupe tout le panneau Widgets, bouton de la barre des tâches compris. Le réglage de la barre des tâches est protégé par Windows (UCPD) : MAUS passe par la stratégie officielle, sans jamais toucher à cette protection."),
                T("Barre des tâches"),
                new SettingWrite(SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"), SettingValue.Dword(0))) with
            {
                Gain = T("Moins de contenu en ligne chargé en arrière-plan (actualités, météo, publicités)."),
                Effect = ChangeEffect.ExplorerRestart,

                // Vu le 26/12/2026 sur une machine de GitHub (Windows 11, build 26200) : même en administrateur, Windows refuse d'écrire
                // cette stratégie. MAUS l'a dit et le réglage est resté comme avant ; la correction prévient maintenant d'avance.
                // Policy CSP NewsAndInterests/AllowNewsAndInterests (Microsoft Learn) : « applies to the entire widgets experience,
                // including content on the taskbar ».
                Risk = PlannedChange.WithPolicyRisk(
                    PlannedChange.ProtectedSettingRisk + " " + T("Tant que cette correction est en place, les Widgets ne reviennent pas par Paramètres : elle s'applique à toute l'expérience Widgets, barre des tâches comprise (source : Microsoft Learn)."),
                    setsPolicy: true),
            }).AsChoice());
        }

        var fromRules = RegistryRulePlanner.Plan(Id, Rules.Value, findings);
        changes.AddRange(fromRules);
        var inPerformanceOptions = changes.Where(c => IsInPerformanceOptions(c.Id)).ToList();
        if (VisualEffectDefaults.Plan(Id, context.Registry, context.SystemParameters, SpiSetters, findings) is { } defaults)
        {
            changes.Add(defaults);
        }

        if (inPerformanceOptions.Count > 0 && byId.TryGetValue(ModeId, out var mode) && mode.Status == FindingStatus.Info)
        {
            // Une marque « voulu » posée quand MAUS le comptait comme une optimisation est toujours respectée.
            var deviation = mode with { Status = FindingStatus.Improvable };
            if (context.Preferences.AcknowledgementFor(deviation) is null)
            {
                // Le mode suit ce qu'il accompagne : cochée d'avance, sa case serait seule à l'être quand les autres effets sont tous au choix.
                var onlyChoices = inPerformanceOptions.TrueForAll(c => c.IsChoice);
                changes.AddRange(RegistryRulePlanner.Plan(Id, Rules.Value.Where(r => r.Id == ModeId), [deviation])
                    .Select(change => change with { Follows = [.. inPerformanceOptions.Select(c => c.Id)], Recommended = !onlyChoices, IsChoice = onlyChoices }));
            }
        }

        return changes;
    }

    private static Finding ModeAsInformation(Finding finding) => finding.Id == ModeId && finding.Status == FindingStatus.Improvable
        ? finding with { Status = FindingStatus.Info, Severity = Severity.Info, Expected = null, Fixable = false }
        : finding;

    /// <summary>Un des quatre effets que MAUS conseille de garder : coupé, il gêne vraiment et reste une optimisation.</summary>
    private static bool IsKept(string id) => id.StartsWith("M06.keep", StringComparison.Ordinal);

    /// <summary>Case de la fenêtre « Options de performances » : ni les boutons de la barre des tâches, ni la transparence (Paramètres > Couleurs).</summary>
    private static bool IsInPerformanceOptions(string changeId) => changeId is not ("M06.widgets" or "M06.taskview" or "M06.transparency");

    private PlannedChange Change(string id, string title, string description, string category, SettingWrite write) => new()
    {
        Id = id,
        ModuleId = Id,
        Title = title,
        Description = description,
        Category = category,
        Gain = GainOf(id),
        Writes = [write],
    };

    /// <summary>Un effet conservé, remis, aide à voir ; les autres corrections de cette page retirent un effet.</summary>
    private static string GainOf(string id) => id switch
    {
        "M06.keep.drag" => T("Fenêtres plus faciles à placer, sans gain de vitesse."),
        "M06.keep.fonts" => T("Texte plus facile à lire, sans gain de vitesse."),
        _ => T("Windows paraît plus réactif ; c'est surtout visuel."),
    };

    /// <summary>
    /// Les Widgets sont coupés soit par la stratégie <c>AllowNewsAndInterests</c> (Pro et plus), soit par <c>TaskbarDa</c>,
    /// que le pilote UCPD protège en écriture sur les builds récents.
    /// </summary>
    private static Finding DetectWidgets(IRegistryReader registry, IPackageInventory packages, WindowsInfo windows)
    {
        var title = T("Widgets");
        try
        {
            var policy = registry.GetDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests");
            var taskbar = registry.GetDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa");
            var missing = IsWidgetsPackageMissing(packages);
            var disabled = policy == 0 || taskbar == 0 || missing;
            var finding = new Finding
            {
                Id = "M06.widgets",
                Title = title,
                Category = T("Barre des tâches"),
                Status = disabled ? FindingStatus.Ok : FindingStatus.Improvable,
                Severity = Severity.Low,
                Current = missing ? T("non installés") : disabled ? T("désactivés") : T("actifs"),
                Expected = T("désactivés"),
                Explanation = T("Le panneau Widgets charge du contenu en ligne en arrière-plan (actualités, météo, publicités).")
                    + (disabled || windows.IsHomeEdition ? string.Empty : AdviceTexts.InRegistry("AllowNewsAndInterests")),
                SettingsPage = disabled ? null : TaskbarSettingsPage,
                Fixable = !disabled && !windows.IsHomeEdition,
            };
            if (!disabled)
            {
                finding = finding.AsChoice(Finding.TasteAdvice + T(" Pour couper les Widgets : Paramètres > Personnalisation > Barre des tâches."));
            }

            // Le bouton et le paquet sont ceux du compte lu ; la stratégie, elle, vaut pour tout le PC. Actifs, elle n'est pas posée : le
            // constat reste, avec sa correction, là où MAUS sait la poser, mais sans dire que les Widgets sont actifs dans les autres profils.
            return finding with
            {
                ReadInProfile = true,
                WithoutProfile = policy == 0
                    ? finding with { Current = T("désactivés") }
                    : disabled || windows.IsHomeEdition ? null : finding with
                    {
                        Current = T("non coupés pour tout le PC"),

                        // Une marque « voulu » posée depuis son propre compte vaut toujours.
                        FormerCurrent = T("actifs"),
                        Explanation = finding.Explanation + T(" MAUS tourne sous un autre compte : il n'a pas lu le bouton des Widgets de votre profil. Si vous les avez déjà coupés dans votre session, il n'y a rien à faire."),
                    },
            };
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired("M06.widgets", title, T("Barre des tâches"));
        }
    }

    /// <summary>Vrai seulement si l'inventaire a répondu sans le paquet : illisible, les Widgets sont supposés présents.</summary>
    private static bool IsWidgetsPackageMissing(IPackageInventory packages)
    {
        try
        {
            return !packages.GetUserPackages().Any(p => p.Name.Equals(WidgetsPackage, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private static Finding DetectMinimizeAnimation(ISystemParametersReader parameters)
    {
        const string id = "M06.minimize-animation";
        var title = T("Animation de réduction et d'agrandissement");
        var current = parameters.GetMinimizeAnimation();
        if (current is null)
        {
            return Finding.Unknown(id, title, T("Lecture du paramètre système impossible."), Category);
        }

        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = Category,
            Status = current.Value ? FindingStatus.Improvable : FindingStatus.Ok,
            Severity = Severity.Low,
            Current = OnOff(current.Value),
            Expected = OnOff(false),
            Fixable = current.Value,
            ReadInProfile = true,
            Explanation = T("L'animation retarde l'apparition des fenêtres réduites ou agrandies."),
        };
        return current.Value ? finding.AsChoice() : finding;
    }

    private static string OnOff(bool value) => value ? T("activé") : T("désactivé");
}
