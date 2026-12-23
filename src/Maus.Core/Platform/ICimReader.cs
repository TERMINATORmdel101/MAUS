using static Maus.Core.Localization.Texts;

namespace Maus.Core.Platform;

/// <summary>Requêtes CIM/WMI en lecture seule.</summary>
public interface ICimReader
{
    /// <summary>Exécute une requête WQL « SELECT » et renvoie les instances.</summary>
    /// <exception cref="MausAccessDeniedException">Accès refusé (souvent : droits administrateur requis).</exception>
    /// <exception cref="DataSourceUnavailableException">Espace de noms ou classe absent sur ce PC.</exception>
    IReadOnlyList<CimRow> Query(string wql, string scope = CimScopes.Default);

    /// <summary>
    /// Appelle une méthode de lecture sur la première instance renvoyée par <paramref name="wql"/>
    /// (par exemple <c>Win32_PnPEntity.GetDeviceProperties</c>) et renvoie ses paramètres de sortie.
    /// Réservé aux méthodes sans effet de bord.
    /// </summary>
    CimRow? InvokeMethod(string wql, string method, IReadOnlyDictionary<string, object?>? parameters = null, string scope = CimScopes.Default);
}

public static class CimScopes
{
    public const string Default = @"root\cimv2";
    public const string Wmi = @"root\wmi";
    public const string DeviceGuard = @"root\Microsoft\Windows\DeviceGuard";
    public const string Defender = @"root\Microsoft\Windows\Defender";
    public const string Storage = @"root\Microsoft\Windows\Storage";
    public const string StandardCimv2 = @"root\StandardCimv2";
    public const string SecurityCenter2 = @"root\SecurityCenter2";
    public const string BitLocker = @"root\cimv2\Security\MicrosoftVolumeEncryption";
    public const string TaskScheduler = @"root\Microsoft\Windows\TaskScheduler";
    public const string SystemRestore = @"root\default";

    /// <summary>Puce TPM (<c>Win32_Tpm</c>) : lisible seulement en administrateur.</summary>
    public const string Tpm = @"root\cimv2\Security\MicrosoftTpm";
}

/// <summary>Questions posées telles quelles par plusieurs modules.</summary>
public static class CimQueries
{
    /// <summary>
    /// Toutes les fonctionnalités facultatives, sans filtre (<see cref="CimReaderExtensions.QueryNeverEmpty"/>) : Windows y inscrit aussi celles
    /// qui sont désactivées. Une fonctionnalité qui manque à une liste non vide n'existe pas sur ce PC ; une liste vide ne dit rien.
    /// </summary>
    public const string OptionalFeatures = "SELECT Name, InstallState FROM Win32_OptionalFeature";
}

/// <summary>Lecture tolérante : une source refusée ou absente ne donne aucune ligne.</summary>
public static class CimReaderExtensions
{
    /// <summary>Les lignes de la requête, ou aucune si la source est refusée ou absente. Là où un constat doit distinguer les deux, appeler <see cref="ICimReader.Query"/>.</summary>
    public static IReadOnlyList<CimRow> QueryOrEmpty(this ICimReader cim, string wql, string scope = CimScopes.Default)
    {
        ArgumentNullException.ThrowIfNull(cim);
        try
        {
            return cim.Query(wql, scope);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return [];
        }
    }

    /// <summary>
    /// Les lignes d'une question dont la réponse n'est jamais vide sur un Windows en état : ses services, ses tâches planifiées, ses
    /// fonctionnalités facultatives… Là, une liste vide rendue sans erreur ne veut pas dire « il n'y en a pas » mais « pas de réponse » : elle
    /// donne la même exception qu'une source absente. Pour une chose qu'un PC peut ne pas avoir, appeler <see cref="ICimReader.Query"/>.
    /// </summary>
    /// <exception cref="MausAccessDeniedException">Accès refusé.</exception>
    /// <exception cref="DataSourceUnavailableException">Source absente, ou aucune ligne.</exception>
    public static IReadOnlyList<CimRow> QueryNeverEmpty(this ICimReader cim, string wql, string scope = CimScopes.Default)
    {
        ArgumentNullException.ThrowIfNull(cim);
        return cim.Query(wql, scope) is { Count: > 0 } rows ? rows : throw new DataSourceUnavailableException(T("Windows n'a rien répondu."));
    }

    /// <summary>La première ligne, s'il y en a une.</summary>
    public static CimRow? FirstOrNull(this IReadOnlyList<CimRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Count > 0 ? rows[0] : null;
    }
}
