using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;
using static Maus.Core.Modules.M07GameBar.GameBarKeys;

namespace Maus.Core.Modules.M07GameBar;

/// <summary>
/// Module 7 — Xbox Game Bar. Distingue la superposition (Win+G), l'enregistrement en arrière-plan et le Mode Jeu :
/// seul l'enregistrement en arrière-plan a un coût notable, et le Mode Jeu reste activé dans tous les cas.
/// La Game Bar n'est jamais désinstallée ; sur un Ryzen X3D à deux CCD, elle est recommandée.
/// </summary>
public sealed class GameBarModule : IFixableModule
{
    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;

    // Pages Jeux des Paramètres (Microsoft Learn, « Launch Windows Settings ») où les conseils envoient l'utilisateur.

    /// <summary>Jeux > Captures (« Game DVR »).</summary>
    internal const string CapturesPage = "ms-settings:gaming-gamedvr";

    /// <summary>Jeux > Mode Jeu.</summary>
    internal const string GameModePage = "ms-settings:gaming-gamemode";

    /// <summary>Jeux > Game Bar.</summary>
    internal const string GameBarPage = "ms-settings:gaming-gamebar";

    public string Id => "M07";

    public string Title => "Xbox Game Bar";

    public int Order => 70;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var registry = context.Registry;
        var x3d = context.Hardware.Cpu.IsAsymmetricDualCcdX3D;
        var packages = GamingPackages.TryRead(context.Packages);
        var (profile, chosen) = GamingPackages.Choose(x3d, packages, context.Preferences.GameBarProfile);
        cancellationToken.ThrowIfCancellationRequested();

        var findings = new List<Finding>
        {
            DetectBackgroundRecording(registry),
            DetectGameBarPackage(registry, packages, x3d, context.Windows.EditionId is "EnterpriseS" or "IoTEnterpriseS"),
            DetectGameMode(registry, x3d),
        };

        if (x3d)
        {
            findings.Add(DetectX3DRecommendation(context, packages, profile));
        }

        // Sans choix de l'utilisateur ni Ryzen X3D, le profil de jeu est déduit des applications du compte lu.
        var fromApps = !chosen && !x3d && packages is not null;
        findings.Add(DescribeProfile(context, profile, packages, chosen) with
        {
            ReadInProfile = packages is not null,
            WithoutProfile = packages is null || fromApps ? null : DescribeProfile(context, profile, null, chosen),
        });
        findings.Add(DetectCaptures(registry, profile, chosen));
        findings.Add(DetectControllerButton(registry, profile, chosen));
        findings.Add(DetectRecordingPolicy(registry, context.Windows, profile, fromApps, cpuNeedsGameBar: x3d).OfferFix(context));

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    public IReadOnlyList<PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);
        return GameBarPlanner.Plan(Id, context, findings);
    }

    /// <summary>« Enregistrer ce qu'il s'est passé » : absente, la valeur vaut 0 (désactivé), comme le défaut de Windows.</summary>
    private static Finding DetectBackgroundRecording(IRegistryReader registry)
    {
        const string id = "M07.background-recording";
        var title = T("Enregistrement en arrière-plan");
        return Guard(id, title, Recording, () =>
        {
            var value = registry.GetDword(Hkcu, GameDvrUser, "HistoricalCaptureEnabled");
            var on = value is not null and not 0;
            return new Finding
            {
                Id = id,
                Title = title,
                Category = Recording,
                Status = on ? FindingStatusExtensions.ForDeviation(Severity.Low) : FindingStatus.Ok,
                Severity = Severity.Low,
                Current = value switch
                {
                    null => T("désactivé (par défaut)"),
                    0 => T("désactivé"),
                    _ => T("activé"),
                },
                Expected = T("désactivé, quel que soit le profil"),
                Explanation =
                    T("« Enregistrer ce qu'il s'est passé » filme la partie en continu pour pouvoir sauvegarder les dernières minutes après coup. " +
                    "C'est la partie de la Game Bar qui sollicite le plus la machine (carte graphique et disque)."),
                Advice = on
                    ? T("Couper « Enregistrer ce qu'il s'est passé » dans Paramètres > Jeux > Captures. Les captures manuelles restent possibles.")
                    : null,
                SettingsPage = on ? CapturesPage : null,
                Fixable = on,
                ReadInProfile = true,
            };
        });
    }

    /// <summary>Sans la Game Bar, le lien <c>ms-gamingoverlay</c> n'a plus d'application associée et Windows affiche une fenêtre d'erreur.</summary>
    private static Finding DetectGameBarPackage(IRegistryReader registry, GamingPackages? packages, bool x3d, bool ltsc)
    {
        const string id = "M07.gamebar-package";
        var title = T("Application Game Bar");
        if (packages is null)
        {
            return Finding.Unknown(id, title, T("L'inventaire des applications n'a pas pu être lu."), Overlay);
        }

        if (packages.GameBar is { } gameBar)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = Overlay,
                Status = FindingStatus.Ok,
                Severity = Severity.Medium,
                Current = T("installée (version {0})", gameBar.Version),
                Expected = T("installée"),
                Explanation =
                    T("La Game Bar (Win+G) est la superposition de jeu de Windows. MAUS ne la désinstalle jamais : sans elle, " +
                    "Windows affiche une fenêtre d'erreur quand un jeu ou le raccourci Win+G l'appelle."),
                ReadInProfile = true,
            };
        }

        // Éditions LTSC : pas de Microsoft Store (comme dans M01.system-apps), donc pas de réinstallation possible par le Store.
        if (ltsc)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = Overlay,
                Status = FindingStatus.Info,
                Current = T("absente"),
                Explanation = T("La Game Bar (Microsoft.XboxGamingOverlay) est absente. Les éditions LTSC de Windows n'ont pas de Microsoft Store : " +
                    "MAUS n'en fait pas un écart et ne propose pas de la réinstaller par le Store."),
                ReadInProfile = true,
            };
        }

        var explanation =
            T("La Game Bar (Microsoft.XboxGamingOverlay) est absente. Le raccourci Win+G et certains jeux appellent pourtant le lien " +
            "ms-gamingoverlay, qui n'a plus d'application associée : Windows affiche alors une fenêtre d'erreur.");
        var games = CountRecognizedGames(registry);
        if (games > 0)
        {
            explanation += games == 1
                ? T(" Windows reconnaît 1 jeu sur ce PC.")
                : T(" Windows reconnaît {0} jeux sur ce PC.", games.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (x3d)
        {
            explanation += T(" Sur votre Ryzen X3D, elle sert aussi à placer les jeux sur les cœurs dotés du V-Cache.");
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = Overlay,
            Status = FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = T("absente"),
            Expected = T("installée"),
            Explanation = explanation,
            Advice =
                T("Réinstaller « Game Bar » depuis le Microsoft Store (identifiant {0}), ou avec la commande " +
                "« winget install --id {0} --source msstore ».", GameBarStoreId),
            ReadInProfile = true,
        };
    }

    /// <summary>Mode Jeu : absent, <c>AutoGameModeEnabled</c> vaut activé. Il reste activé dans tous les profils.</summary>
    private static Finding DetectGameMode(IRegistryReader registry, bool x3d)
    {
        const string id = "M07.game-mode";
        var title = T("Mode Jeu");
        return Guard(id, title, GameMode, () =>
        {
            var value = registry.GetDword(Hkcu, GameBarUser, "AutoGameModeEnabled");
            var off = value == 0;
            var severity = x3d ? Severity.Medium : Severity.Low;
            var explanation =
                T("Le Mode Jeu donne la priorité au jeu en cours et empêche Windows Update d'installer des pilotes ou d'afficher " +
                "des notifications de redémarrage pendant la partie. MAUS le laisse activé dans tous les cas.");
            if (x3d)
            {
                explanation += T(" Votre processeur a deux groupes de cœurs : le Mode Jeu aide aussi la Game Bar à placer le jeu sur le bon, celui qui a le V-Cache (plus de mémoire rapide).");
            }

            return new Finding
            {
                Id = id,
                Title = title,
                Category = GameMode,
                Status = off ? FindingStatusExtensions.ForDeviation(severity) : FindingStatus.Ok,
                Severity = severity,
                Current = value switch
                {
                    null => T("activé (par défaut)"),
                    0 => T("désactivé"),
                    _ => T("activé"),
                },
                Expected = T("activé"),
                Explanation = explanation,
                Advice = off ? T("Activer « Mode Jeu » dans Paramètres > Jeux > Mode Jeu.") : null,
                SettingsPage = off ? GameModePage : null,
                Fixable = off,
                ReadInProfile = true,
            };
        });
    }

    /// <summary>Décision du projet : sur un X3D à deux CCD asymétrique, Game Bar et Mode Jeu sont recommandés ; l'utilisateur peut refuser.</summary>
    private static Finding DetectX3DRecommendation(AuditContext context, GamingPackages? packages, GamingProfile? profile)
    {
        const string id = "M07.x3d-vcache";
        var title = T("Ryzen X3D à deux CCD : garder la Game Bar et le Mode Jeu");
        return Guard(id, title, Profile, () =>
        {
            var gameBar = packages is null ? T("inconnue") : packages.GameBar is null ? T("absente") : T("installée");
            var gameMode = context.Registry.GetDword(Hkcu, GameBarUser, "AutoGameModeEnabled") == 0 ? T("désactivé") : T("activé");

            // Le processeur et la recommandation valent pour tout le PC ; l'application et le Mode Jeu, pour ce compte seulement.
            return Describe(gameBar, gameMode) with { ReadInProfile = true, WithoutProfile = Describe(T("inconnue"), T("inconnu")) };

            Finding Describe(string gameBar, string gameMode) => new()
            {
                Id = id,
                Title = title,
                Category = Profile,
                Status = FindingStatus.Info,
                Severity = Severity.Info,
                Current = T("{0} ; Game Bar : {1} ; Mode Jeu : {2}", context.Hardware.Cpu.Name, gameBar, gameMode),
                Expected = T("Game Bar installée, activée et à jour, avec le Mode Jeu (recommandé)"),
                Explanation =
                    T("Sur ce processeur, un seul des deux blocs de cœurs (CCD) porte le cache 3D V-Cache. La Game Bar reconnaît les jeux " +
                    "et, avec le Mode Jeu, les place sur ce bloc, ce qui donne les meilleures performances. Un jeu non reconnu peut être " +
                    "marqué comme jeu depuis Win+G."),
                Advice = profile is null or GamingProfile.X3D
                    ? T("Recommandé : garder la Game Bar et le Mode Jeu. Vous pouvez choisir de les couper après avertissement : " +
                      "vos jeux risquent alors de tourner sur le bloc de cœurs sans V-Cache.")
                    : T("Vous avez choisi un autre profil que celui conseillé pour ce processeur : vos jeux risquent de tourner sur le bloc de cœurs sans V-Cache. " +
                      "Le profil conseillé garde la Game Bar complète.") + AdviceTexts.WhereToChoose(context),
            };
        });
    }

    /// <summary>Ce que veut dire « Ryzen X3D à deux CCD » : dans le constat du profil et sous la liste où la personne le choisit.</summary>
    public static string X3DProfileNote => T("Le profil avec la Game Bar complète est conseillé sur un Ryzen X3D à deux CCD : un processeur AMD à deux groupes de cœurs, dont un seul a le V-Cache (plus de mémoire rapide). La Game Bar et le Mode Jeu placent vos jeux sur ce groupe.");

    private static Finding DescribeProfile(AuditContext context, GamingProfile? profile, GamingPackages? packages, bool chosenByUser)
    {
        const string id = "M07.profile";
        var title = chosenByUser ? T("Profil de jeu choisi par vous") : T("Profil de jeu proposé");
        if (profile is null)
        {
            return Finding.Unknown(id, title, T("Le profil n'a pas pu être proposé : l'inventaire des applications n'a pas pu être lu."), Profile);
        }

        var (label, explanation) = profile.Value switch
        {
            GamingProfile.X3D => (
                T("Profil 3 : Ryzen X3D à deux CCD"),
                T("Game Bar installée, activée et à jour, avec le Mode Jeu ; seul l'enregistrement en arrière-plan est coupé.") + " " + X3DProfileNote),
            GamingProfile.XboxApp when !chosenByUser => (
                T("Profil 2 : app Xbox ou Services de jeu installés"),
                T("L'app Xbox ou les Services de jeu sont installés : MAUS laisse la superposition et ne coupe que l'enregistrement en arrière-plan. " +
                "MAUS ne sait pas si vous vous en servez.")),
            GamingProfile.XboxApp => (
                T("Profil 2 : j'utilise l'app Xbox ou le Game Pass"),
                T("La superposition peut rester, seul l'enregistrement en arrière-plan est coupé. " +
                "L'app Xbox et les Services de jeu ne sont jamais modifiés.")),
            _ when !chosenByUser => (
                T("Profil 1 : je n'utilise ni l'app Xbox ni le Game Pass"),
                T("Ni l'app Xbox ni les Services de jeu ne sont installés : MAUS conseille seulement de couper l'enregistrement en arrière-plan. " +
                "Couper aussi les captures et l'ouverture par la manette reste au choix : MAUS ne sait pas si vous vous en servez.")),
            _ => (
                T("Profil 1 : je n'utilise ni l'app Xbox ni le Game Pass"),
                T("Captures, enregistrement en arrière-plan et ouverture par la manette sont coupés. Aucun interrupteur global n'est " +
                "documenté : Win+G ouvre encore la Game Bar, qui reste installée.")),
        };

        return new Finding
        {
            Id = id,
            Title = title,
            Category = Profile,
            Status = FindingStatus.Info,
            Severity = Severity.Info,
            Current = packages is null
                ? label
                : T("{0} (app Xbox : {1} ; Services de jeu : {2})", label, (packages.XboxApp is null ? T("absente") : T("installée")), (packages.GamingServices is null ? T("absents") : T("installés"))),
            Expected = T("au choix de l'utilisateur"),
            Explanation = explanation,
            Advice = (chosenByUser ? T("Vous avez choisi ce profil : MAUS s'y tient.") : T("Ce profil est seulement présélectionné : vous pouvez en préférer un autre."))
                + AdviceTexts.WhereToChoose(context),
        };
    }

    /// <summary>Captures de jeu : jugées seulement si la personne a choisi elle-même le profil 1 (seulement déduit, il les laisse au choix) ; inchangées dans les autres profils.</summary>
    private static Finding DetectCaptures(IRegistryReader registry, GamingProfile? profile, bool chosen)
    {
        const string id = "M07.captures";
        var title = T("Captures de jeu (clips et captures d'écran)");
        return Guard(id, title, Recording, () =>
        {
            var gameDvr = registry.GetDword(Hkcu, GameConfigStore, "GameDVR_Enabled");
            var appCapture = registry.GetDword(Hkcu, GameDvrUser, "AppCaptureEnabled");
            var disabledCount = (gameDvr == 0 ? 1 : 0) + (appCapture == 0 ? 1 : 0);
            var current = disabledCount switch
            {
                0 => T("activées"),
                1 => T("désactivées en partie"),
                _ => T("désactivées"),
            };
            var explanation = T("Les captures permettent d'enregistrer des clips et des captures d'écran avec la Game Bar. Elles ne coûtent rien tant " +
                "que vous ne vous en servez pas ; l'enregistrement en arrière-plan est traité à part.");

            if (profile == GamingProfile.NoXbox)
            {
                var compliant = disabledCount == 2;
                var finding = new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Recording,
                    Status = compliant ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Low),
                    Severity = Severity.Low,
                    Current = current,
                    Expected = T("désactivées si vous n'utilisez ni l'app Xbox ni le Game Pass"),
                    Explanation = explanation,
                    ReadInProfile = true,
                    Advice = compliant ? null : T("Couper les captures dans Paramètres > Jeux > Captures, ou depuis la Game Bar (Win+G > Paramètres > Captures)."),
                    SettingsPage = compliant ? null : CapturesPage,
                    Fixable = !compliant,
                };

                // L'absence de l'app Xbox ne prouve pas que personne n'enregistre ses parties avec Win+G.
                return compliant || chosen ? finding : finding.AsChoice(
                    Finding.TasteAdvice + T(" Pour couper les captures : Paramètres > Jeux > Captures, ou la Game Bar (Win+G > Paramètres > Captures)."));
            }

            return Unchanged(id, title, Recording, current, profile, explanation);
        });
    }

    /// <summary>Ouverture par le bouton Xbox de la manette : absente, la valeur vaut activé. Jugée comme les captures.</summary>
    private static Finding DetectControllerButton(IRegistryReader registry, GamingProfile? profile, bool chosen)
    {
        const string id = "M07.controller-button";
        var title = T("Ouverture de la Game Bar par le bouton Xbox de la manette");
        return Guard(id, title, Overlay, () =>
        {
            var value = registry.GetDword(Hkcu, GameBarUser, "UseNexusForGameBarEnabled");
            var on = value != 0;
            var current = value switch
            {
                null => T("activée (par défaut)"),
                0 => T("désactivée"),
                _ => T("activée"),
            };
            var explanation = T("Un appui sur le bouton Xbox d'une manette ouvre la Game Bar, parfois par erreur en pleine partie.");

            if (profile == GamingProfile.NoXbox)
            {
                var finding = new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Overlay,
                    Status = on ? FindingStatusExtensions.ForDeviation(Severity.Low) : FindingStatus.Ok,
                    Severity = Severity.Low,
                    Current = current,
                    Expected = T("désactivée si vous n'utilisez ni l'app Xbox ni le Game Pass"),
                    Explanation = explanation,
                    ReadInProfile = true,
                    Advice = on ? T("Couper « Autorisez votre manette à ouvrir la Game Bar » dans Paramètres > Jeux > Game Bar.") : null,
                    SettingsPage = on ? GameBarPage : null,
                    Fixable = on,
                };
                return !on || chosen ? finding : finding.AsChoice(
                    Finding.TasteAdvice + T(" Pour la couper : « Autorisez votre manette à ouvrir la Game Bar », dans Paramètres > Jeux > Game Bar."));
            }

            return Unchanged(id, title, Overlay, current, profile, explanation);
        });
    }

    /// <summary>Nom complet de la stratégie dans Windows et nom de sa valeur, pour un technicien.</summary>
    private static string PolicyName => T(" Nom de cette stratégie dans Windows : « Active ou désactive Enregistrement et diffusion de jeux Windows » (AllowGameDVR).");

    /// <summary>Stratégie <c>AllowGameDVR</c> : verrou optionnel du profil 1, à ne jamais poser sur un Ryzen X3D à deux CCD.</summary>
    /// <param name="fromApps">Profil de jeu déduit des applications du compte lu : il ne vaut que pour ce compte.</param>
    /// <param name="cpuNeedsGameBar">Ryzen X3D à deux CCD ; faux si son profil a été choisi à la main sur un autre processeur.</param>
    private static Finding DetectRecordingPolicy(IRegistryReader registry, WindowsInfo windows, GamingProfile? profile, bool fromApps, bool cpuNeedsGameBar)
    {
        var x3d = profile == GamingProfile.X3D;
        const string id = "M07.gamedvr-policy";
        var title = T("Stratégie d'enregistrement des jeux");
        var x3dExpected = cpuNeedsGameBar
            ? T("enregistrement autorisé (votre processeur a besoin de la Game Bar)")
            : T("enregistrement autorisé (votre profil de jeu garde la Game Bar complète)");
        return Guard(id, title, Recording, () =>
        {
            var value = registry.GetDword(Hklm, GameDvrPolicy, "AllowGameDVR");
            if (value != 0)
            {
                return new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Recording,
                    Status = FindingStatus.Ok,
                    Severity = Severity.Info,
                    Current = value is null ? T("non configurée (enregistrement autorisé)") : T("enregistrement autorisé"),
                    Expected = x3d ? x3dExpected : T("non configurée, ou 0 si vous n'utilisez ni l'app Xbox ni le Game Pass"),
                    Explanation = (value is null
                        ? T("Cette stratégie peut interdire l'enregistrement des jeux pour tous les utilisateurs. Elle n'est pas posée.")
                        : T("Cette stratégie peut interdire l'enregistrement des jeux pour tous les utilisateurs. Ici, elle l'autorise.")) + PolicyName,
                };
            }

            if (x3d)
            {
                return new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Recording,
                    Status = FindingStatusExtensions.ForDeviation(Severity.Medium),
                    Severity = Severity.Medium,
                    Current = T("enregistrement interdit (0)"),
                    Expected = x3dExpected,
                    Explanation = (cpuNeedsGameBar
                        ? T("Un réglage de Windows (une stratégie) coupe les fonctions de jeu de la Game Bar. Votre processeur a deux groupes de cœurs, et la Game Bar " +
                            "place les jeux sur le bon : celui qui a le V-Cache (plus de mémoire rapide).")
                        : T("Un réglage de Windows (une stratégie) coupe les fonctions de jeu de la Game Bar. Le profil de jeu que vous avez choisi garde la Game Bar complète.")) + PolicyName,
                    Reason = cpuNeedsGameBar
                        ? T("Votre processeur a deux groupes de cœurs, et la Game Bar place les jeux sur le bon : ce réglage la bloque en partie.")
                        : T("Le profil de jeu que vous avez choisi garde la Game Bar complète : ce réglage la bloque en partie."),
                    Advice = T("Retirer ce blocage pour que la Game Bar redevienne pleinement active."),
                    Fixable = true,
                };
            }

            // Verrou optionnel du profil 1 seulement : avec l'app Xbox, ou sans profil connu, il n'a pas lieu d'être et se retire.
            if (profile != GamingProfile.NoXbox)
            {
                return new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Recording,
                    Status = FindingStatusExtensions.ForDeviation(Severity.Low),
                    Severity = Severity.Low,
                    Current = T("enregistrement interdit (0)"),
                    Expected = T("non configurée, ou 0 si vous n'utilisez ni l'app Xbox ni le Game Pass"),
                    Explanation = T("Cette stratégie interdit l'enregistrement des jeux pour tous les utilisateurs de ce PC. Elle n'est utile que si vous n'utilisez ni l'app Xbox ni le Game Pass.") + PolicyName,
                    Advice = T("Retirer ce blocage : chacun choisit alors d'enregistrer ou non ses jeux, dans Paramètres > Jeux."),
                    Fixable = true,

                    // La stratégie vaut pour tout le PC ; ce sont les applications de ce compte qui en font un écart.
                    ReadInProfile = fromApps,
                    WithoutProfile = fromApps ? Locked() : null,
                };
            }

            return Locked();
        });

        Finding Locked()
        {
            var explanation = T("Verrou facultatif, sans l'app Xbox ni le Game Pass : l'enregistrement des jeux est interdit pour tous les utilisateurs de ce PC.") + PolicyName;
            if (windows.IsHomeEdition)
            {
                explanation += T(" Sur Windows Famille, cette stratégie n'est pas garantie.");
            }

            return new Finding
            {
                Id = id,
                Title = title,
                Category = Recording,
                Status = FindingStatus.Info,
                Severity = Severity.Info,
                Current = T("enregistrement interdit (0)"),
                Expected = T("non configurée, ou 0 si vous n'utilisez ni l'app Xbox ni le Game Pass"),
                Explanation = explanation,
            };
        }
    }

    private static Finding Unchanged(string id, string title, string category, string current, GamingProfile? profile, string explanation) => new()
    {
        Id = id,
        Title = title,
        Category = category,
        Status = FindingStatus.Info,
        Severity = Severity.Info,
        Current = current,
        Expected = profile switch
        {
            GamingProfile.XboxApp => T("inchangé si vous utilisez l'app Xbox ou le Game Pass"),
            GamingProfile.X3D => T("inchangé (la Game Bar reste complète)"),
            _ => T("selon le profil choisi"),
        },
        Explanation = explanation,
        ReadInProfile = true,
    };

    /// <summary>Jeux reconnus par Windows (sous-clés de <c>GameConfigStore\Children</c>), ou <c>null</c> si illisible.</summary>
    private static int? CountRecognizedGames(IRegistryReader registry) =>
        RegistryReaderExtensions.ValueOrNull(() => registry.GetSubKeyNames(Hkcu, GameConfigStoreChildren).Count);

    private static Finding Guard(string id, string title, string category, Func<Finding> check) => Finding.Guard(id, title, category, check);
}
