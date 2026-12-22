namespace Maus.App.ViewModels.Workshop;

/// <summary>Une durée ou une taille proposée pour un test (libellé traduit, valeur).</summary>
public sealed record TestOption<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

/// <summary>Pastille d'un cœur dans le bilan du test cœur par cœur. Fond, contour et texte viennent de sa teinte ; le verdict reste écrit dans le texte.</summary>
public sealed record CoreChipViewModel(string Text, Appearance.Tone Tone)
{
    public override string ToString() => Text;
}
