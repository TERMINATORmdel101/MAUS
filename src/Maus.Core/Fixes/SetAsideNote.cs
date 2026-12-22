using System.Globalization;
using Maus.Core.Platform;

namespace Maus.Core.Fixes;

/// <summary>
/// Note laissée dans un dossier protégé neuf qui remplace un dossier mis de côté (<see cref="WindowsDirectoryProtector"/>) : une date,
/// rien d'autre. Elle permet de dire pourquoi l'Historique est vide, sans rien relire de l'ancien dossier.
/// </summary>
internal static class SetAsideNote
{
    /// <summary>Son extension la tient à l'écart des séances, en <c>.json</c>.</summary>
    internal const string FileName = "mis-de-cote.memo";

    public static void Write(string directory, DateTimeOffset at, Action<string> protectFile) =>
        AtomicFile.WriteAllText(Path.Combine(directory, FileName), at.ToString("O", CultureInfo.InvariantCulture), protectFile);

    /// <returns>La date notée, ou <c>null</c> : pas de note, note illisible, non fiable, ou date impossible.</returns>
    public static DateTimeOffset? Read(string directory, Func<string, bool> isTrusted, Action<TimeSpan>? wait = null)
    {
        var read = AtomicFile.ReadText(Path.Combine(directory, FileName), isTrusted, wait);
        return read.State == StoredFileState.Read
            && DateTimeOffset.TryParseExact(read.Text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            && StoredValues.IsPastDate(at)
                ? at
                : null;
    }
}
