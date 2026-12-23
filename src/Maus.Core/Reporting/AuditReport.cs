using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Rapport d'audit complet, sérialisable pour le rapport avant/après.</summary>
public sealed record AuditReport(
    DateTimeOffset CreatedAt,
    string MausVersion,
    WindowsInfo Windows,
    HardwareProfile Hardware,
    bool IsElevated,
    IReadOnlyList<ModuleResult> Modules)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Ce qu'il faut savoir avant de lire ces constats, en une phrase ; <c>null</c>, et absent des fichiers, sinon.</summary>
    public string? Notice { get; init; }

    /// <summary>Choix que ces constats suivent, pour comparer deux audits ; <c>null</c> s'ils ne sont pas connus. Jamais dans un fichier.</summary>
    internal Preferences.UserPreferences? Choices { get; init; }

    /// <summary>À dire en tête d'un document quand rien n'a été relu depuis les dernières écritures (audit de vérification en échec, ou jamais lancé).</summary>
    public static string NotReadAgainNote => T("L'état du PC après les dernières corrections ou annulations n'a pas pu être relu : l'audit de vérification a échoué ou n'a pas eu lieu. Le score et les constats de ce document sont ceux de l'audit d'avant. Relancez l'audit dans MAUS pour voir l'état actuel.");

    /// <param name="privacy">Masque chaque valeur de texte, jamais les noms de champs ni les états.</param>
    public string ToJson(PrivacyFilter privacy)
    {
        ArgumentNullException.ThrowIfNull(privacy);

        // Export demandé à la main, avec le filtre de cet export : rien à réutiliser d'une fois sur l'autre.
#pragma warning disable CA1869
        var options = new JsonSerializerOptions(JsonOptions);
#pragma warning restore CA1869
        options.Converters.Add(new MaskedText(privacy));
        return JsonSerializer.Serialize(ForExport(), options);
    }

    /// <summary>
    /// Ce qui ne doit rester qu'à l'écran ne sort jamais dans un fichier. Les listes de tâches et de pilotes gardées pour la
    /// comparaison entre deux audits non plus : personne ne les voit à l'écran, et un nom donné par l'utilisateur (« Imprimante de
    /// Marie ») échappe au masquage. Ce qui sert seulement à comparer une marque « voulu » n'y a pas sa place non plus, ni la
    /// valeur courte du résumé, déjà dans la valeur constatée, ni le nom complet d'un appareil, déjà dans le titre.
    /// </summary>
    private AuditReport ForExport() => this with
    {
        Modules = [.. Modules.Select(m => m with { Findings = [.. m.Findings.Select(f => f with { ScreenOnlyNote = null, Followed = null, FormerCurrent = null, ShortCurrent = null, State = null, MeasuredLabel = null })] })],
    };

    private sealed class MaskedText(PrivacyFilter privacy) : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(privacy.Mask(value));
    }

    /// <summary>Rapport d'après ce que le moteur a dit du PC (interface sans accès direct au système).</summary>
    public static AuditReport Create(Engine.Broker.EngineSnapshot snapshot, IReadOnlyList<ModuleResult> modules)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new(snapshot.Now, AppVersion.Display, snapshot.Windows, snapshot.Hardware, snapshot.IsElevated, modules) { Choices = snapshot.Preferences };
    }

    public static AuditReport Create(AuditContext context, IReadOnlyList<ModuleResult> modules)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new(
        context.Now,
        AppVersion.Display,
        context.Windows,
        context.Hardware,
        context.IsElevated,
        modules) { Choices = context.Preferences };
    }
}
