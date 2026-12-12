using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Hozine.Desktop.Controls;

/// <summary>状态栏里的迷你下载速度曲线（只负责绘制，采样由 ViewModel 维护）。</summary>
public sealed class SpeedGraph : Control
{
    public static readonly StyledProperty<IList<double>?> ValuesProperty =
        AvaloniaProperty.Register<SpeedGraph, IList<double>?>(nameof(Values));

    public IList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    static SpeedGraph()
    {
        AffectsRender<SpeedGraph>(ValuesProperty);
    }

    public override void Render(DrawingContext context)
    {
        var values = Values;
        if (values == null || values.Count < 2) return;

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 1 || height <= 1) return;

        double max = 1;
        foreach (var v in values) if (v > max) max = v;

        var accent = Application.Current?.Resources.TryGetResource("Accent", null, out var res) == true && res is IBrush b
            ? b
            : Brushes.LimeGreen;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0, height - values[0] / max * (height - 2) - 1), false);
            for (var i = 1; i < values.Count; i++)
            {
                var x = i * width / (values.Count - 1);
                var y = height - values[i] / max * (height - 2) - 1;
                ctx.LineTo(new Point(x, y));
            }
        }

        context.DrawGeometry(null, new Pen(accent, 1.4), geometry);
    }
}
