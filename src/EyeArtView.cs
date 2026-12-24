using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lazo
{
    /// <summary>Lleva los trazos de EyeArt a WPF.</summary>
    internal sealed class WpfEyeCanvas : IEyeCanvas
    {
        private readonly DrawingContext _dc;
        private readonly Dictionary<uint, Brush> _brushes = new Dictionary<uint, Brush>();

        public WpfEyeCanvas(DrawingContext dc) { _dc = dc; }

        public void Fill(double[] points, uint color)
        {
            _dc.DrawGeometry(Solid(color), null, Shape(points, true));
        }

        public void FillVertical(double[] points, double y0, uint color0, double y1, uint color1)
        {
            LinearGradientBrush brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, y0),
                EndPoint = new Point(0, y1)
            };
            brush.GradientStops.Add(new GradientStop(ToColor(color0), 0));
            brush.GradientStops.Add(new GradientStop(ToColor(color1), 1));
            brush.Freeze();
            _dc.DrawGeometry(brush, null, Shape(points, true));
        }

        public void Line(double[] points, double width, uint color)
        {
            Pen pen = new Pen(Solid(color), width)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            if (points.Length == 4) _dc.DrawLine(pen, new Point(points[0], points[1]), new Point(points[2], points[3]));
            else _dc.DrawGeometry(null, pen, Shape(points, false));
        }

        public void Ellipse(double cx, double cy, double rx, double ry, uint color)
        {
            _dc.DrawEllipse(Solid(color), null, new Point(cx, cy), Math.Max(0, rx), Math.Max(0, ry));
        }

        public void Glow(double cx, double cy, double rx, double ry, uint color)
        {
            Color inner = ToColor(color);
            RadialGradientBrush brush = new RadialGradientBrush(inner, Color.FromArgb(0, inner.R, inner.G, inner.B));
            brush.Freeze();
            _dc.DrawEllipse(brush, null, new Point(cx, cy), Math.Max(0, rx), Math.Max(0, ry));
        }

        public void PushClip(double[] points) { _dc.PushClip(Shape(points, true)); }

        public void PopClip() { _dc.Pop(); }

        private Brush Solid(uint color)
        {
            Brush brush;
            if (_brushes.TryGetValue(color, out brush)) return brush;
            brush = new SolidColorBrush(ToColor(color));
            brush.Freeze();
            _brushes[color] = brush;
            return brush;
        }

        private static Color ToColor(uint c)
        {
            return Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        }

        private static Geometry Shape(double[] points, bool closed)
        {
            StreamGeometry geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(new Point(points[0], points[1]), closed, closed);
                List<Point> rest = new List<Point>(points.Length / 2);
                for (int i = 2; i + 1 < points.Length; i += 2) rest.Add(new Point(points[i], points[i + 1]));
                context.PolyLineTo(rest, true, true);
            }
            geometry.Freeze();
            return geometry;
        }
    }

    /// <summary>Un estilo de ojos a pantalla completa, en el instante que se le indique.</summary>
    internal sealed class EyeArtView : FrameworkElement
    {
        private readonly EyeDesign _design;
        private double _time;

        public EyeArtView(EyeDesign design) { _design = design; }

        public double Time
        {
            get { return _time; }
            set { _time = value; InvalidateVisual(); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            EyeArt.DrawScene(new WpfEyeCanvas(dc), _design, ActualWidth, ActualHeight, _time);
        }
    }

    /// <summary>Miniatura del selector. Se anima al pasar el mouse y mientras es la elegida.</summary>
    internal sealed class EyeThumb : Border
    {
        private sealed class Sketch : FrameworkElement
        {
            public EyeDesign Design;
            public double Time;

            protected override void OnRender(DrawingContext dc)
            {
                EyeArt.DrawThumb(new WpfEyeCanvas(dc), Design, ActualWidth, ActualHeight, Time);
            }
        }

        private readonly EyeDesign _design;
        private readonly bool _selected;
        private readonly Sketch _sketch;
        private readonly EyeGaze _classic;
        private readonly DispatcherTimer _timer;
        private DateTime _started;

        public EyeDesign Design { get { return _design; } }

        public EyeThumb(EyeDesign design, bool selected, Action onClick)
        {
            _design = design;
            _selected = selected;
            Height = 40;
            Margin = new Thickness(2);
            Padding = new Thickness(selected ? 1 : 2);
            BorderThickness = new Thickness(selected ? 2 : 1);
            BorderBrush = selected ? Theme.Ink : Theme.Line;
            Background = Brushes.Transparent;
            CornerRadius = new CornerRadius(6);
            Cursor = Cursors.Hand;
            ToolTip = EyeArt.Name(design);
            Focusable = true;
            System.Windows.Automation.AutomationProperties.SetName(this, "Ojos: " + EyeArt.Name(design));

            if (design == EyeDesign.Classic)
            {
                _classic = new EyeGaze { ClipToBounds = true, IsHitTestVisible = false };
                Child = _classic;
            }
            else
            {
                _sketch = new Sketch { Design = design, ClipToBounds = true, IsHitTestVisible = false };
                Child = _sketch;
            }
            ShowAt(Still);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _timer.Tick += (s, e) => ShowAt(Still + (DateTime.UtcNow - _started).TotalSeconds);
            MouseEnter += (s, e) => Refresh();
            MouseLeave += (s, e) => Refresh();
            IsVisibleChanged += (s, e) => Refresh();
            Unloaded += (s, e) => _timer.Stop();
            MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick(); };
            KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Space) return;
                e.Handled = true;
                onClick();
            };
        }

        private double Still { get { return _design == EyeDesign.Classic ? 0 : EyeArt.Spec(_design).Thumb; } }

        private void Refresh()
        {
            bool run = IsVisible && (_selected || IsMouseOver);
            if (run == _timer.IsEnabled) return;
            if (run)
            {
                _started = DateTime.UtcNow;
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                ShowAt(Still);
            }
        }

        private void ShowAt(double time)
        {
            if (_classic != null)
            {
                _classic.Look = Math.Sin(time * 0.7) * 0.35;
                double blink = time - Math.Floor(time / 3.5) * 3.5;
                _classic.Lid = blink > 3.2 ? Math.Sin((blink - 3.2) / 0.3 * Math.PI) : 0;
                return;
            }
            _sketch.Time = time;
            _sketch.InvalidateVisual();
        }
    }
}
