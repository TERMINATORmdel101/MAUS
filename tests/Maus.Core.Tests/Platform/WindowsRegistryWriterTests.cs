using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Tests.Published;
using Microsoft.Win32;

namespace Maus.Core.Tests.Platform;

/// <summary>
/// La seule classe de MAUS qui écrit et supprime dans le registre. Elle travaille ici pour de vrai, dans une clé jetable sous HKCU\Software,
/// supprimée à la fin même si l'essai tombe. Chaque essai passe aussi sur <see cref="FakeRegistry"/> : toutes les corrections sont essayées
/// avec ce faux registre, il doit donc se conduire comme le vrai. Un refus de Windows n'est pas essayé ici : il faudrait retirer des droits
/// sur la clé, et elle pourrait ne plus s'effacer.
/// </summary>
public class WindowsRegistryWriterTests
{
    private const RegistryHive Hive = RegistryHive.CurrentUser;

    /// <summary>Une valeur de chaque type, telle que Windows ou un autre programme a pu la laisser.</summary>
    private static readonly (string Name, object Raw, RegistryValueKind Kind)[] Originals =
    [
        ("dword", 1, RegistryValueKind.DWord),
        ("dword-negatif", -1, RegistryValueKind.DWord),
        ("qword", 4294967296, RegistryValueKind.QWord),
        ("texte", "Bonjour é ü", RegistryValueKind.String),
        ("texte-vide", string.Empty, RegistryValueKind.String),
        ("texte-extensible", @"%SystemRoot%\essai", RegistryValueKind.ExpandString),
        ("liste", new[] { "un;deux", "trois|quatre" }, RegistryValueKind.MultiString),
        ("liste-vide", Array.Empty<string>(), RegistryValueKind.MultiString),
        ("binaire", new byte[] { 1, 2, 255 }, RegistryValueKind.Binary),
        ("sans-type", new byte[] { 10, 11 }, RegistryValueKind.None),
    ];

    /// <summary>Le trajet d'une correction puis de son annulation : la valeur est notée, remplacée (type compris), remise, relue.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_value_of_any_kind_comes_back_as_it_was_after_a_fix_and_its_undo(bool real) => On(real, (reader, writer, path) =>
    {
        foreach (var (name, raw, kind) in Originals)
        {
            writer.SetValue(Hive, path, name, raw, kind);
            var before = SettingValue.FromRegistry(reader.GetValue(Hive, path, name), reader.GetValueKind(Hive, path, name));
            Assert.NotNull(before);

            writer.SetValue(Hive, path, name, 7, RegistryValueKind.DWord);
            Assert.Equal(Shown(name, 7, RegistryValueKind.DWord), Read(reader, path, name));

            writer.SetValue(Hive, path, name, before.ToRegistryObject(), before.Kind);
            Assert.Equal(Shown(name, raw, kind), Read(reader, path, name));
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_write_creates_the_missing_keys_and_a_removal_takes_only_its_value(bool real) => On(real, (reader, writer, path) =>
    {
        var key = path + @"\parent\enfant";

        writer.DeleteValue(Hive, key, "retiree"); // ni clé ni valeur : sans effet, rien n'est créé
        Assert.False(reader.KeyExists(Hive, path));

        writer.SetValue(Hive, key, "gardee", 1, RegistryValueKind.DWord);
        Assert.Equal(["parent"], reader.GetSubKeyNames(Hive, path));
        Assert.Equal(["enfant"], reader.GetSubKeyNames(Hive, path + @"\parent"));

        writer.DeleteValue(Hive, key, "retiree"); // la clé est là, pas la valeur : sans effet
        writer.SetValue(Hive, key, "retiree", 2, RegistryValueKind.DWord);
        writer.DeleteValue(Hive, key, "retiree");
        Assert.Equal(["gardee"], reader.GetValueNames(Hive, key));
        Assert.Equal(Shown("gardee", 1, RegistryValueKind.DWord), Read(reader, key, "gardee"));
    });

    /// <summary>Retirer une clé efface tout ce qu'elle contient : l'annulation ne le fait que si elle est vide.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_an_empty_key_is_removed(bool real) => On(real, (reader, writer, path) =>
    {
        var (parent, child) = (path + @"\parent", path + @"\parent\enfant");

        writer.DeleteKeyIfEmpty(Hive, child); // absente : sans effet, rien n'est créé
        Assert.False(reader.KeyExists(Hive, path));

        writer.SetValue(Hive, parent, "valeur", 1, RegistryValueKind.DWord);
        writer.SetValue(Hive, child, "valeur", 2, RegistryValueKind.DWord);
        writer.DeleteKeyIfEmpty(Hive, child); // il lui reste une valeur
        writer.DeleteValue(Hive, parent, "valeur");
        writer.DeleteKeyIfEmpty(Hive, parent); // il lui reste une sous-clé
        Assert.Equal(Shown("valeur", 2, RegistryValueKind.DWord), Read(reader, child, "valeur"));

        writer.DeleteValue(Hive, child, "valeur");
        writer.DeleteKeyIfEmpty(Hive, child);
        Assert.False(reader.KeyExists(Hive, child));
        Assert.True(reader.KeyExists(Hive, parent)); // vide aussi, mais personne n'a demandé de la retirer

        writer.DeleteKeyIfEmpty(Hive, parent);
        Assert.False(reader.KeyExists(Hive, parent));

        // Seul écart connu entre les deux : une clé créée au passage, sans valeur à elle, reste dans le vrai registre
        // (docs/store-security-design.md, § 3.1 : « its now-empty parents are left in place »). Le faux l'oublie.
        Assert.Equal(real, reader.KeyExists(Hive, path));
    });

    /// <summary>
    /// HKCU\Software est la même clé pour les programmes 32 et 64 bits : les essais ci-dessus ne verraient pas une écriture faite du
    /// mauvais côté, qui irait dans WOW6432Node sous HKLM\SOFTWARE. Ce point se lit donc dans le code.
    /// </summary>
    [Fact]
    public void The_writer_only_opens_the_64_bit_registry()
    {
        var code = File.ReadAllText(Path.Combine(PublishedList.SourceFolder(), "Maus.Core", "Platform", "IRegistryWriter.cs"));
        var openings = code.Split("OpenBaseKey(").Skip(1).ToList();

        Assert.NotEmpty(openings);
        Assert.All(openings, o => Assert.StartsWith("hive, RegistryView.Registry64)", o, StringComparison.Ordinal));
    }

    /// <summary>Le même essai sur le vrai registre, dans sa clé jetable, ou sur le faux.</summary>
    private static void On(bool real, Action<IRegistryReader, IRegistryWriter, string> test)
    {
        // Un nom neuf à chaque fois : tools/verifier.ps1 joue cette série deux fois en même temps.
        var path = @"Software\MAUS-essais-" + Guid.NewGuid().ToString("N");
        if (!real)
        {
            var fake = new FakeRegistry();
            test(fake, fake, path);
            return;
        }

        try
        {
            test(new WindowsRegistryReader(), new WindowsRegistryWriter(), path);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }

        Assert.False(new WindowsRegistryReader().KeyExists(Hive, path), $"La clé d'essai est restée : HKCU\\{path}");
    }

    private static string[] Read(IRegistryReader reader, string path, string name) =>
        Shown(name, reader.GetValue(Hive, path, name), reader.GetValueKind(Hive, path, name));

    /// <summary>Nom, type et contenu : un échec dit quelle valeur a changé, et en quoi.</summary>
    private static string[] Shown(string name, object? raw, RegistryValueKind? kind) =>
        [name, $"{kind}", .. raw switch { string[] list => list, byte[] bytes => [Convert.ToHexString(bytes)], _ => new[] { $"{raw}" } }];
}
