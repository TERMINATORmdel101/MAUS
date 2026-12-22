using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Maus.App.Appearance;

namespace Maus.App.Tests;

/// <summary>
/// Une carte plus bas que l'écran attend le défilement, transparente : elle doit toujours revenir, sinon un constat resterait un blanc
/// dans la page. WPF n'avance une animation qu'en dessinant une fenêtre : ces essais comptent les cartes en attente
/// (<see cref="Motion.Held"/>) et ne lisent jamais leur opacité du moment.
/// </summary>
public sealed class MotionTests
{
    private const string StillHeld = "Motion.Hover.cs : des cartes restent transparentes ; OnScrolled doit les rendre toutes.";

    [Fact]
    public void Every_card_waiting_below_the_page_comes_back_when_the_page_scrolls() => WithCards(async (scroll, cards) =>
    {
        Assert.All(cards, card => Assert.Equal(1.0, (double)card.GetAnimationBaseValue(UIElement.OpacityProperty)));

        scroll.ScrollToEnd();
        await Dispatcher.Yield(DispatcherPriority.Background);

        Assert.True(Motion.Held(scroll) == 0, StillHeld);
        Assert.All(cards, card => Assert.Equal(1.0, (double)card.GetAnimationBaseValue(UIElement.OpacityProperty)));
    });

    [Fact]
    public void Every_card_waiting_comes_back_when_the_page_grows_without_scrolling() => WithCards(async (scroll, _) =>
    {
        scroll.Height = 5000;
        await Dispatcher.Yield(DispatcherPriority.Background);

        Assert.True(Motion.Held(scroll) == 0, StillHeld);
    });

    /// <summary>Animations coupées en route : le premier défilement rend toutes les cartes, même celles qu'il n'atteint pas, et sans animation.</summary>
    [Fact]
    public void Every_card_waiting_comes_back_at_once_when_the_animations_are_turned_off() => WithCards(async (scroll, cards) =>
    {
        var waiting = cards.TakeLast(Motion.Held(scroll)).ToList();
        Assert.All(waiting, card => Assert.True(card.HasAnimatedProperties));

        Motion.IsEnabled = false;
        scroll.ScrollToVerticalOffset(10);
        await Dispatcher.Yield(DispatcherPriority.Background);

        Assert.True(Motion.Held(scroll) == 0, StillHeld);
        Assert.All(waiting, card => Assert.False(card.HasAnimatedProperties));
    });

    [Theory]
    [InlineData("—", "0")]
    [InlineData("12 images", "12 points")]
    [InlineData("0", "—")]
    public void A_number_that_does_not_change_still_writes_its_text(string before, string after) => UiThread.Run(() =>
    {
        var enabled = Motion.IsEnabled;
        try
        {
            Motion.IsEnabled = true;
            var block = new TextBlock();
            Motion.SetRollingText(block, before);
            Motion.FinishRolling(block);
            Assert.Equal(before, block.Text);

            Motion.SetRollingText(block, after);
            Motion.FinishRolling(block);
            Assert.Equal(after, block.Text);
        }
        finally
        {
            Motion.IsEnabled = enabled;
        }

        return Task.CompletedTask;
    });

    /// <summary>Une page haute de 300 points et vingt cartes de 100, chargée sans rien montrer : le bas de la liste attend le défilement.</summary>
    private static void WithCards(Func<ScrollViewer, IReadOnlyList<Border>, Task> test) => UiThread.Run(async () =>
    {
        var enabled = Motion.IsEnabled;
        try
        {
            Motion.IsEnabled = true;
            var list = new ItemsControl();
            var cards = Enumerable.Range(0, 20).Select(_ => new Border { Height = 100 }).ToList();
            foreach (var card in cards)
            {
                Motion.SetEnterOnLoad(card, true);
                list.Items.Add(card);
            }

            var scroll = new ScrollViewer { Width = 300, Height = 300, Content = list };

            // « -3 » : fenêtre qui ne reçoit que des messages (HWND_MESSAGE, winuser.h), jamais affichée.
            using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = scroll };
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.True(Motion.Held(scroll) > 0, "Aucune carte n'attend le défilement : cet essai ne prouve plus rien. Voir OnItemLoaded (Motion.cs).");

            await test(scroll, cards);
        }
        finally
        {
            Motion.IsEnabled = enabled;
        }
    });
}
