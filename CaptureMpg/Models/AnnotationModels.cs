using System.Drawing;

namespace CaptureMpg.Models;

public enum AnnotationTool
{
    Select,
    Arrow,
    Blur,
    Pixelate,
    Rectangle,
    Highlight,
    Pen,
    Text
}

public abstract class AnnotationItem
{
    public Guid Id { get; } = Guid.NewGuid();
    public Color StrokeColor { get; set; } = Color.FromArgb(255, 239, 68, 68);
    public float StrokeWidth { get; set; } = 4f;

    public abstract RectangleF GetBounds();
    public abstract bool HitTest(PointF point, float tolerance = 8f);
    public abstract void MoveBy(float dx, float dy);
    public abstract AnnotationItem Clone();
}

public sealed class ArrowAnnotation : AnnotationItem
{
    public PointF Start { get; set; }
    public PointF End { get; set; }

    public override RectangleF GetBounds()
    {
        float left = Math.Min(Start.X, End.X);
        float top = Math.Min(Start.Y, End.Y);
        float right = Math.Max(Start.X, End.X);
        float bottom = Math.Max(Start.Y, End.Y);
        return new RectangleF(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    public override bool HitTest(PointF point, float tolerance = 8f)
    {
        return DistancePointToSegment(point, Start, End) <= Math.Max(tolerance, StrokeWidth + 4f);
    }

    public override void MoveBy(float dx, float dy)
    {
        Start = new PointF(Start.X + dx, Start.Y + dy);
        End = new PointF(End.X + dx, End.Y + dy);
    }

    public override AnnotationItem Clone() => new ArrowAnnotation
    {
        Start = Start,
        End = End,
        StrokeColor = StrokeColor,
        StrokeWidth = StrokeWidth
    };

    private static float DistancePointToSegment(PointF p, PointF a, PointF b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-4f)
        {
            float px = p.X - a.X;
            float py = p.Y - a.Y;
            return MathF.Sqrt(px * px + py * py);
        }

        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0f, 1f);
        float projX = a.X + t * dx;
        float projY = a.Y + t * dy;
        float distX = p.X - projX;
        float distY = p.Y - projY;
        return MathF.Sqrt(distX * distX + distY * distY);
    }
}

public sealed class BlurAnnotation : AnnotationItem
{
    public RectangleF Region { get; set; }
    public bool IsPixelated { get; set; }
    public int Intensity { get; set; } = 14;

    public override RectangleF GetBounds() => Region;

    public override bool HitTest(PointF point, float tolerance = 8f)
    {
        var inflated = Region;
        inflated.Inflate(tolerance, tolerance);
        return inflated.Contains(point);
    }

    public override void MoveBy(float dx, float dy)
    {
        Region = new RectangleF(Region.X + dx, Region.Y + dy, Region.Width, Region.Height);
    }

    public override AnnotationItem Clone() => new BlurAnnotation
    {
        Region = Region,
        IsPixelated = IsPixelated,
        Intensity = Intensity,
        StrokeColor = StrokeColor,
        StrokeWidth = StrokeWidth
    };
}

public sealed class RectangleAnnotation : AnnotationItem
{
    public RectangleF Region { get; set; }
    public bool IsHighlight { get; set; }

    public override RectangleF GetBounds() => Region;

    public override bool HitTest(PointF point, float tolerance = 8f)
    {
        if (IsHighlight)
        {
            return Region.Contains(point);
        }

        var outer = Region;
        outer.Inflate(tolerance, tolerance);
        var inner = Region;
        inner.Inflate(-tolerance, -tolerance);
        return outer.Contains(point) && (inner.Width <= 0 || inner.Height <= 0 || !inner.Contains(point));
    }

    public override void MoveBy(float dx, float dy)
    {
        Region = new RectangleF(Region.X + dx, Region.Y + dy, Region.Width, Region.Height);
    }

    public override AnnotationItem Clone() => new RectangleAnnotation
    {
        Region = Region,
        IsHighlight = IsHighlight,
        StrokeColor = StrokeColor,
        StrokeWidth = StrokeWidth
    };
}

public sealed class PenAnnotation : AnnotationItem
{
    public List<PointF> Points { get; set; } = [];

    public override RectangleF GetBounds()
    {
        if (Points.Count == 0) return RectangleF.Empty;
        float minX = Points.Min(p => p.X);
        float minY = Points.Min(p => p.Y);
        float maxX = Points.Max(p => p.X);
        float maxY = Points.Max(p => p.Y);
        return new RectangleF(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
    }

    public override bool HitTest(PointF point, float tolerance = 8f)
    {
        float r = Math.Max(tolerance, StrokeWidth + 4f);
        float rSq = r * r;
        foreach (var p in Points)
        {
            float dx = p.X - point.X;
            float dy = p.Y - point.Y;
            if (dx * dx + dy * dy <= rSq) return true;
        }
        return false;
    }

    public override void MoveBy(float dx, float dy)
    {
        for (int i = 0; i < Points.Count; i++)
        {
            Points[i] = new PointF(Points[i].X + dx, Points[i].Y + dy);
        }
    }

    public override AnnotationItem Clone() => new PenAnnotation
    {
        Points = [.. Points],
        StrokeColor = StrokeColor,
        StrokeWidth = StrokeWidth
    };
}

public sealed class TextAnnotation : AnnotationItem
{
    public PointF Position { get; set; }
    public string Text { get; set; } = string.Empty;
    public float FontSize { get; set; } = 22f;

    public override RectangleF GetBounds()
    {
        float width = Math.Max(40f, Text.Length * FontSize * 0.62f);
        float height = FontSize * 1.45f;
        return new RectangleF(Position.X, Position.Y, width, height);
    }

    public override bool HitTest(PointF point, float tolerance = 8f)
    {
        var b = GetBounds();
        b.Inflate(tolerance, tolerance);
        return b.Contains(point);
    }

    public override void MoveBy(float dx, float dy)
    {
        Position = new PointF(Position.X + dx, Position.Y + dy);
    }

    public override AnnotationItem Clone() => new TextAnnotation
    {
        Position = Position,
        Text = Text,
        FontSize = FontSize,
        StrokeColor = StrokeColor,
        StrokeWidth = StrokeWidth
    };
}
