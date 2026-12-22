using System.Globalization;

namespace Maus.Core.Reporting;

/// <summary>
/// Trace d'une alerte de l'audit de la semaine restée sans réponse : la petite fenêtre se ferme seule, et Windows arrête la
/// tâche au bout de 30 minutes. Écrite avant d'afficher l'alerte et retirée dès que l'utilisateur répond ; ce qui reste est
/// dit une fois à la prochaine ouverture. Simple texte dans le profil : aucune décision n'en dépend, et un fichier abîmé ne dit rien.
/// </summary>
public sealed class MissedAlertNote(string path)
{
    private bool _written;

    public static MissedAlertNote CreateDefault() =>
        new(Path.Combine(Platform.UserData.Folder, "settings", "alerte-sans-reponse.txt"));

    /// <summary>
    /// La note écrite ici n'est plus là : un MAUS ouvert depuis l'a lue et dite. Note jamais écrite, ou fichier que Windows ne laisse pas
    /// regarder : faux, pour ne jamais faire taire une alerte.
    /// </summary>
    public bool TakenByAnother
    {
        get
        {
            if (!_written)
            {
                return false;
            }

            try
            {
                // Pas File.Exists : il répond « non » aussi quand l'accès est refusé.
                _ = File.GetAttributes(path);
                return false;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public void Write(DateTimeOffset at, int problems)
    {
        _written = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture, $"{at:O};{problems}"));
            _written = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("alerte de la semaine : note non écrite (" + ex.GetType().Name + ")");
        }
    }

    public void Clear()
    {
        _written = false;
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("alerte de la semaine : note non retirée (" + ex.GetType().Name + ")");
        }
    }

    /// <summary>Lit la note et la retire : elle n'est dite qu'une fois ; <c>null</c> s'il n'y en a pas ou si elle est illisible.</summary>
    public (DateTimeOffset At, int Problems)? Take()
    {
        string text;
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("alerte de la semaine : note illisible (" + ex.GetType().Name + ")");
            return null;
        }

        Clear();
        var parts = text.Split(';');
        return parts.Length == 2
            && DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var problems)
            && problems > 0
            ? (at, problems)
            : null;
    }
}
