using Maus.Core.Fixes;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Platform;

/// <summary>
/// Le vrai écrivain du registre, sur une clé jetable sous HKCU : chaque type de valeur est écrit comme le fait
/// <c>SettingsAccessor</c>, relu, et comparé en valeur et en type. La clé est supprimée à la fin, même si un essai tombe.
/// </summary>
public class WindowsRegistryWriterTests
{
    private const string Base = @"Software\MAUS-essais-";

    [Fact]
    public void Every_value_kind_is_written_and_read_back_with_its_type_and_value()
    {
        var path = Base + Guid.NewGuid().ToString("N");
        var values = new (string Name, SettingValue Value)[]
        {
            ("dword", SettingValue.Dword(1)),
            ("dword-negatif", SettingValue.Dword(-1)),
            ("qword", new SettingValue(RegistryValueKind.QWord, "4294967296")),
            ("texte", SettingValue.Text("Bonjour é ü")),
            ("texte-vide", SettingValue.Text(string.Empty)),
            ("texte-extensible", new SettingValue(RegistryValueKind.ExpandString, "%SystemRoot%\\essai")),
            ("liste", new SettingValue(RegistryValueKind.MultiString, "premier\0second")),
            ("liste-vide", new SettingValue(RegistryValueKind.MultiString, string.Empty)),
            ("binaire", SettingValue.Binary([1, 2, 255])),
            ("sans-type", new SettingValue(RegistryValueKind.None, "0A0B")),
        };

        try
        {
            var writer = new WindowsRegistryWriter();
            var reader = new WindowsRegistryReader();

            foreach (var (name, value) in values)
            {
                writer.SetValue(RegistryHive.CurrentUser, path, name, value.ToRegistryObject(), value.Kind);
            }

            foreach (var (name, value) in values)
            {
                var raw = reader.GetValue(RegistryHive.CurrentUser, path, name);
                var kind = reader.GetValueKind(RegistryHive.CurrentUser, path, name);
                var read = SettingValue.FromRegistry(raw, kind);

                Assert.NotNull(read);
                Assert.True(value.Kind == read.Kind, $"{name} : type {read.Kind} au lieu de {value.Kind}");
                Assert.True(value.Data == read.Data, $"{name} : « {read.Data} » au lieu de « {value.Data} »");
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void A_value_rewritten_with_another_type_reads_back_with_the_new_type()
    {
        var path = Base + Guid.NewGuid().ToString("N");

        try
        {
            var writer = new WindowsRegistryWriter();
            var reader = new WindowsRegistryReader();

            writer.SetValue(RegistryHive.CurrentUser, path, "changee", 7, RegistryValueKind.DWord);
            writer.SetValue(RegistryHive.CurrentUser, path, "changee", "sept", RegistryValueKind.String);

            Assert.Equal(RegistryValueKind.String, reader.GetValueKind(RegistryHive.CurrentUser, path, "changee"));
            Assert.Equal("sept", reader.GetValue(RegistryHive.CurrentUser, path, "changee"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }
}
