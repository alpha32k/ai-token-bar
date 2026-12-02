using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AITokenBar.Foundation.Tests;

internal static class VisualEvidence
{
    public static void Capture(string name, params FrameworkElement[] surfaces)
    {
        var directory = Environment.GetEnvironmentVariable("AITOKENBAR_PHASE2_CAPTURE");
        if (string.IsNullOrWhiteSpace(directory))
            return;

        var bounds = Rect.Empty;
        var layers = surfaces.Select(surface =>
        {
            var origin = surface.PointToScreen(new Point(0, 0));
            var corner = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
            var area = new Rect(origin, corner);
            bounds.Union(area);
            return (Surface: surface, Area: area);
        }).ToArray();

        var composite = new DrawingVisual();
        using (var drawing = composite.RenderOpen())
        {
            foreach (var layer in layers)
            {
                var location = layer.Area;
                location.Offset(-bounds.X, -bounds.Y);
                drawing.DrawRectangle(new VisualBrush(layer.Surface), null, location);
            }
        }

        var pixels = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height),
            96, 96, PixelFormats.Pbgra32);
        pixels.Render(composite);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(output);
    }
}
