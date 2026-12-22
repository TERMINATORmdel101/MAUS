using System.Windows.Input;

namespace Maus.App.Tests;

/// <summary>Ctrl avec « + » ou « - » règle la taille de l'affichage, sans jamais prendre la touche 6 d'un clavier français.</summary>
public sealed class ZoomKeysTests
{
    [Theory]
    [InlineData(Key.OemPlus, ModifierKeys.Control, 0.05)]
    [InlineData(Key.Add, ModifierKeys.Control, 0.05)]
    [InlineData(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift, 0.05)]
    [InlineData(Key.Add, ModifierKeys.Control | ModifierKeys.Shift, 0.05)]
    [InlineData(Key.OemMinus, ModifierKeys.Control, -0.05)]
    [InlineData(Key.Subtract, ModifierKeys.Control, -0.05)]
    [InlineData(Key.OemMinus, ModifierKeys.Control | ModifierKeys.Shift, -0.05)]
    [InlineData(Key.Subtract, ModifierKeys.Control | ModifierKeys.Shift, -0.05)]
    public void Ctrl_with_plus_or_minus_changes_the_size_by_one_step(Key key, ModifierKeys modifiers, double expected)
    {
        Assert.Equal(expected, ZoomKeys.StepFor(key, modifiers));
    }

    [Theory]
    [InlineData(Key.D6, ModifierKeys.Control)]
    [InlineData(Key.D6, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData(Key.NumPad6, ModifierKeys.Control)]
    [InlineData(Key.D0, ModifierKeys.Control)]
    [InlineData(Key.OemPlus, ModifierKeys.None)]
    [InlineData(Key.Add, ModifierKeys.None)]
    [InlineData(Key.OemMinus, ModifierKeys.None)]
    [InlineData(Key.Subtract, ModifierKeys.Shift)]
    [InlineData(Key.OemPlus, ModifierKeys.Alt)]
    [InlineData(Key.OemMinus, ModifierKeys.Control | ModifierKeys.Alt)]
    [InlineData(Key.Add, ModifierKeys.Windows | ModifierKeys.Control)]
    public void Any_other_key_leaves_the_size_alone(Key key, ModifierKeys modifiers)
    {
        // Ctrl + 6 ouvre le Benchmark : sur un clavier français, c'est le « - » de la rangée du haut.
        Assert.Equal(0, ZoomKeys.StepFor(key, modifiers));
    }

    [Fact]
    public void A_step_is_the_one_of_the_mouse_wheel()
    {
        Assert.Equal(0.05, ZoomKeys.Step);
    }
}
