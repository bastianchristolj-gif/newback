using System;
using System.Collections.Generic;

namespace LightStart;

/// <summary>
/// Répartit la largeur de la barre. La zone système (réseau, son, heure) reste toujours entière ; quand la place
/// manque, les widgets disparaissent en commençant par le dernier, puis les applis défilent.
/// </summary>
internal static class BarLayout
{
    /// <param name="Apps">Largeur donnée aux applis (bouton Démarrer compris).</param>
    /// <param name="Widgets">Nombre de widgets qui tiennent.</param>
    /// <param name="Centered">Les applis sont-elles exactement au milieu ?</param>
    public readonly record struct Fit(double Apps, int Widgets, bool Centered);

    public static Fit Compute(double total, double apps, double system, IReadOnlyList<double> widgets, bool alignLeft)
    {
        double given = Math.Min(apps, Math.Max(0, total - system));
        double side = (total - given) / 2;
        bool centered = !alignLeft && side >= system;
        double free = centered ? side : total - given - system;
        int n = 0;
        while (n < widgets.Count && widgets[n] <= free) free -= widgets[n++];
        return new Fit(given, n, centered);
    }
}