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

/// <summary>
/// « Ouvrir MAUS » vient d'être cliqué dans l'alerte de la semaine : si la fenêtre est déjà ouverte sur une autre page, elle montre
/// l'accueil en revenant devant. Lue une fois, et valable peu de temps : une demande restée là ne change pas la page un autre jour.
/// Simple date dans le profil : elle ne change que la page affichée.
/// </summary>
public sealed class OpenHomeRequest(string path)
{
    /// <summary>Durée choisie par MAUS : largement de quoi ramener la fenêtre devant, même sur un PC lent.</summary>
    internal static readonly TimeSpan ValidFor = TimeSpan.FromMinutes(2);

    public static OpenHomeRequest CreateDefault() =>
        new(Path.Combine(Platform.UserData.Folder, "settings", "ouvrir-accueil.txt"));

    public void Write(DateTimeOffset at)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, at.ToString("O", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("alerte de la semaine : demande d'accueil non écrite (" + ex.GetType().Name + ")");
        }
    }

    /// <returns><c>false</c> si la demande n'a pas pu être retirée : elle reviendrait à chaque fois.</returns>
    public bool Clear()
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // Rien n'a encore été écrit dans ce dossier.
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("alerte de la semaine : demande d'accueil non retirée (" + ex.GetType().Name + ")");
            return false;
        }
    }

    /// <summary>Lit la demande et la retire ; vrai seulement si elle vient d'être faite.</summary>
    public bool Take(DateTimeOffset now)
    {
        string text;
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("alerte de la semaine : demande d'accueil illisible (" + ex.GetType().Name + ")");
            return false;
        }

        return Clear()
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            && now - at is var age && age >= TimeSpan.Zero && age <= ValidFor;
    }
}
