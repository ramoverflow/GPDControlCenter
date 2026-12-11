using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GPDControl.Desktop.Services;

namespace GPDControl.Desktop.Controls;

/// <summary>
/// Lightweight software-rendered 3D cuboid used as a gyro axis preview.
/// No 3D engine or reflection-based rendering is involved, so it is NativeAOT safe.
/// </summary>
public sealed class GyroCuboid : Control
{
    public static readonly StyledProperty<Quaternion> OrientationProperty =
        AvaloniaProperty.Register<GyroCuboid, Quaternion>(nameof(Orientation), Quaternion.Identity);

    public static readonly StyledProperty<bool> LiveProperty =
        AvaloniaProperty.Register<GyroCuboid, bool>(nameof(Live), true);

    public Quaternion Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public bool Live
    {
        get => GetValue(LiveProperty);
        set => SetValue(LiveProperty, value);
    }

    static GyroCuboid()
    {
        AffectsRender<GyroCuboid>(OrientationProperty, LiveProperty);
    }

    public GyroCuboid()
    {
        AppStrings.Current.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => InvalidateVisual();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AppStrings.Current.LanguageChanged -= OnLanguageChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private static readonly Point3[] Vertices =
    [
        new(-1.20f, -0.52f, -0.76f), new(1.20f, -0.52f, -0.76f),
        new(1.20f, 0.52f, -0.76f), new(-1.20f, 0.52f, -0.76f),
        new(-1.20f, -0.52f, 0.76f), new(1.20f, -0.52f, 0.76f),
        new(1.20f, 0.52f, 0.76f), new(-1.20f, 0.52f, 0.76f)
    ];

    private static readonly int[][] Faces =
    [
        [0, 1, 2, 3], [4, 5, 6, 7],
        [0, 1, 5, 4], [2, 3, 7, 6],
        [1, 2, 6, 5], [0, 3, 7, 4]
    ];

    private static readonly Color[] FaceColors =
    [
        Color.FromArgb(62, 76, 194, 255), Color.FromArgb(56, 229, 72, 77),
        Color.FromArgb(48, 76, 194, 255), Color.FromArgb(48, 229, 72, 77),
        Color.FromArgb(54, 74, 222, 128), Color.FromArgb(44, 74, 222, 128)
    ];

    private static readonly IBrush EdgeBrush = new SolidColorBrush(Color.FromRgb(140, 210, 255));
    private static readonly IPen EdgePen = new Pen(EdgeBrush, 1.4);
    private static readonly IPen AxisXPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 100, 110)), 2.2);
    private static readonly IPen AxisYPen = new Pen(new SolidColorBrush(Color.FromRgb(100, 230, 140)), 2.2);
    private static readonly IPen AxisZPen = new Pen(new SolidColorBrush(Color.FromRgb(90, 170, 255)), 2.2);
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.FromRgb(170, 190, 215));

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 20 || h < 20) return;

        var cx = w / 2;
        var cy = h / 2;
        var scale = Math.Min(w, h) * 0.28;
        var q = Orientation;
        if (q.LengthSquared() < 0.5) q = Quaternion.Identity;

        var projected = new Point[8];
        var depth = new float[8];
        for (var i = 0; i < Vertices.Length; i++)
        {
            var v = Vector3.Transform(Vertices[i].ToVector3(), q);
            var persp = 1.0 / (1.0 + v.Z * 0.22);
            projected[i] = new Point(cx + v.X * scale * persp, cy - v.Y * scale * persp);
            depth[i] = v.Z;
        }

        // Painter's algorithm: far faces first.
        var order = Faces.Select((f, i) => (Face: f, Index: i, Depth: f.Average(v => depth[v])))
                         .OrderByDescending(x => x.Depth)
                         .ToList();

        foreach (var entry in order)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(projected[entry.Face[0]], true);
                for (var i = 1; i < entry.Face.Length; i++)
                    g.LineTo(projected[entry.Face[i]]);
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(FaceColors[entry.Index]), EdgePen, geometry);
        }

        // IMU axes: X red, Y green, Z blue.
        DrawAxis(context, q, Vector3.UnitX, AxisXPen, scale, cx, cy, "X");
        DrawAxis(context, q, Vector3.UnitY, AxisYPen, scale, cx, cy, "Y");
        DrawAxis(context, q, Vector3.UnitZ, AxisZPen, scale, cx, cy, "Z");

        if (!Live)
        {
            var text = new FormattedText(AppStrings.Current.GyroDisabled, CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Noto Sans CJK SC"), 12, LabelBrush);
            context.DrawText(text, new Point(cx - text.Width / 2, h - 22));
        }
    }

    private static void DrawAxis(DrawingContext context, Quaternion q, Vector3 axis, IPen pen,
        double scale, double cx, double cy, string label)
    {
        var p0 = Project(Vector3.Zero, q, scale, cx, cy);
        var p1 = Project(axis * 1.55f, q, scale, cx, cy);
        context.DrawLine(pen, p0, p1);
        var text = new FormattedText(label, CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface("Noto Sans"), 10, LabelBrush);
        context.DrawText(text, new Point(p1.X + 3, p1.Y - 7));
    }

    private static Point Project(Vector3 v, Quaternion q, double scale, double cx, double cy)
    {
        v = Vector3.Transform(v, q);
        var persp = 1.0 / (1.0 + v.Z * 0.22);
        return new Point(cx + v.X * scale * persp, cy - v.Y * scale * persp);
    }

    private readonly record struct Point3(float X, float Y, float Z)
    {
        public Vector3 ToVector3() => new(X, Y, Z);
    }
}
