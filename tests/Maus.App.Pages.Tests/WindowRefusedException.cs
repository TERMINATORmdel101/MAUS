namespace Maus.App.Pages.Tests;

/// <summary>
/// Une fenêtre de MAUS voulait s'afficher pendant les tests. Dérivée directement d'<see cref="Exception"/> : <c>QuestionWindow</c>
/// remplace une question impossible à afficher (<see cref="InvalidOperationException"/>) par un message de Windows.
/// </summary>
internal sealed class WindowRefusedException(string window) : Exception($"Une fenêtre de MAUS voulait s'afficher : {window}.");
