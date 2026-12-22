using Maus.Core.Fixes;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Rules;

public enum RuleExpectation
{
    /// <summary>La valeur doit être absente (cas typique : une stratégie posée par un script).</summary>
    Absent,

    /// <summary>La valeur doit valoir <see cref="RegistryRule.Value"/>.</summary>
    EqualTo,

    /// <summary>La valeur ne doit pas valoir <see cref="RegistryRule.Value"/> ; absente, elle est conforme.</summary>
    NotEqualTo,
}

/// <summary>Contrôle de registre déclaratif, chargé depuis un catalogue JSON versionné.</summary>
public sealed record RegistryRule
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public string? Category { get; init; }

    /// <summary>« HKLM » ou « HKCU ».</summary>
    public required string Hive { get; init; }

    public required string Path { get; init; }

    public required string Name { get; init; }

    public required RuleExpectation Expect { get; init; }

    public string? Value { get; init; }

    /// <summary>Pour <see cref="RuleExpectation.EqualTo"/> : une valeur absente vaut-elle le défaut attendu ?</summary>
    public bool AbsentIsOk { get; init; }

    public Severity Severity { get; init; } = Severity.Medium;

    public required string Explanation { get; init; }

    public string? Advice { get; init; }

    /// <summary>Texte affiché pour la valeur attendue.</summary>
    public required string ExpectedLabel { get; init; }

    /// <summary>
    /// Valeur lue, dite en clair : « 0 » et « 1 » seulement (par exemple « désactivés » et « activés »). Toute autre valeur s'affiche
    /// telle quelle, comme toute valeur d'une règle sans libellé.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Labels { get; init; }

    /// <summary>
    /// Affaire de goût : l'écart est une simple information, sa correction reste proposée mais décochée (<see cref="Finding.IsChoice"/>).
    /// </summary>
    public bool Taste { get; init; }

    /// <summary>Correction réversible proposée en cas d'écart (V0.2) ; <c>null</c> si la règle se contente de signaler.</summary>
    public RuleFix? Fix { get; init; }

    public RegistryHive ParsedHive => Hive.ToUpperInvariant() switch
    {
        "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
        "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
        _ => throw new FormatException(T("Ruche inconnue dans la règle {0} : {1}", Id, Hive)),
    };
}

/// <summary>
/// Correction déclarée dans le catalogue : écrire <see cref="RegistryRule.Value"/> en DWORD pour
/// <see cref="RuleExpectation.EqualTo"/>, supprimer la valeur pour <see cref="RuleExpectation.Absent"/> ou avec <see cref="Delete"/>.
/// </summary>
public sealed record RuleFix
{
    /// <summary>Libellé de l'action ; à défaut, le conseil de la règle.</summary>
    public string? Title { get; init; }

    /// <summary>Supprimer la valeur au lieu de l'écrire (retour au défaut de Windows).</summary>
    public bool Delete { get; init; }

    public ChangeEffect Effect { get; init; } = ChangeEffect.Immediate;

    public bool Advanced { get; init; }

    public bool Recommended { get; init; } = true;

    public string? Gain { get; init; }

    public string? Risk { get; init; }

    public string? Warning { get; init; }

    /// <summary>Autres valeurs de la même clé à supprimer en même temps (par exemple <c>ShellSmartScreenLevel</c>).</summary>
    public IReadOnlyList<string> AlsoDelete { get; init; } = [];

    /// <summary>Écritures à faire, ou liste vide si la règle ne permet pas d'en déduire.</summary>
    public IReadOnlyList<SettingWrite> ToWrites(RegistryRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return ToWrite(rule) is { } main
            ? [main, .. AlsoDelete.Select(name => new SettingWrite(SettingKey.Registry(rule.Hive, rule.Path, name), null))]
            : [];
    }

    private SettingWrite? ToWrite(RegistryRule rule)
    {
        var key = SettingKey.Registry(rule.Hive, rule.Path, rule.Name);
        if (Delete || rule.Expect == RuleExpectation.Absent)
        {
            return new SettingWrite(key, null);
        }

        return rule.Expect == RuleExpectation.EqualTo && rule.Value is { } text
            ? new SettingWrite(key, new SettingValue(RegistryValueKind.DWord, text.Trim()))
            : null;
    }
}
