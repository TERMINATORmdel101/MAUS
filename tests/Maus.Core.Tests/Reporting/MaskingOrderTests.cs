using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class MaskingOrderTests
{
    private static readonly PrivacyFilter Filter = new("alex", "PC-1", @"C:\Users\alex");

    [Theory]
    [InlineData(@"C:\Users\alex\Docs", @"%USERPROFILE%\Docs")]
    [InlineData(@"C:\Users\alexandra\Docs", @"%SystemDrive%\Users\[compte]\Docs")]
    [InlineData(@"D:/Users/Marie/Docs", @"%SystemDrive%\Users\[compte]/Docs")]
    public void Every_account_folder_is_masked(string text, string expected) =>
        Assert.Equal(expected, Filter.Mask(text));

    [Theory]
    [InlineData("camille", null, null, "camille@corp.example écrit", "[e-mail] écrit")]
    [InlineData("camille", null, null, "camille2024.docx", "[utilisateur]2024.docx")]
    [InlineData("camille", null, null, "camillePC", "[utilisateur]PC")]
    [InlineData("alex", null, null, "alex2024.docx", "[utilisateur]2024.docx")]
    [InlineData(null, "DESKTOP-4KQ7ZPL", null, "DESKTOP-4KQ7ZPLX", "[nom-du-pc]X")]
    [InlineData("camille", null, "CORP", @"CORP\camille", @"[domaine]\[utilisateur]")]
    [InlineData("camille", null, "CORP", "domaine CORP", "domaine [domaine]")]
    [InlineData("camille", null, null, @"AzureAD\camille", @"[domaine]\[utilisateur]")]
    [InlineData("camille", null, null, @"D:\Jeux\camille\saves", @"D:\Jeux\[utilisateur]\saves")]
    [InlineData("Jo", null, null, @"D:\Jeux\Jo\saves", @"D:\Jeux\[utilisateur]\saves")]
    [InlineData("Jo", null, null, @"CORP\Jo", @"[domaine]\[utilisateur]")]
    [InlineData("Jo", null, null, @"D:\Jeux\Jours\saves", @"D:\Jeux\Jours\saves")]
    [InlineData("Jo", null, null, "Joie de Jo", "Joie de Jo")]
    [InlineData(null, null, null, "OneDrive Update Task-S-1-5-21-111-222-333-1001", "OneDrive Update Task-[SID]")]
    [InlineData(null, null, null, "GoogleUpdateTaskUserS-1-5-21-111-222-333-1001Core", "GoogleUpdateTaskUser[SID]Core")]
    [InlineData(null, null, null, "compte S-1-12-1-111-222-333-444", "compte [SID]")]
    [InlineData(null, null, null, "service S-1-5-18", "service S-1-5-18")]
    [InlineData(null, null, null, "M12.task-maj-s-1-5-21-111-222-333-1001", "M12.task-maj-[SID]")]
    [InlineData("Camille Durand", null, null, "Démarrage de Camille Durand (M12.camille-durand)", "Démarrage de [utilisateur] (M12.[utilisateur])")]
    [InlineData("Hélène", null, null, "Hélène (M12.run-h-l-ne-2, M11.h--l-ne)", "[utilisateur] (M12.run-[utilisateur]-2, M11.[utilisateur])")]
    [InlineData("Hélène", null, null, "M12.oh-l-ne, M12.h-l-net", "M12.oh-l-ne, M12.h-l-net")]
    [InlineData("camille.durand", null, null, "M12.camille-durand", "M12.[utilisateur]")]
    [InlineData("Zoé", null, null, "Zoé (M12.zo)", "[utilisateur] (M12.zo)")]
    [InlineData("Ümit", null, null, "Audit mit Rechten von Ümit (M12.run-mit)", "Audit mit Rechten von [utilisateur] (M12.run-[utilisateur])")]
    [InlineData("Éder", null, null, "der Dienst, M18.ethernet.der", "der Dienst, M18.ethernet.[utilisateur]")]
    [InlineData("Анна2024", null, null, "Анна2024, 12/05/2024 (M12.run-2024)", "[utilisateur], 12/05/2024 (M12.run-[utilisateur])")]
    [InlineData("Camille Durand", "PC-SALON", null, "M12.run-pc-salon-camille-durand", "M12.run-[nom-du-pc]-[utilisateur]")]
    public void What_identifies_the_person_is_masked_in_every_form(string? user, string? machine, string? domain, string text, string expected) =>
        Assert.Equal(expected, new PrivacyFilter(user, machine, null, domain).Mask(text));

    /// <summary>Un compte qui porte un mot courant : les phrases de MAUS et les noms des pièces restent entiers, son dossier reste masqué.</summary>
    [Theory]
    [InlineData("Gaming", "MSI X570 GAMING PLUS, jeux (gaming)", "MSI X570 GAMING PLUS, jeux (gaming)")]
    [InlineData("Utilisateur", "Chaque utilisateur/administrateur choisit.", "Chaque utilisateur/administrateur choisit.")]
    [InlineData("utilisateur", "Les utilisateurs du PC", "Les utilisateurs du PC")]
    [InlineData("PC", @"PC fixe, D:\PC\jeux", @"PC fixe, D:\PC\jeux")]
    [InlineData("Utilisateur", @"C:\Users\Utilisateur\Docs", @"%SystemDrive%\Users\[compte]\Docs")]
    [InlineData("Utilisateur", @"\\serveur\Users\utilisateur\Docs", @"\\serveur\Users\[utilisateur]\Docs")]
    [InlineData("Admin", "/Users/admin/Docs", "/Users/[utilisateur]/Docs")]
    [InlineData("Admin", @"ATELIER\Admin", @"[domaine]\[utilisateur]")]
    [InlineData("User", "user@corp.example", "[e-mail]")]
    public void A_common_word_used_as_an_account_name_is_masked_in_its_folder_only(string user, string text, string expected) =>
        Assert.Equal(expected, new PrivacyFilter(user, null, null).Mask(text));

    [Fact]
    public void The_profile_of_an_account_with_a_common_name_is_masked() =>
        Assert.Equal(@"%USERPROFILE%\Docs", new PrivacyFilter("Utilisateur", "PC-1", @"C:\Users\Utilisateur").Mask(@"C:\Users\Utilisateur\Docs"));

    /// <summary>Ces dossiers de Windows ne sont à personne ; un nom qui commence comme eux est un compte.</summary>
    [Theory]
    [InlineData(@"C:\Users\Public\Documents", @"C:\Users\Public\Documents")]
    [InlineData(@"C:\Users\public", @"C:\Users\public")]
    [InlineData(@"""C:\Users\Default""", @"""C:\Users\Default""")]
    [InlineData(@"C:/Users/All Users/x", @"C:/Users/All Users/x")]
    [InlineData(@"C:\Users\Public ; D:\Jeux", @"C:\Users\Public ; D:\Jeux")]
    [InlineData(@"C:\Users\Public, D:\Jeux", @"C:\Users\Public, D:\Jeux")]
    [InlineData(@"(C:\Users\Public)", @"(C:\Users\Public)")]
    [InlineData("C:\\Users\\Public\nD:\\Jeux", "C:\\Users\\Public\nD:\\Jeux")]
    [InlineData("C:\\Users\\Bob\nAttendu : rien", "%SystemDrive%\\Users\\[compte]\nAttendu : rien")]
    [InlineData("C:\\Users\\Bob\nC:\\Users\\Alice", "%SystemDrive%\\Users\\[compte]\n%SystemDrive%\\Users\\[compte]")]
    [InlineData("C:\\Users\\Bob Durand\r\nD:\\Users\\Alice", "%SystemDrive%\\Users\\[compte]\r\n%SystemDrive%\\Users\\[compte]")]
    [InlineData(@"C:\Users\Public Durand ; D:\Jeux", @"%SystemDrive%\Users\[compte]; D:\Jeux")]
    [InlineData(@"C:\Users\Publicis\x", @"%SystemDrive%\Users\[compte]\x")]
    [InlineData(@"C:\Users\Public Durand\x", @"%SystemDrive%\Users\[compte]\x")]
    [InlineData(@"C:\Users\Default.PC\x", @"%SystemDrive%\Users\[compte]\x")]
    public void The_shared_folders_of_windows_belong_to_nobody(string text, string expected) =>
        Assert.Equal(expected, Filter.Mask(text));

    [Fact]
    public void A_local_account_does_not_mask_its_machine_name_as_a_domain()
    {
        var filter = new PrivacyFilter("camille", "PC-BUREAU", null, "PC-BUREAU");

        Assert.Equal("[nom-du-pc]", filter.Mask("PC-BUREAU"));
        Assert.DoesNotContain(Maus.Core.Localization.Texts.T("domaine Windows"), filter.Removed);
    }

    [Fact]
    public void The_note_says_what_is_not_recognised()
    {
        var note = HelpSummary.AnonymizationNote(new PrivacyFilter(null, null, null));

        Assert.Contains(Maus.Core.Localization.Texts.T("MAUS ne repère ni un nom complet, ni un nom donné à un appareil ou à un partage réseau, ni une adresse IP, et ne les masque donc pas : relisez le texte avant de le partager."), note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_field_of_the_json_export_is_masked_value_by_value()
    {
        const string value = @"C:\Users\camille.dupont\Downloads";
        var masked = new PrivacyFilter("alex", null, @"C:\Users\alex").Mask(value);

        Assert.DoesNotContain("dupont", masked, StringComparison.Ordinal);
    }
}
