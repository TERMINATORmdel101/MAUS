using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Maus.App.Views;

namespace Maus.App.Tests;

/// <summary>La réponse par défaut des messages de MAUS : Entrée et Échap ne doivent jamais accepter une action par surprise.</summary>
public sealed class QuestionWindowTests
{
    private static List<Button> Buttons(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
            .SelectMany(child => child is Button button ? [button] : Buttons(child))
            .ToList();

    private static List<string> Texts(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
            .SelectMany(child => child is TextBlock text ? [text.Text] : Texts(child))
            .ToList();

    [Fact]
    public void A_question_answers_no_to_enter_and_to_escape() => UiThread.Run(() =>
    {
        var buttons = Buttons(new QuestionWindow("Titre", ["Texte"], null, QuestionTone.Question, "Oui", "Non", yesIsDefault: false));

        var yes = buttons.Single(b => (string)b.Content == "Oui");
        var no = buttons.Single(b => (string)b.Content == "Non");
        Assert.False(yes.IsDefault);
        Assert.False(yes.IsCancel);
        Assert.True(no.IsDefault);
        Assert.True(no.IsCancel);
        return Task.CompletedTask;
    });

    [Fact]
    public void Yes_answers_enter_only_when_asked_and_escape_stays_no() => UiThread.Run(() =>
    {
        var buttons = Buttons(new QuestionWindow("Titre", ["Texte"], null, QuestionTone.Warning, "Oui", "Non", yesIsDefault: true));

        var yes = buttons.Single(b => (string)b.Content == "Oui");
        var no = buttons.Single(b => (string)b.Content == "Non");
        Assert.True(yes.IsDefault);
        Assert.False(yes.IsCancel);
        Assert.False(no.IsDefault);
        Assert.True(no.IsCancel);
        return Task.CompletedTask;
    });

    /// <summary>Devant une fenêtre « toujours au premier plan », la question y passe aussi ; sinon elle reste une fenêtre ordinaire.</summary>
    [Fact]
    public void A_question_stays_above_a_window_kept_in_front() => UiThread.Run(() =>
    {
        var ordinary = new Window();
        var front = new Window { Topmost = true };
        var counter = new FpsOverlayWindow();
        try
        {
            Assert.True(counter.Topmost);
            Assert.False(Controls.DialogLayer.MustStayAbove([]));
            Assert.False(Controls.DialogLayer.MustStayAbove([ordinary, counter]));
            Assert.True(Controls.DialogLayer.MustStayAbove([ordinary, front]));
        }
        finally
        {
            counter.Close();
        }

        // Rien n'est affiché ici : la question ne se met pas devant les autres logiciels.
        Assert.False(new QuestionWindow("Titre", ["Texte"], null, QuestionTone.Question, "Oui", "Non", yesIsDefault: false).Topmost);
        return Task.CompletedTask;
    });

    [Fact]
    public void No_question_is_asked_when_wpf_says_the_application_is_already_stopping()
    {
        Assert.False(QuestionWindow.Allowed(() => throw new InvalidOperationException()));
        Assert.True(QuestionWindow.Allowed(() => { }));
    }

    [Fact]
    public void Without_a_window_to_show_the_wait_goes_to_its_end() => UiThread.Run(() =>
    {
        var left = 2;

        Assert.True(QuestionWindow.WaitWhile("Titre", "Texte", "Ne pas attendre", () => --left > 0));

        Assert.Equal(0, left);
        return Task.CompletedTask;
    });

    /// <summary>Le texte d'une erreur se copie par son bouton ou par Ctrl + C, sans fermer la fenêtre ; Entrée et Échap gardent le bouton « OK ».</summary>
    [Fact]
    public void The_text_of_an_error_can_be_copied() => UiThread.Run(() =>
    {
        List<string> copied = [];
        var free = true;
        var window = new QuestionWindow("MAUS — erreur", ["Une erreur.", "Détails enregistrés dans :\nun fichier"], null, QuestionTone.Error, "OK", null, yesIsDefault: true)
        {
            Copy = text =>
            {
                copied.Add(text);
                return free;
            },
        };
        var buttons = Buttons(window);
        var copy = buttons.Single(b => (string)b.Content == "Copier le texte");
        var ok = buttons.Single(b => (string)b.Content == "OK");
        Assert.Equal((false, false), (copy.IsDefault, copy.IsCancel));
        Assert.Equal((true, true), (ok.IsDefault, ok.IsCancel));

        copy.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(["MAUS — erreur\n\nUne erreur.\n\nDétails enregistrés dans :\nun fichier"], copied.Select(t => t.ReplaceLineEndings("\n")));
        Assert.Contains(Texts(window), t => t.StartsWith("Copié", StringComparison.Ordinal));

        free = false;
        ApplicationCommands.Copy.Execute(null, window);
        Assert.Equal(2, copied.Count);
        Assert.Contains("Le presse-papiers est occupé : réessayez.", Texts(window));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_simple_message_has_one_button_for_enter_and_escape() => UiThread.Run(() =>
    {
        var button = Assert.Single(Buttons(new QuestionWindow("Titre", ["Texte"], null, QuestionTone.Information, "OK", null, yesIsDefault: true)));

        Assert.True(button.IsDefault);
        Assert.True(button.IsCancel);
        return Task.CompletedTask;
    });
}
