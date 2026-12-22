namespace Maus.Core.Fixes;

/// <summary>
/// Corrections qui n'en font qu'accompagner d'autres (<see cref="PlannedChange.Follows"/>) : cochées et décochées avec elles, jamais
/// appliquées seules. Les cases vivent dans l'interface ; la règle est ici, la même pour l'onglet Corrections et l'accueil simple.
/// </summary>
public static class FollowingChanges
{
    /// <summary>Ce qui sera vraiment appliqué : les choix, sans une correction qui en accompagne d'autres quand aucune d'elles n'est choisie.</summary>
    public static List<T> Kept<T>(IEnumerable<T> chosen, Func<T, PlannedChange?> changeOf)
    {
        ArgumentNullException.ThrowIfNull(changeOf);

        var all = chosen.ToList();
        var ids = all.Select(c => changeOf(c)?.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return all.FindAll(c => changeOf(c) is not { Follows.Count: > 0 } change || change.Follows.Any(ids.Contains));
    }

    /// <summary>
    /// Après une case cochée ou décochée : la première correction accompagnée coche aussi celle qui la suit (si MAUS la recommande, ou si elle
    /// n'accompagne que des choix), la dernière décochée la décoche. Entre les deux, la case qui suit reste au choix de l'utilisateur.
    /// </summary>
    public static void Sync<T>(IReadOnlyCollection<T> all, T clicked, Func<T, PlannedChange?> changeOf, Func<T, bool> isChosen, Action<T, bool> choose)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(changeOf);
        ArgumentNullException.ThrowIfNull(isChosen);
        ArgumentNullException.ThrowIfNull(choose);

        if (changeOf(clicked)?.Id is not { } id)
        {
            return;
        }

        foreach (var following in all)
        {
            if (changeOf(following) is not { Follows.Count: > 0 } change || !change.Follows.Contains(id))
            {
                continue;
            }

            var accompanied = all.Count(c => isChosen(c) && changeOf(c) is { } other && change.Follows.Contains(other.Id));
            if (accompanied == 0)
            {
                choose(following, false);
            }
            else if (accompanied == 1 && isChosen(clicked))
            {
                choose(following, (change.Recommended || change.IsChoice) && !change.Advanced);
            }
        }
    }
}
