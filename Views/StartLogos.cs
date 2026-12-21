using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LightStart;

/// <summary>Dessins du bouton Démarrer, en rouge newback.</summary>
internal static class StartLogos
{
    public static readonly string[] Names = { "Carrés", "Points", "Cercle", "Loupe" };

    public static FrameworkElement Create(string name)
    {
        switch (name)
        {
            case "Points":
                var dots = new UniformGrid { Rows = 3, Columns = 3, Width = 20, Height = 20 };
                for (int i = 0; i < 9; i++) dots.Children.Add(Tinted(new Ellipse { Width = 4.5, Height = 4.5 }, Shape.FillProperty));
                return dots;
            case "Cercle":
                var ring = new Grid { Width = 21, Height = 21 };
                ring.Children.Add(Tinted(new Ellipse { StrokeThickness = 3 }, Shape.StrokeProperty));
                ring.Children.Add(Tinted(new Ellipse { Width = 7, Height = 7 }, Shape.FillProperty));
                return ring;
            case "Loupe":
                return Tinted(new TextBlock
                {
                    Text = "\uE721", FontSize = 18, FontFamily = (FontFamily)Application.Current.Resources["IconFont"],
                }, TextBlock.ForegroundProperty);
            default:
                var squares = new UniformGrid { Rows = 2, Columns = 2, Width = 21, Height = 21 };
                foreach (var opacity in new[] { 1, 0.85, 0.85, 0.7 })
                    squares.Children.Add(Tinted(new Border { CornerRadius = new CornerRadius(1.5), Margin = new Thickness(1), Opacity = opacity }, Border.BackgroundProperty));
                return squares;
        }
    }

    private static T Tinted<T>(T el, DependencyProperty brush) where T : FrameworkElement
    {
        el.SetResourceReference(brush, "Accent");
        return el;
    }
}