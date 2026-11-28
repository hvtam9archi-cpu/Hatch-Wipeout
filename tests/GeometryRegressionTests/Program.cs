using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using HatchWipeout.Logic;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class Program
{
    private static int passed;

    private static int Main()
    {
        try
        {
            Run("ordinary square", () => AssertBoundaries(Polygon(0, 0, 10, 0, 10, 10, 0, 10),
                Points(0, 0, 10, 0, 10, 10, 0, 10)));
            Run("loops sharing the leftmost vertex", SharedStartVertex);
            Run("loops touching at another vertex", TouchingSquares);
            Run("loops connected by a bridge", BridgedSquares);
            Run("adjacent squares form one boundary", AdjacentSquares);
            Run("overlapping squares form one boundary", OverlappingSquares);
            Run("an interior bridge does not add an inner loop", InteriorBridge);
            Run("boundaries far from the origin", LargeCoordinates);
            Run("degenerate boundaries remain invalid", InvalidBoundaries);
            Run("negative-Z polyline uses world coordinates", NegativeNormalPolyline);
            Run("negative-Z polyline with a positive bulge", () => NegativeNormalBulge(1, 5, 10));
            Run("negative-Z polyline with a negative bulge", () => NegativeNormalBulge(-1, 10, 15));
            Console.WriteLine($"Passed {passed} geometry regression checks (test-only AutoCAD stubs).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void Run(string name, Action check)
    {
        check();
        passed++;
        Console.WriteLine("[PASS] " + name);
    }

    private static void SharedStartVertex()
    {
        var curves = Polygon(0, 0, 10, -10, 10, -1);
        curves.AddRange(Polygon(0, 0, 10, 1, 10, 10));
        AssertBoundaries(curves, Points(0, 0, 10, -10, 10, -1), Points(0, 0, 10, 1, 10, 10));
    }

    private static void TouchingSquares()
    {
        var curves = Polygon(0, 0, 10, 0, 10, 10, 0, 10);
        curves.AddRange(Polygon(10, 10, 20, 10, 20, 20, 10, 20));
        AssertBoundaries(curves, Points(0, 0, 10, 0, 10, 10, 0, 10), Points(10, 10, 20, 10, 20, 20, 10, 20));
    }

    private static void BridgedSquares()
    {
        var curves = Polygon(0, 0, 10, 0, 10, 10, 0, 10);
        curves.AddRange(Polygon(20, 0, 30, 0, 30, 10, 20, 10));
        curves.Add(new Line(new Point3d(10, 5, 0), new Point3d(20, 5, 0)));
        AssertBoundaries(curves, Points(0, 0, 10, 0, 10, 10, 0, 10), Points(20, 0, 30, 0, 30, 10, 20, 10));
    }

    private static void AdjacentSquares()
    {
        var curves = Polygon(0, 0, 10, 0, 10, 10, 0, 10);
        curves.AddRange(Polygon(10, 0, 20, 0, 20, 10, 10, 10));
        AssertBoundaries(curves, Points(0, 0, 20, 0, 20, 10, 0, 10));
    }

    private static void OverlappingSquares()
    {
        var curves = Polygon(0, 0, 10, 0, 10, 10, 0, 10);
        curves.AddRange(Polygon(5, 5, 15, 5, 15, 15, 5, 15));
        AssertBoundaries(curves, Points(0, 0, 10, 0, 10, 5, 15, 5, 15, 15, 5, 15, 5, 10, 0, 10));
    }

    private static void InteriorBridge()
    {
        var curves = Polygon(0, 0, 20, 0, 20, 20, 0, 20);
        curves.AddRange(Polygon(5, 5, 15, 5, 15, 15, 5, 15));
        curves.Add(new Line(new Point3d(0, 10, 0), new Point3d(5, 10, 0)));
        AssertBoundaries(curves, Points(0, 0, 20, 0, 20, 20, 0, 20));
    }

    private static void LargeCoordinates()
    {
        foreach (double offset in new[] { 0.0, 1e8, -1e8, 1e9, -1e9 })
        {
            double[] xy = { offset, offset, offset + 1, offset, offset + 1, offset + 1, offset, offset + 1 };
            List<Point2d> points = Points(xy);
            string reason;
            Assert(BoundarySanitizer.IsValidSimpleBoundary(points, 1e-7, out reason), "Valid shifted square rejected: " + reason);
            Assert(Math.Abs(BoundarySanitizer.CalculateSignedArea(points) - 1) < 1e-12, "Shifted square has incorrect area.");
            AssertBoundaries(Polygon(xy), points);
            // Also exercise the public engine without pipeline normalization.
            var raw = BoundaryEngine.DiscretizeCurves(Polygon(xy));
            Assert(BoundaryEngine.FindAllOuterBoundaries(raw).Count == 1, "Raw engine lost a shifted boundary.");
            points.Reverse();
            Assert(Math.Abs(BoundarySanitizer.CalculateSignedArea(points) + 1) < 1e-12, "Clockwise area lost its sign.");
        }
    }

    private static void InvalidBoundaries()
    {
        string reason;
        Assert(!BoundarySanitizer.IsValidSimpleBoundary(Points(0, 0, 1, 0, 2, 0), 1e-7, out reason), "Collinear loop accepted.");
        Assert(!BoundarySanitizer.IsValidSimpleBoundary(Points(0, 0, 10, 10, 0, 10, 10, 0), 1e-7, out reason), "Crossing loop accepted.");
    }

    private static void NegativeNormalPolyline()
    {
        var source = new Polyline { Closed = true, Normal = new Vector3d(0, 0, -1), Elevation = 7 };
        List<Point2d> ocs = Points(100, 10, 110, 10, 110, 20, 100, 20);
        for (int i = 0; i < ocs.Count; i++) source.AddVertexAt(i, ocs[i], 0, 0, 0);
        AssertBoundaries(new List<Curve> { source }, Points(-100, 10, -110, 10, -110, 20, -100, 20));
        Assert(source.Normal.Z == -1 && source.Elevation == 7, "Discretization changed source properties.");
        for (int i = 0; i < ocs.Count; i++)
            Assert(source.GetPoint2dAt(i).GetDistanceTo(ocs[i]) == 0, "Discretization changed source vertices.");
    }

    private static void NegativeNormalBulge(double bulge, double minY, double maxY)
    {
        var source = new Polyline { Closed = true, Normal = new Vector3d(0, 0, -1) };
        source.AddVertexAt(0, new Point2d(100, 10), bulge, 0, 0);
        source.AddVertexAt(1, new Point2d(110, 10), 0, 0, 0);
        List<List<Point2d>> boundaries = BoundaryPipeline.Extract(new List<Curve> { source }).Boundaries;
        Assert(boundaries.Count == 1, "Bulged polyline lost its boundary.");
        List<Point2d> boundary = boundaries[0];
        Assert(Math.Abs(boundary.Min(p => p.X) + 110) < 1e-7 && Math.Abs(boundary.Max(p => p.X) + 100) < 1e-7,
            "Bulged polyline is mirrored in world X.");
        Assert(Math.Abs(boundary.Min(p => p.Y) - minY) < 1e-7 && Math.Abs(boundary.Max(p => p.Y) - maxY) < 1e-7,
            "Bulge direction was not reflected with the normal.");
        Assert(source.GetBulgeAt(0) == bulge, "Discretization changed the source bulge.");
    }

    private static void AssertBoundaries(List<Curve> curves, params List<Point2d>[] expected)
    {
        List<List<Point2d>> actual = BoundaryPipeline.Extract(curves).Boundaries;
        Assert(actual.Count == expected.Length, $"Expected {expected.Length} boundaries, got {actual.Count}.");
        var remaining = new List<List<Point2d>>(actual);
        foreach (List<Point2d> polygon in expected)
        {
            int match = remaining.FindIndex(candidate => candidate.Count == polygon.Count &&
                polygon.All(point => candidate.Any(p => p.GetDistanceTo(point) <= 1e-7)));
            Assert(match >= 0, "A boundary has missing or unexpected vertices.");
            Assert(BoundarySanitizer.CalculateSignedArea(remaining[match]) > 0, "Boundary orientation is not CCW.");
            remaining.RemoveAt(match);
        }
    }

    private static List<Curve> Polygon(params double[] xy)
    {
        List<Point2d> points = Points(xy);
        var curves = new List<Curve>();
        for (int i = 0; i < points.Count; i++)
        {
            Point2d a = points[i], b = points[(i + 1) % points.Count];
            curves.Add(new Line(new Point3d(a.X, a.Y, 0), new Point3d(b.X, b.Y, 0)));
        }
        return curves;
    }

    private static List<Point2d> Points(params double[] xy)
    {
        var points = new List<Point2d>();
        for (int i = 0; i < xy.Length; i += 2) points.Add(new Point2d(xy[i], xy[i + 1]));
        return points;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
