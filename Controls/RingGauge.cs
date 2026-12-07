using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WindowsDiagnosticsApp.Controls
{
    /// <summary>
    /// Circular progress gauge. Setting <see cref="Value"/> (0-100) animates <see cref="DisplayValue"/>,
    /// which drives the arc and can be bound for a counting-up label.
    /// </summary>
    public sealed class RingGauge : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(RingGauge), new PropertyMetadata(0.0, OnValueChanged));

        public static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
            nameof(DisplayValue), typeof(double), typeof(RingGauge),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
            nameof(StrokeWidth), typeof(double), typeof(RingGauge),
            new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
            nameof(TrackBrush), typeof(Brush), typeof(RingGauge),
            new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ArcBrushProperty = DependencyProperty.Register(
            nameof(ArcBrush), typeof(Brush), typeof(RingGauge),
            new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public double DisplayValue
        {
            get => (double)GetValue(DisplayValueProperty);
            set => SetValue(DisplayValueProperty, value);
        }

        public double StrokeWidth
        {
            get => (double)GetValue(StrokeWidthProperty);
            set => SetValue(StrokeWidthProperty, value);
        }

        public Brush TrackBrush
        {
            get => (Brush)GetValue(TrackBrushProperty);
            set => SetValue(TrackBrushProperty, value);
        }

        public Brush ArcBrush
        {
            get => (Brush)GetValue(ArcBrushProperty);
            set => SetValue(ArcBrushProperty, value);
        }

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var gauge = (RingGauge)d;
            double target = Math.Clamp((double)e.NewValue, 0, 100);
            var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(900))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            };
            gauge.BeginAnimation(DisplayValueProperty, anim);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            if (size <= 0) return;

            double stroke = Math.Min(StrokeWidth, size / 2);
            double radius = (size - stroke) / 2;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);

            var trackPen = new Pen(TrackBrush, stroke);
            dc.DrawEllipse(null, trackPen, center, radius, radius);

            double pct = Math.Clamp(DisplayValue, 0, 100) / 100.0;
            if (pct <= 0.0005) return;

            var arcPen = new Pen(ArcBrush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

            if (pct >= 0.9999)
            {
                dc.DrawEllipse(null, arcPen, center, radius, radius);
                return;
            }

            double angle = pct * 360.0;
            double startRad = -Math.PI / 2;
            double endRad = startRad + angle * Math.PI / 180.0;

            var start = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
            var end = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(radius, radius), 0, angle > 180, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();

            dc.DrawGeometry(null, arcPen, geometry);
        }
    }
}
