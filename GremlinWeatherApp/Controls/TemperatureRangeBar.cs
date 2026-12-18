namespace GremlinWeatherApp.Controls;

public sealed class TemperatureRangeBar : GraphicsView
{
    public static readonly BindableProperty StartRatioProperty = BindableProperty.Create(
        nameof(StartRatio),
        typeof(double),
        typeof(TemperatureRangeBar),
        0.0,
        propertyChanged: OnRangeChanged);

    public static readonly BindableProperty EndRatioProperty = BindableProperty.Create(
        nameof(EndRatio),
        typeof(double),
        typeof(TemperatureRangeBar),
        1.0,
        propertyChanged: OnRangeChanged);

    private readonly RangeBarDrawable _drawable = new();

    public TemperatureRangeBar()
    {
        Drawable = _drawable;
        HeightRequest = 10;
        MinimumHeightRequest = 10;
        VerticalOptions = LayoutOptions.Center;
    }

    public double StartRatio
    {
        get => (double)GetValue(StartRatioProperty);
        set => SetValue(StartRatioProperty, value);
    }

    public double EndRatio
    {
        get => (double)GetValue(EndRatioProperty);
        set => SetValue(EndRatioProperty, value);
    }

    private static void OnRangeChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is TemperatureRangeBar bar)
        {
            bar._drawable.StartRatio = Math.Clamp(bar.StartRatio, 0.0, 1.0);
            bar._drawable.EndRatio = Math.Clamp(bar.EndRatio, bar._drawable.StartRatio, 1.0);
            bar.Invalidate();
        }
    }

    private sealed class RangeBarDrawable : IDrawable
    {
        private static readonly Color TrackColor = Color.FromArgb("#1E293B");
        private static readonly Color CoolColor = Color.FromArgb("#38BDF8");
        private static readonly Color MidColor = Color.FromArgb("#818CF8");
        private static readonly Color WarmColor = Color.FromArgb("#F59E0B");

        public double StartRatio { get; set; }
        public double EndRatio { get; set; } = 1.0;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            const float barHeight = 6f;
            var y = (dirtyRect.Height - barHeight) / 2f;
            var radius = barHeight / 2f;
            var totalWidth = Math.Max(dirtyRect.Width, 1f);

            canvas.SaveState();
            canvas.Antialias = true;

            canvas.FillColor = TrackColor;
            canvas.FillRoundedRectangle(0, y, totalWidth, barHeight, radius);

            var startX = (float)(StartRatio * totalWidth);
            var endX = (float)(EndRatio * totalWidth);
            var segmentWidth = Math.Max(endX - startX, barHeight);
            if (startX + segmentWidth > totalWidth)
            {
                startX = Math.Max(0, totalWidth - segmentWidth);
            }

            var gradient = new LinearGradientPaint
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5),
                GradientStops =
                [
                    new PaintGradientStop(0f, CoolColor),
                    new PaintGradientStop(0.55f, MidColor),
                    new PaintGradientStop(1f, WarmColor)
                ]
            };

            var fillRect = new RectF(startX, y, segmentWidth, barHeight);
            canvas.SetFillPaint(gradient, new RectF(0, y, totalWidth, barHeight));
            canvas.FillRoundedRectangle(fillRect, radius);

            canvas.RestoreState();
        }
    }
}
