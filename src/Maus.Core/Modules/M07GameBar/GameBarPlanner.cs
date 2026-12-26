using Maus.Core.Fixes;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;
using static Maus.Core.Modules.M07GameBar.GameBarKeys;

namespace Maus.Core.Modules.M07GameBar;

/// <summary>
/// Étape Plan du Module 7. Les valeurs sont écrites pour l'utilisateur courant. La Game Bar n'est jamais désinstallée ;
/// sa réinstallation par winget (si elle manque) arrive dans une étape suivante.
/// </summary>
internal static class GameBarPlanner
{
    public static IReadOnlyList<PlannedChange> Plan(string moduleId, AuditContext context, IReadOnlyList<Finding> findings)
    {
        var byId = findings.ToDictionary(f => f.Id, StringComparer.Ordinal);
        bool Deviates(string id) => byId.TryGetValue(id, out var f) && f.Fixable && f.IsDeviation;
        bool IsChoice(string id) => byId[id].IsChoice;

        var (profile, _) = GamingPackages.Choose(context.Hardware.Cpu.IsAsymmetricDualCcdX3D, GamingPackages.TryRead(context.Packages), context.Preferences.GameBarProfile);
        var changes = new List<PlannedChange>();

        // Le gain se lit sur la feuille de l'accueil, la seule confirmation : vrai pour cette correction seule, sans promesse de vitesse.
        void Add(string id, string title, string description, string gain, string category, params SettingWrite[] writes) => changes.Add(new PlannedChange
        {
            Id = id,
            ModuleId = moduleId,
            Title = title,
            Description = description,
            Gain = gain,
            Category = category,
            Writes = writes,
        });

        if (Deviates("M07.background-recording"))
        {
            Add("M07.background-recording", T("Couper l'enregistrement en arrière-plan"),
                T("La partie n'est plus filmée en continu : moins de charge pour la carte graphique et le disque. Les captures manuelles restent possibles."),
                T("Moins de charge pendant les jeux ; MAUS n'a pas mesuré de combien."),
                Recording, Hkcu(GameDvrUser, "HistoricalCaptureEnabled", 0));
        }

        if (Deviates("M07.game-mode"))
        {
            Add("M07.game-mode", T("Réactiver le Mode Jeu"),
                T("Le jeu en cours reçoit la priorité et Windows Update n'installe rien pendant la partie."),
                T("Moins d'interruptions pendant les jeux ; MAUS n'a pas mesuré l'effet sur la vitesse."),
                GameMode, Hkcu(GameBarUser, "AutoGameModeEnabled", 1));
        }

        // Ces deux corrections ne sont proposées que pour ce profil : choisi, la description le dit avec ses mots, pas par son numéro ; seulement
        // déduit des applications, elles restent au choix.
        var withoutXbox = T(" À choisir si vous n'utilisez ni l'app Xbox ni le Game Pass.");
        if (Deviates("M07.captures"))
        {
            Add("M07.captures", T("Couper les captures de jeu"),
                T("Clips et captures d'écran de la Game Bar désactivés. Win+G ouvre encore la Game Bar, qui reste installée.")
                    + (IsChoice("M07.captures") ? T(" Laissez les captures activées si vous enregistrez vos parties avec Win+G.") : withoutXbox),
                T("Aucun enregistrement lancé par erreur, sans gain de vitesse."),
                Recording, Hkcu(GameConfigStore, "GameDVR_Enabled", 0), Hkcu(GameDvrUser, "AppCaptureEnabled", 0));
            changes[^1] = IsChoice("M07.captures") ? changes[^1].AsChoice() : changes[^1];
        }

        if (Deviates("M07.controller-button"))
        {
            Add("M07.controller-button", T("Ne plus ouvrir la Game Bar avec le bouton Xbox de la manette"),
                T("Évite les ouvertures par erreur en pleine partie.") + (IsChoice("M07.controller-button") ? string.Empty : withoutXbox),
                T("Moins d'ouvertures par erreur en pleine partie, sans gain de vitesse."),
                Overlay, Hkcu(GameBarUser, "UseNexusForGameBarEnabled", 0));
            changes[^1] = IsChoice("M07.controller-button") ? changes[^1].AsChoice() : changes[^1];
        }

        if (Deviates("M07.gamedvr-policy") && profile == GamingProfile.X3D)
        {
            Add("M07.gamedvr-policy", T("Retirer la stratégie qui bloque la Game Bar"),
                context.Hardware.Cpu.IsAsymmetricDualCcdX3D
                    ? T("La Game Bar redevient pleinement active pour placer vos jeux sur le bon groupe de cœurs de votre processeur, celui qui a le V-Cache (plus de mémoire rapide).")
                    : T("La Game Bar redevient pleinement active, comme dans le profil de jeu que vous avez choisi."),
                T("Les fonctions de jeu de la Game Bar redeviennent disponibles."),
                Recording, new SettingWrite(SettingKey.Registry("HKLM", GameDvrPolicy, "AllowGameDVR"), null));
        }
        else if (Deviates("M07.gamedvr-policy") && profile != GamingProfile.NoXbox)
        {
            Add("M07.gamedvr-policy", T("Retirer la stratégie qui interdit l'enregistrement des jeux"),
                T("Ce verrou n'est utile que si vous n'utilisez ni l'app Xbox ni le Game Pass. Le retirer rend le choix à chaque utilisateur, dans Paramètres > Jeux."),
                T("L'enregistrement des jeux redevient possible, sans gain de vitesse."),
                Recording, new SettingWrite(SettingKey.Registry("HKLM", GameDvrPolicy, "AllowGameDVR"), null));
        }

        // Verrou optionnel du profil 1 : proposé non coché, jamais en profil 3. Il vaut pour tout le PC : pas proposé quand le profil de jeu est
        // déduit des applications d'un autre compte que celui de la personne devant l'écran (constat mis à part, donc gris).
        var profileKnown = !byId.TryGetValue("M07.profile", out var described) || described.Status != FindingStatus.Unknown;
        if (profile == GamingProfile.NoXbox && profileKnown && !context.Windows.IsHomeEdition && ReadPolicy(context.Registry) != 0)
        {
            changes.Add(new PlannedChange
            {
                Id = "M07.gamedvr-policy",
                ModuleId = moduleId,
                Title = T("Verrouiller l'enregistrement des jeux pour tous les comptes"),
                Description = T("Verrou facultatif, sans l'app Xbox ni le Game Pass : la stratégie interdit l'enregistrement des jeux pour tous les utilisateurs de ce PC."),
                Category = Recording,
                Recommended = false,
                Advanced = true,
                Risk = T("Si vous installez un jour l'app Xbox ou passez au Game Pass, il faudra retirer ce verrou (Annuler)."),
                Warning = context.Hardware.Cpu.IsAsymmetricDualCcdX3D
                    ? T("Votre Ryzen X3D a besoin de la Game Bar pour placer les jeux sur les cœurs dotés du V-Cache : ce verrou peut réduire vos performances en jeu.")
                    : null,
                Writes = [new SettingWrite(SettingKey.Registry("HKLM", GameDvrPolicy, "AllowGameDVR"), SettingValue.Dword(0))],
            });
        }

        return changes;
    }

    private static int? ReadPolicy(IRegistryReader registry)
    {
        try
        {
            return registry.GetDword(Microsoft.Win32.RegistryHive.LocalMachine, GameDvrPolicy, "AllowGameDVR");
        }
        catch (MausAccessDeniedException)
        {
            return 0;
        }
    }

    private static SettingWrite Hkcu(string path, string name, int value) => new(SettingKey.Registry("HKCU", path, name), SettingValue.Dword(value));
}
