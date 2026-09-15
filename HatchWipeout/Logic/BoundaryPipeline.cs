using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;

namespace HatchWipeout.Logic
{
    internal sealed class BoundaryPipelineResult
    {
        public int DiscretizedSegmentCount { get; set; }
        public int FragmentedSegmentCount { get; set; }
        public double Tolerance { get; set; }
        public List<List<Point2d>> Boundaries { get; set; }
    }

    internal static class BoundaryPipeline
    {
        private const double EngineTolerance = 1e-6;

        public static BoundaryPipelineResult Extract(List<Curve> curves)
        {
            List<Seg2d> rawSegments = BoundaryEngine.DiscretizeCurves(curves);
            double tolerance = BoundarySanitizer.CalculateTolerance(rawSegments);
            List<Seg2d> cleanSegments = BoundarySanitizer.SanitizeSegments(rawSegments, tolerance);

            var result = new BoundaryPipelineResult
            {
                DiscretizedSegmentCount = cleanSegments.Count,
                Tolerance = tolerance,
                Boundaries = new List<List<Point2d>>()
            };
            if (cleanSegments.Count < 3) return result;

            // BoundaryEngine dùng ngưỡng nội bộ 1e-6. Chuẩn hóa hình học để ngưỡng
            // đó tương ứng với tolerance được tính theo extents của từng job.
            double scale = EngineTolerance / tolerance;
            double originX = cleanSegments[0].AX;
            double originY = cleanSegments[0].AY;
            List<Seg2d> normalized = TransformSegments(cleanSegments, originX, originY, scale);
            List<Seg2d> fragmented = BoundaryEngine.FragmentAtIntersections(normalized);
            result.FragmentedSegmentCount = fragmented.Count;

            List<List<Point2d>> normalizedBoundaries = BoundaryEngine.FindAllOuterBoundaries(fragmented);
            double inverseScale = 1.0 / scale;
            foreach (List<Point2d> normalizedBoundary in normalizedBoundaries)
            {
                var restored = new List<Point2d>(normalizedBoundary.Count);
                foreach (Point2d point in normalizedBoundary)
                    restored.Add(new Point2d(
                        point.X * inverseScale + originX,
                        point.Y * inverseScale + originY));

                List<Point2d> cleanBoundary = BoundarySanitizer.SanitizeBoundary(restored, tolerance);
                string reason;
                if (BoundarySanitizer.IsValidSimpleBoundary(cleanBoundary, tolerance, out reason))
                    result.Boundaries.Add(cleanBoundary);
            }
            return result;
        }

        private static List<Seg2d> TransformSegments(
            IList<Seg2d> segments, double originX, double originY, double scale)
        {
            var result = new List<Seg2d>(segments.Count);
            foreach (Seg2d segment in segments)
            {
                result.Add(new Seg2d(
                    (segment.AX - originX) * scale, (segment.AY - originY) * scale,
                    (segment.BX - originX) * scale, (segment.BY - originY) * scale));
            }
            return result;
        }
    }
}
