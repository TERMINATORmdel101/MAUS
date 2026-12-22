using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Maus.App.Appearance;
using Maus.App.ViewModels;

namespace Maus.App.Tests;

/// <summary>La raison d'un bouton gris est la vraie, et reste lisible quand les messages d'aide sont coupés.</summary>
public sealed class WhyDisabledTests
{
    private const string Running = "Cette action est déjà en cours.";

    private sealed class Condition : ObservableObject
    {
        private bool _value = true;

        public bool IsFull
        {
            get => _value;
            set => SetProperty(ref _value, value);
        }

        public bool CanRevert
        {
            get => _value;
            set => SetProperty(ref _value, value);
        }
    }

    private static Button Watched(Condition condition, string path, AsyncCommand command)
    {
        var button = new Button { Command = command, ToolTip = "Message d'aide" };
        button.SetBinding(UIElement.IsEnabledProperty, new Binding(path) { Source = condition, Mode = BindingMode.OneWay });
        WhyDisabled.SetExplain(button, true);
        button.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        return button;
    }

    [Fact]
    public void A_button_greyed_by_its_own_action_says_so_even_when_its_condition_is_met() => UiThread.Run(async () =>
    {
        var finish = new TaskCompletionSource();
        var command = new AsyncCommand(() => finish.Task);
        var button = Watched(new Condition(), nameof(Condition.IsFull), command);

        command.Execute(null);
        Assert.False(button.IsEnabled);
        Assert.Equal(Running, button.ToolTip);

        finish.SetResult();
        await Task.Delay(50);
        Assert.True(button.IsEnabled);
        Assert.Equal("Message d'aide", button.ToolTip);
    });

    [Fact]
    public void A_button_that_stays_grey_after_its_action_gives_the_other_reason() => UiThread.Run(async () =>
    {
        var condition = new Condition();
        var finish = new TaskCompletionSource();
        var command = new AsyncCommand(() => finish.Task);
        var button = Watched(condition, nameof(Condition.CanRevert), command);

        command.Execute(null);
        condition.CanRevert = false;
        Assert.Equal(Running, button.ToolTip);

        finish.SetResult();
        await Task.Delay(50);
        Assert.False(button.IsEnabled);
        Assert.Equal(WhyDisabled.Reason(nameof(Condition.CanRevert)), button.ToolTip);
    });

    [Fact]
    public void The_reason_of_a_grey_button_stays_when_help_messages_are_off() => UiThread.Run(() =>
    {
        var help = Motion.HelpTips;
        try
        {
            var condition = new Condition();
            var button = Watched(condition, nameof(Condition.IsFull), new AsyncCommand(() => { }));
            var plain = new Button { ToolTip = "Message d'aide", IsEnabled = false };

            Motion.HelpTips = false;
            Assert.True(Motion.IsHelpHidden(button));
            Assert.True(Motion.IsHelpHidden(plain));

            condition.IsFull = false;
            Assert.False(button.IsEnabled);
            Assert.False(Motion.IsHelpHidden(button));

            Motion.HelpTips = true;
            Assert.False(Motion.IsHelpHidden(plain));
        }
        finally
        {
            Motion.HelpTips = help;
        }

        return Task.CompletedTask;
    });
}
