using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.Core;

/// <summary>Tout ce qu'un module peut lire pendant la détection. Chaque accès passe par une interface pour rester testable.</summary>
public sealed record AuditContext
{
    public required IRegistryReader Registry { get; init; }

    public required ICimReader Cim { get; init; }

    public required ICommandRunner Commands { get; init; }

    public ISystemParametersReader SystemParameters { get; init; } = new Win32SystemParametersReader();

    public IEventLogReader EventLogs { get; init; } = new WindowsEventLogReader();

    public IPackageInventory Packages { get; init; } = new WinRtPackageInventory();

    public IFileSystemReader Files { get; init; } = new LocalFileSystemReader();

    public required WindowsInfo Windows { get; init; }

    public required HardwareProfile Hardware { get; init; }

    public bool IsElevated { get; init; }

    /// <summary>Choix de l'utilisateur (profil Game Bar, alimentation du portable, constats « voulus »).</summary>
    public UserPreferences Preferences { get; init; } = UserPreferences.Default;

    /// <summary>Horloge injectée, pour tester les calculs d'âge (BIOS, pilotes).</summary>
    public DateTimeOffset Now { get; init; } = DateTimeOffset.Now;

    /// <summary>Fuseau horaire du PC, injecté comme l'horloge.</summary>
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;

    /// <summary>
    /// Audit sans aucun accès réseau (audit de la semaine, personne n'a cliqué) : Windows Update n'est pas interrogé, MAUS lit ce
    /// que Windows a trouvé lui-même lors de sa dernière recherche ; la liste winget n'est pas demandée.
    /// </summary>
    public bool Offline { get; init; }

    /// <summary>Construit le contexte réel à partir du système courant.</summary>
    public static AuditContext CreateDefault()
    {
        var registry = new WindowsRegistryReader();
        var cim = new WmiCimReader();
        return new AuditContext
        {
            Registry = registry,
            Cim = cim,
            Commands = new ReadOnlyCommandRunner(),
            Windows = WindowsInfo.Read(registry),
            Hardware = HardwareProfileBuilder.Build(cim, registry),
            IsElevated = ProcessElevation.IsElevated(),
            Preferences = FilePreferencesStore.CreateDefault().Load(),
            Now = DateTimeOffset.Now,
        };
    }

    /// <summary>Même contexte, sans accès réseau (audit de la semaine).</summary>
    public AuditContext WithoutNetwork() => this with { Offline = true };

    /// <summary>Même contexte, avec d'autres préférences (après un choix de l'utilisateur).</summary>
    public AuditContext WithPreferences(UserPreferences preferences) => this with { Preferences = preferences };

    /// <summary>
    /// Sans les droits, le fichier protégé des choix n'est pas lisible : le test suit la copie de l'utilisateur pour les choix qui ne cachent
    /// rien (<see cref="UserPreferences.ForLimitedAudit"/>). Avec les droits, rien ne change : ce fichier a été lu.
    /// </summary>
    public AuditContext WithUserCopy(Func<UserPreferences> copy) => IsElevated ? this : WithPreferences(copy().ForLimitedAudit());
}
