using System.Globalization;

namespace Maus.Core.Platform;

/// <summary>Une date CIM : l'heure du PC, et le jour universel pour les dates qui n'ont pas d'heure (<see cref="CimRow.GetDay"/>).</summary>
public sealed record CimDateTime(DateTime Local, DateTime UtcDay)
{
    /// <summary>
    /// Lit une date au format CIM de Microsoft (« CIM_DATETIME », Microsoft Learn) : aaaammjjHHMMSS.mmmmmm, puis le décalage par
    /// rapport à l'heure universelle, en minutes, avec son signe. <c>null</c> si elle est écrite autrement (parties remplacées par « * »).
    /// </summary>
    public static CimDateTime? Parse(string? text, TimeZoneInfo zone)
    {
        if (text is not { Length: 25 } || text[21] is not ('+' or '-')
            || !DateTime.TryParseExact(text[..21], "yyyyMMddHHmmss.ffffff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            || !int.TryParse(text[21..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var minutes)
            || time.Year is < 2 or > 9998)
        {
            return null;
        }

        var utc = DateTime.SpecifyKind(time.AddMinutes(-minutes), DateTimeKind.Utc);
        return new CimDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone), DateTime.SpecifyKind(utc.Date, DateTimeKind.Unspecified));
    }

    /// <summary>
    /// Jour que MAUS écrivait jusqu'à la 0.8.8.1 pour une date sans heure : minuit, heure universelle, converti en heure locale, avec
    /// le décalage de cette date (heure d'été ou d'hiver), pas celui du jour de l'audit. Il ne sert qu'à reconnaître une marque « voulu » posée alors (<see cref="Finding.FormerCurrent"/>).
    /// </summary>
    public static DateTime FormerDay(DateTime day, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(day.Date, DateTimeKind.Utc), zone).Date;
}

/// <summary>Une instance CIM/WMI sous forme de propriétés nommées (insensibles à la casse).</summary>
public sealed class CimRow
{
    private readonly Dictionary<string, object?> _values;

    public CimRow(IEnumerable<KeyValuePair<string, object?>> values)
    {
        _values = new Dictionary<string, object?>(values, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<string> Names => _values.Keys;

    public object? this[string name] => _values.GetValueOrDefault(name);

    public string? GetString(string name) => this[name] switch
    {
        null => null,
        string s => s,
        var other => Convert.ToString(other, CultureInfo.InvariantCulture),
    };

    /// <summary>Entier quel que soit le type CIM d'origine (uint8 à uint64, sint*, chaîne numérique).</summary>
    public long? GetInt64(string name) => ToInt64(this[name]);

    public bool? GetBool(string name) => this[name] switch
    {
        bool b => b,
        null => null,
        var other => ToInt64(other) is { } n ? n != 0 : null,
    };

    public DateTime? GetDateTime(string name) => this[name] switch
    {
        DateTime time => time,
        CimDateTime time => time.Local,
        _ => null,
    };

    /// <summary>
    /// Jour d'une date sans heure (sortie du BIOS, date d'un pilote) : Windows la donne à minuit, heure universelle. Le jour est
    /// gardé tel quel ; converti en heure locale, il serait la veille à l'ouest de Greenwich.
    /// </summary>
    public DateTime? GetDay(string name) => this[name] switch
    {
        DateTime time => time.Date,
        CimDateTime time => time.UtcDay,
        _ => null,
    };

    /// <summary>Tableau d'entiers (par exemple <c>ChassisTypes</c> ou <c>SecurityServicesRunning</c>), vide si absent.</summary>
    public IReadOnlyList<long> GetInt64Array(string name) => this[name] switch
    {
        Array array => array.Cast<object?>().Select(ToInt64).OfType<long>().ToArray(),
        null => [],
        var single => ToInt64(single) is { } n ? [n] : [],
    };

    public IReadOnlyList<string> GetStringArray(string name) => this[name] switch
    {
        string[] strings => strings,
        Array array => array.Cast<object?>().Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)).OfType<string>().ToArray(),
        string single => [single],
        _ => [],
    };

    /// <summary>Tableau d'objets CIM imbriqués, vide si absent.</summary>
    public IReadOnlyList<CimRow> GetRows(string name) => this[name] as CimRow[] ?? [];

    /// <summary>Objet imbriqué (par exemple « Settings » d'une tâche planifiée), ou null.</summary>
    public CimRow? GetRow(string name) => this[name] as CimRow;

    private static long? ToInt64(object? value) => value switch
    {
        null => null,
        long l => l,
        int i => i,
        uint u => u,
        ulong ul => ul <= long.MaxValue ? (long)ul : null,
        short s => s,
        ushort us => us,
        byte b => b,
        sbyte sb => sb,
        string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };
}
