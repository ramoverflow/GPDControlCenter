using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GPDControl.Protocol;

namespace GPDControl.Desktop.Controls;

/// <summary>
/// Software-rendered Xbox 360 controller diagram. It shows the L4/R4 hardware
/// targets and the live button state of the emulated pad. NativeAOT safe: no
/// images, reflection or third-party controls.
/// </summary>
public sealed class XboxPadDiagram : Control
{
    private const double DesignWidth = 500;
    private const double DesignHeight = 300;

    private static readonly Color L4Color = Color.FromRgb(0x4C, 0xC2, 0xFF);
    private static readonly Color R4Color = Color.FromRgb(0xFB, 0xBF, 0x24);
    private static readonly Color BodyTop = Color.FromRgb(0x2B, 0x36, 0x49);
    private static readonly Color BodyBottom = Color.FromRgb(0x15, 0x1C, 0x27);
    private static readonly Color Panel = Color.FromRgb(0x1B, 0x24, 0x32);
    private static readonly Color PanelRaised = Color.FromRgb(0x27, 0x33, 0x46);
    private static readonly Color Border = Color.FromRgb(0x43, 0x54, 0x6E);
    private static readonly Color Text = Color.FromRgb(0xEE, 0xF3, 0xFB);
    private static readonly Color Muted = Color.FromRgb(0x7F, 0x8E, 0xA6);

    private static readonly IBrush BodyFill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(BodyTop, 0),
            new GradientStop(BodyBottom, 1)
        }
    };
    private static readonly IPen BodyPen = new Pen(new SolidColorBrush(Border), 2);
    private static readonly IBrush ShadowBrush = new SolidColorBrush(Color.FromArgb(130, 3, 7, 13));
    private static readonly IBrush StickBase = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x23));
    private static readonly IBrush StickCap = new SolidColorBrush(PanelRaised);
    private static readonly IPen StickPen = new Pen(new SolidColorBrush(Color.FromRgb(0x50, 0x63, 0x80)), 1.6);
    private static readonly IBrush ButtonFill = new SolidColorBrush(PanelRaised);
    private static readonly IPen ButtonPen = new Pen(new SolidColorBrush(Border), 1.4);
    private static readonly IBrush MutedBrush = new SolidColorBrush(Muted);
    private static readonly IBrush TextBrush = new SolidColorBrush(Text);
    private static readonly IBrush L4Brush = new SolidColorBrush(L4Color);
    private static readonly IBrush R4Brush = new SolidColorBrush(R4Color);
    private static readonly IPen L4Pen = new Pen(new SolidColorBrush(L4Color), 2);
    private static readonly IPen R4Pen = new Pen(new SolidColorBrush(R4Color), 2);

    public static readonly StyledProperty<BackButtonTarget> L4TargetProperty =
        AvaloniaProperty.Register<XboxPadDiagram, BackButtonTarget>(nameof(L4Target));

    public static readonly StyledProperty<BackButtonTarget> R4TargetProperty =
        AvaloniaProperty.Register<XboxPadDiagram, BackButtonTarget>(nameof(R4Target));

    public static readonly StyledProperty<PadButtons> PressedProperty =
        AvaloniaProperty.Register<XboxPadDiagram, PadButtons>(nameof(Pressed));

    public static readonly StyledProperty<bool> L4DownProperty =
        AvaloniaProperty.Register<XboxPadDiagram, bool>(nameof(L4Down));

    public static readonly StyledProperty<bool> R4DownProperty =
        AvaloniaProperty.Register<XboxPadDiagram, bool>(nameof(R4Down));

    public static readonly StyledProperty<Quaternion> OrientationProperty =
        AvaloniaProperty.Register<XboxPadDiagram, Quaternion>(nameof(Orientation), Quaternion.Identity);

    public static readonly StyledProperty<double> LeftStickXProperty =
        AvaloniaProperty.Register<XboxPadDiagram, double>(nameof(LeftStickX));

    public static readonly StyledProperty<double> LeftStickYProperty =
        AvaloniaProperty.Register<XboxPadDiagram, double>(nameof(LeftStickY));

    public static readonly StyledProperty<double> RightStickXProperty =
        AvaloniaProperty.Register<XboxPadDiagram, double>(nameof(RightStickX));

    public static readonly StyledProperty<double> RightStickYProperty =
        AvaloniaProperty.Register<XboxPadDiagram, double>(nameof(RightStickY));

    public BackButtonTarget L4Target
    {
        get => GetValue(L4TargetProperty);
        set => SetValue(L4TargetProperty, value);
    }

    public BackButtonTarget R4Target
    {
        get => GetValue(R4TargetProperty);
        set => SetValue(R4TargetProperty, value);
    }

    public PadButtons Pressed
    {
        get => GetValue(PressedProperty);
        set => SetValue(PressedProperty, value);
    }

    public bool L4Down
    {
        get => GetValue(L4DownProperty);
        set => SetValue(L4DownProperty, value);
    }

    public bool R4Down
    {
        get => GetValue(R4DownProperty);
        set => SetValue(R4DownProperty, value);
    }

    public Quaternion Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public double LeftStickX
    {
        get => GetValue(LeftStickXProperty);
        set => SetValue(LeftStickXProperty, value);
    }

    public double LeftStickY
    {
        get => GetValue(LeftStickYProperty);
        set => SetValue(LeftStickYProperty, value);
    }

    public double RightStickX
    {
        get => GetValue(RightStickXProperty);
        set => SetValue(RightStickXProperty, value);
    }

    public double RightStickY
    {
        get => GetValue(RightStickYProperty);
        set => SetValue(RightStickYProperty, value);
    }

    static XboxPadDiagram()
    {
        AffectsRender<XboxPadDiagram>(L4TargetProperty, R4TargetProperty, PressedProperty,
            L4DownProperty, R4DownProperty, OrientationProperty,
            LeftStickXProperty, LeftStickYProperty, RightStickXProperty, RightStickYProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 40 || height < 40) return;

        var scale = Math.Min(width / DesignWidth, height / DesignHeight);
        var ox = (width - DesignWidth * scale) / 2;
        var oy = (height - DesignHeight * scale) / 2;

        var orientation = Orientation;
        if (orientation.LengthSquared() < 0.5f) orientation = Quaternion.Identity;

        // The diagram is a flat card, so an orthographic 3D rotation projects
        // to a 2D affine matrix. This keeps it NativeAOT safe while making the
        // controller preview follow the handheld's gyro orientation.
        var right = Vector3.Transform(Vector3.UnitX, orientation);
        var up = Vector3.Transform(Vector3.UnitY, orientation);
        var projection = new Matrix(
            right.X, -right.Y,
            -up.X, up.Y,
            0, 0);
        var cx = DesignWidth / 2;
        var cy = DesignHeight / 2;
        var tilt = Matrix.CreateTranslation(-cx, -cy) * projection * Matrix.CreateTranslation(cx, cy);

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(ox, oy) * tilt))
        {
            DrawController(context);
        }
    }

    private void DrawController(DrawingContext context)
    {
        var body = BuildBody();
        using (context.PushTransform(Matrix.CreateTranslation(0, 5)))
            context.DrawGeometry(ShadowBrush, null, body);
        context.DrawGeometry(BodyFill, BodyPen, body);

        // Center panel gives the middle of the pad a subtle two-tone look.
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, 0x1A, 0x22, 0x2F)), null,
            new Point(250, 185), 150, 46);

        DrawStick(context, new Point(150, 112), 31, 21, BackButtonTarget.Ls, PadButtons.Ls,
            LeftStickX, LeftStickY);
        DrawStick(context, new Point(300, 185), 31, 21, BackButtonTarget.Rs, PadButtons.Rs,
            RightStickX, RightStickY);
        DrawDpad(context, new Point(165, 188));

        DrawFaceButton(context, new Point(360, 138), 15, "A", Color.FromRgb(0x5F, 0xBF, 0x4A),
            BackButtonTarget.A, PadButtons.A);
        DrawFaceButton(context, new Point(390, 108), 15, "B", Color.FromRgb(0xE5, 0x48, 0x4D),
            BackButtonTarget.B, PadButtons.B);
        DrawFaceButton(context, new Point(330, 108), 15, "X", Color.FromRgb(0x3B, 0x82, 0xF6),
            BackButtonTarget.X, PadButtons.X);
        DrawFaceButton(context, new Point(360, 78), 15, "Y", Color.FromRgb(0xE7, 0xB9, 0x3C),
            BackButtonTarget.Y, PadButtons.Y);

        DrawPill(context, new Rect(108, 16, 80, 20), "LT", BackButtonTarget.Lt, PadButtons.Lt);
        DrawPill(context, new Rect(312, 16, 80, 20), "RT", BackButtonTarget.Rt, PadButtons.Rt);
        DrawPill(context, new Rect(120, 40, 80, 20), "LB", BackButtonTarget.Lb, PadButtons.Lb);
        DrawPill(context, new Rect(300, 40, 80, 20), "RB", BackButtonTarget.Rb, PadButtons.Rb);

        DrawGuide(context, new Point(250, 84));
        DrawCenterButton(context, new Rect(198, 112, 34, 18), "◀", BackButtonTarget.Select, PadButtons.Select);
        DrawCenterButton(context, new Rect(268, 112, 34, 18), "▶", BackButtonTarget.Start, PadButtons.Start);

        var wordmark = Format("XBOX 360", 9.5, MutedBrush, FontWeight.Normal);
        context.DrawText(wordmark, new Point(250 - wordmark.Width / 2, 230));

        DrawRearTab(context, new Rect(58, 264, 64, 24), "L4", L4Color, L4Brush, L4Target, L4Down);
        DrawRearTab(context, new Rect(378, 264, 64, 24), "R4", R4Color, R4Brush, R4Target, R4Down);
    }

    private static StreamGeometry BuildBody()
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(new Point(140, 55), true);
        g.CubicBezierTo(new Point(115, 55), new Point(105, 75), new Point(95, 100));
        g.LineTo(new Point(62, 190));
        g.CubicBezierTo(new Point(50, 225), new Point(70, 258), new Point(102, 258));
        g.CubicBezierTo(new Point(128, 258), new Point(142, 242), new Point(152, 220));
        g.LineTo(new Point(176, 170));
        g.CubicBezierTo(new Point(188, 150), new Point(204, 142), new Point(250, 142));
        g.CubicBezierTo(new Point(296, 142), new Point(312, 150), new Point(324, 170));
        g.LineTo(new Point(348, 220));
        g.CubicBezierTo(new Point(358, 242), new Point(372, 258), new Point(398, 258));
        g.CubicBezierTo(new Point(430, 258), new Point(450, 225), new Point(438, 190));
        g.LineTo(new Point(405, 100));
        g.CubicBezierTo(new Point(395, 75), new Point(385, 55), new Point(360, 55));
        g.EndFigure(true);
        return geometry;
    }

    private void DrawStick(DrawingContext context, Point center, double outer, double inner,
        BackButtonTarget target, PadButtons pressedFlag, double x, double y)
    {
        var pressed = IsPressed(pressedFlag);
        if (pressed)
        {
            var glow = SideColor(target) ?? L4Color;
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(45, glow.R, glow.G, glow.B)),
                null, center, outer + 7, outer + 7);
        }
        context.DrawEllipse(StickBase, StickPen, center, outer, outer);

        // Map the live normalized stick axes onto the cap's travel inside the
        // base well; clamp to the unit circle so diagonals stay inside.
        var sx = Math.Clamp(x, -1, 1);
        var sy = Math.Clamp(y, -1, 1);
        var length = Math.Sqrt(sx * sx + sy * sy);
        if (length > 1)
        {
            sx /= length;
            sy /= length;
        }
        var travel = outer - inner + 3;
        var cap = new Point(center.X + sx * travel, center.Y + sy * travel);
        context.DrawEllipse(pressed ? new SolidColorBrush(Color.FromRgb(0x45, 0x57, 0x72)) : StickCap,
            StickPen, cap, inner, inner);
        var crossPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 0xA9, 0xBB, 0xD4)), 1);
        context.DrawLine(crossPen, new Point(cap.X - 8, cap.Y), new Point(cap.X + 8, cap.Y));
        context.DrawLine(crossPen, new Point(cap.X, cap.Y - 8), new Point(cap.X, cap.Y + 8));
        DrawEllipseRing(context, center, outer, target);
    }

    private void DrawDpad(DrawingContext context, Point center)
    {
        var arms = new (Rect Rect, BackButtonTarget Target, PadButtons Flag, Point Mark)[]
        {
            (new Rect(center.X - 9, center.Y - 31, 18, 23), BackButtonTarget.DpadUp, PadButtons.DpadUp, new Point(center.X, center.Y - 20)),
            (new Rect(center.X - 9, center.Y + 8, 18, 23), BackButtonTarget.DpadDown, PadButtons.DpadDown, new Point(center.X, center.Y + 20)),
            (new Rect(center.X - 31, center.Y - 9, 23, 18), BackButtonTarget.DpadLeft, PadButtons.DpadLeft, new Point(center.X - 20, center.Y)),
            (new Rect(center.X + 8, center.Y - 9, 23, 18), BackButtonTarget.DpadRight, PadButtons.DpadRight, new Point(center.X + 20, center.Y)),
        };

        foreach (var arm in arms)
        {
            var pressed = IsPressed(arm.Flag);
            var color = SideColor(arm.Target);
            var fill = pressed
                ? new SolidColorBrush(color ?? Color.FromRgb(0x3A, 0x49, 0x60))
                : color is { } mappedColor
                    ? new SolidColorBrush(Color.FromArgb(80, mappedColor.R, mappedColor.G, mappedColor.B))
                    : ButtonFill;
            var pen = color is { } borderColor
                ? new Pen(new SolidColorBrush(borderColor), 1.6)
                : ButtonPen;
            context.DrawRectangle(fill, pen, arm.Rect, 4, 4);

            var mark = Format(arm.Target switch
            {
                BackButtonTarget.DpadUp => "▲",
                BackButtonTarget.DpadDown => "▼",
                BackButtonTarget.DpadLeft => "◀",
                _ => "▶"
            }, 7, pressed ? TextBrush : MutedBrush, FontWeight.Normal);
            context.DrawText(mark, new Point(arm.Mark.X - mark.Width / 2, arm.Mark.Y - mark.Height / 2));
            DrawRectRing(context, arm.Rect, 5, arm.Target);
        }
    }

    private void DrawFaceButton(DrawingContext context, Point center, double radius, string label,
        Color color, BackButtonTarget target, PadButtons pressedFlag)
    {
        var pressed = IsPressed(pressedFlag);
        if (pressed)
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(45, color.R, color.G, color.B)),
                null, center, radius + 8, radius + 8);

        var fill = pressed
            ? new SolidColorBrush(color)
            : new SolidColorBrush(Color.FromArgb(44, color.R, color.G, color.B));
        var pen = new Pen(new SolidColorBrush(pressed ? Text : color), pressed ? 2.4 : 1.5);
        context.DrawEllipse(fill, pen, center, radius, radius);
        var letter = Format(label, 12.5, pressed ? Brushes.White : new SolidColorBrush(color), FontWeight.Bold);
        context.DrawText(letter, new Point(center.X - letter.Width / 2, center.Y - letter.Height / 2));
        DrawEllipseRing(context, center, radius, target);
    }

    private void DrawPill(DrawingContext context, Rect rect, string label,
        BackButtonTarget target, PadButtons pressedFlag)
    {
        var pressed = IsPressed(pressedFlag);
        var color = SideColor(target);
        var fill = pressed
            ? new SolidColorBrush(color ?? Color.FromRgb(0x3A, 0x49, 0x60))
            : color is { } mappedColor
                ? new SolidColorBrush(Color.FromArgb(80, mappedColor.R, mappedColor.G, mappedColor.B))
                : ButtonFill;
        var pen = color is { } borderColor
            ? new Pen(new SolidColorBrush(borderColor), 1.6)
            : ButtonPen;
        context.DrawRectangle(fill, pen, rect, 8, 8);
        var text = Format(label, 9, pressed ? Brushes.White : TextBrush, FontWeight.SemiBold);
        context.DrawText(text, new Point(rect.Center.X - text.Width / 2, rect.Center.Y - text.Height / 2));
        DrawRectRing(context, rect, 8, target);
    }

    private void DrawCenterButton(DrawingContext context, Rect rect, string label,
        BackButtonTarget target, PadButtons pressedFlag)
    {
        var pressed = IsPressed(pressedFlag);
        var color = SideColor(target);
        var fill = pressed
            ? new SolidColorBrush(color ?? Color.FromRgb(0x3A, 0x49, 0x60))
            : ButtonFill;
        var pen = color is { } borderColor
            ? new Pen(new SolidColorBrush(borderColor), 1.5)
            : ButtonPen;
        context.DrawRectangle(fill, pen, rect, 8, 8);
        var text = Format(label, 8, pressed ? Brushes.White : MutedBrush, FontWeight.Normal);
        context.DrawText(text, new Point(rect.Center.X - text.Width / 2, rect.Center.Y - text.Height / 2));
        DrawRectRing(context, rect, 8, target);
    }

    private void DrawGuide(DrawingContext context, Point center)
    {
        var pressed = IsPressed(PadButtons.Guide);
        var color = SideColor(BackButtonTarget.Guide);
        var fill = pressed
            ? new SolidColorBrush(color ?? Color.FromRgb(0x3A, 0x49, 0x60))
            : new SolidColorBrush(Panel);
        var pen = color is { } borderColor
            ? new Pen(new SolidColorBrush(borderColor), 1.5)
            : ButtonPen;
        context.DrawEllipse(fill, pen, center, 13, 13);
        var crossPen = new Pen(pressed ? Brushes.White : MutedBrush, 1.6);
        context.DrawLine(crossPen, new Point(center.X - 5, center.Y - 5), new Point(center.X + 5, center.Y + 5));
        context.DrawLine(crossPen, new Point(center.X + 5, center.Y - 5), new Point(center.X - 5, center.Y + 5));
        DrawEllipseRing(context, center, 13, BackButtonTarget.Guide);
    }

    private void DrawRearTab(DrawingContext context, Rect rect, string label, Color color,
        IBrush brush, BackButtonTarget target, bool down)
    {
        var mapped = target is not (BackButtonTarget.Unchanged or BackButtonTarget.Independent or BackButtonTarget.SystemKeys);
        if (down)
            context.DrawRectangle(null, new Pen(brush, 3), new Rect(rect.X - 4, rect.Y - 4, rect.Width + 8, rect.Height + 8), 11, 11);
        var fill = down
            ? new SolidColorBrush(color)
            : mapped
                ? new SolidColorBrush(Color.FromArgb(46, color.R, color.G, color.B))
                : new SolidColorBrush(Panel);
        var pen = new Pen(mapped || down ? brush : MutedBrush, mapped || down ? 1.8 : 1.2);
        context.DrawRectangle(fill, pen, rect, 8, 8);
        var text = Format(label, 10.5, down ? Brushes.White : mapped ? brush : MutedBrush, FontWeight.SemiBold);
        context.DrawText(text, new Point(rect.Center.X - text.Width / 2, rect.Center.Y - text.Height / 2));

        // Tie the rear tab to the controller body with a small marker.
        context.DrawEllipse(mapped ? brush : MutedBrush, null,
            new Point(rect.Center.X, rect.Y - 5), 2, 2);
    }

    private void DrawRectRing(DrawingContext context, Rect rect, double radius, BackButtonTarget target)
    {
        if (!IsDrawable(target)) return;
        var inflate = 4.0;
        if (L4Target == target)
        {
            var ring = new Rect(rect.X - inflate, rect.Y - inflate, rect.Width + inflate * 2, rect.Height + inflate * 2);
            context.DrawRectangle(null, L4Pen, ring, radius + inflate, radius + inflate);
            inflate += 4;
        }
        if (R4Target == target)
        {
            var ring = new Rect(rect.X - inflate, rect.Y - inflate, rect.Width + inflate * 2, rect.Height + inflate * 2);
            context.DrawRectangle(null, R4Pen, ring, radius + inflate, radius + inflate);
        }
    }

    private void DrawEllipseRing(DrawingContext context, Point center, double radius, BackButtonTarget target)
    {
        if (!IsDrawable(target)) return;
        var inflate = 4.0;
        if (L4Target == target)
        {
            context.DrawEllipse(null, L4Pen, center, radius + inflate, radius + inflate);
            inflate += 4;
        }
        if (R4Target == target)
            context.DrawEllipse(null, R4Pen, center, radius + inflate, radius + inflate);
    }

    private Color? SideColor(BackButtonTarget target)
    {
        if (!IsDrawable(target)) return null;
        if (L4Target == target) return L4Color;
        if (R4Target == target) return R4Color;
        return null;
    }

    private bool IsPressed(PadButtons flag) => (Pressed & flag) != 0;

    private static bool IsDrawable(BackButtonTarget target) =>
        target is not (BackButtonTarget.Unchanged or BackButtonTarget.Independent or BackButtonTarget.SystemKeys);

    private static FormattedText Format(string text, double size, IBrush brush,
        FontWeight weight = FontWeight.Normal)
    {
        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Noto Sans", FontStyle.Normal, weight), size, brush);
    }
}
