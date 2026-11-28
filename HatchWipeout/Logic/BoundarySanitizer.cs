using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;

namespace HatchWipeout.Logic
{
    internal static class BoundarySanitizer
    {
        private const double AbsoluteTolerance = 1e-7;
        private const double RelativeTolerance = 1e-9;

        public static double CalculateTolerance(IList<Seg2d> segments)
        {
            if (segments == null || segments.Count == 0) return AbsoluteTolerance;

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            foreach (Seg2d segment in segments)
            {
                minX = Math.Min(minX, Math.Min(segment.AX, segment.BX));
                minY = Math.Min(minY, Math.Min(segment.AY, segment.BY));
                maxX = Math.Max(maxX, Math.Max(segment.AX, segment.BX));
                maxY = Math.Max(maxY, Math.Max(segment.AY, segment.BY));
            }

            double extent = Math.Max(maxX - minX, maxY - minY);
            if (double.IsNaN(extent) || double.IsInfinity(extent)) return AbsoluteTolerance;
            return Math.Max(AbsoluteTolerance, extent * RelativeTolerance);
        }

        public static List<Seg2d> SanitizeSegments(IList<Seg2d> segments, double tolerance)
        {
            var result = new List<Seg2d>(segments?.Count ?? 0);
            if (segments == null) return result;

            double toleranceSquared = tolerance * tolerance;
            var keys = new HashSet<SegmentKey>();
            foreach (Seg2d segment in segments)
            {
                if (!IsFinite(segment.AX) || !IsFinite(segment.AY) ||
                    !IsFinite(segment.BX) || !IsFinite(segment.BY) ||
                    segment.LengthSquared <= toleranceSquared)
                    continue;

                var key = new SegmentKey(segment, tolerance);
                if (keys.Add(key)) result.Add(segment);
            }
            return result;
        }

        public static List<Point2d> SanitizeBoundary(IList<Point2d> points, double tolerance)
        {
            var result = new List<Point2d>(points?.Count ?? 0);
            if (points == null) return result;

            foreach (Point2d point in points)
            {
                if (!IsFinite(point.X) || !IsFinite(point.Y)) continue;
                if (result.Count == 0 || result[result.Count - 1].GetDistanceTo(point) > tolerance)
                    result.Add(point);
            }

            if (result.Count > 1 && result[0].GetDistanceTo(result[result.Count - 1]) <= tolerance)
                result.RemoveAt(result.Count - 1);

            bool changed;
            do
            {
                changed = false;
                for (int i = 0; result.Count >= 3 && i < result.Count; i++)
                {
                    Point2d previous = result[(i + result.Count - 1) % result.Count];
                    Point2d current = result[i];
                    Point2d next = result[(i + 1) % result.Count];
                    Vector2d first = current - previous;
                    Vector2d second = next - current;
                    double scale = Math.Max(first.Length, second.Length);
                    double cross = Math.Abs(first.X * second.Y - first.Y * second.X);
                    if (scale <= tolerance || cross <= tolerance * scale)
                    {
                        result.RemoveAt(i);
                        changed = true;
                        break;
                    }
                }
            } while (changed);

            return result;
        }

        public static bool IsValidSimpleBoundary(IList<Point2d> points, double tolerance, out string reason)
        {
            reason = null;
            if (points == null || points.Count < 3)
            {
                reason = "đường bao có ít hơn 3 đỉnh phân biệt";
                return false;
            }

            for (int i = 0; i < points.Count; i++)
            {
                Point2d a = points[i];
                Point2d b = points[(i + 1) % points.Count];
                if (a.GetDistanceTo(b) <= tolerance)
                {
                    reason = "đường bao chứa cạnh có chiều dài bằng 0";
                    return false;
                }
            }

            if (Math.Abs(CalculateSignedArea(points)) <= tolerance * tolerance * 0.5)
            {
                reason = "đường bao có diện tích bằng 0";
                return false;
            }

            for (int i = 0; i < points.Count; i++)
            {
                Point2d a1 = points[i];
                Point2d a2 = points[(i + 1) % points.Count];
                for (int j = i + 1; j < points.Count; j++)
                {
                    if (j == i || j == (i + 1) % points.Count || (j + 1) % points.Count == i)
                        continue;
                    if (SegmentsIntersect(a1, a2, points[j], points[(j + 1) % points.Count], tolerance))
                    {
                        reason = "đường bao tự giao nhau";
                        return false;
                    }
                }
            }
            return true;
        }

        public static double CalculateSignedArea(IList<Point2d> points)
        {
            if (points == null || points.Count < 3) return 0;

            // Tính theo gốc cục bộ để các tích tọa độ WCS lớn không triệt tiêu
            // diện tích của hình nhỏ nằm xa gốc bản vẽ.
            Point2d origin = points[0];
            double twiceArea = 0;
            for (int i = 1; i < points.Count - 1; i++)
            {
                double ax = points[i].X - origin.X;
                double ay = points[i].Y - origin.Y;
                double bx = points[i + 1].X - origin.X;
                double by = points[i + 1].Y - origin.Y;
                twiceArea += ax * by - bx * ay;
            }
            return twiceArea * 0.5;
        }

        private static bool SegmentsIntersect(Point2d a, Point2d b, Point2d c, Point2d d, double tolerance)
        {
            double abC = Cross(a, b, c);
            double abD = Cross(a, b, d);
            double cdA = Cross(c, d, a);
            double cdB = Cross(c, d, b);
            return ((abC > tolerance && abD < -tolerance) || (abC < -tolerance && abD > tolerance)) &&
                   ((cdA > tolerance && cdB < -tolerance) || (cdA < -tolerance && cdB > tolerance));
        }

        private static double Cross(Point2d a, Point2d b, Point2d p) =>
            (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private struct SegmentKey : IEquatable<SegmentKey>
        {
            private readonly long ax, ay, bx, by;

            public SegmentKey(Seg2d segment, double tolerance)
            {
                long sax = Quantize(segment.AX, tolerance);
                long say = Quantize(segment.AY, tolerance);
                long sbx = Quantize(segment.BX, tolerance);
                long sby = Quantize(segment.BY, tolerance);
                bool reverse = sax > sbx || (sax == sbx && say > sby);
                ax = reverse ? sbx : sax; ay = reverse ? sby : say;
                bx = reverse ? sax : sbx; by = reverse ? say : sby;
            }

            public bool Equals(SegmentKey other) => ax == other.ax && ay == other.ay && bx == other.bx && by == other.by;
            public override bool Equals(object obj) => obj is SegmentKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked { return (((ax.GetHashCode() * 397) ^ ay.GetHashCode()) * 397 ^ bx.GetHashCode()) * 397 ^ by.GetHashCode(); }
            }

            private static long Quantize(double value, double tolerance)
            {
                double scaled = Math.Round(value / tolerance);
                if (scaled <= long.MinValue) return long.MinValue;
                if (scaled >= long.MaxValue) return long.MaxValue;
                return (long)scaled;
            }
        }
    }
}
