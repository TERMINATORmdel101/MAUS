namespace Maus.Core.Platform;

/// <summary>
/// Transmet les lignes d'un outil de Windows et garde tout ce qui suit son dernier pourcentage : c'est là qu'il donne son résultat. La
/// toute dernière ligne ne suffirait pas : DISM et SFC n'y donnent souvent que l'emplacement de leur journal.
/// </summary>
internal sealed class LastWords(Action<string> line)
{
    private readonly List<string> _words = [];

    /// <summary>Vide si l'outil n'a rien écrit à la fin.</summary>
    public string Text
    {
        get
        {
            lock (_words)
            {
                return string.Join(' ', _words);
            }
        }
    }

    /// <summary>Appelée par les deux sorties de l'outil, sur deux fils.</summary>
    public void Add(string text)
    {
        lock (_words)
        {
            if (SystemTool.Percent(text) is not null)
            {
                _words.Clear();
            }
            else
            {
                _words.Add(text);
            }
        }

        line(text);
    }
}
