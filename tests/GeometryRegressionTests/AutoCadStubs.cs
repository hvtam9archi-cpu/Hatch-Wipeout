// Test-only substitutes for the value types and Curve members used by the linked
// algorithms. They do not simulate transactions, entity creation, or AutoCAD itself.
using System;
using System.Collections.Generic;

namespace Autodesk.AutoCAD.Geometry
{
    public struct Point2d
    {
        public double X { get; }
        public double Y { get; }
        public Point2d(double x, double y) { X = x; Y = y; }
        public double GetDistanceTo(Point2d other) => (this - other).Length;
        public static Vector2d operator -(Point2d a, Point2d b) => new Vector2d(a.X - b.X, a.Y - b.Y);
    }

    public struct Vector2d
    {
        public double X { get; }
        public double Y { get; }
        public double Length => Math.Sqrt(X * X + Y * Y);
        public Vector2d(double x, double y) { X = x; Y = y; }
    }

    public struct Point3d
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public Point3d(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    public struct Vector3d
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public static Vector3d ZAxis => new Vector3d(0, 0, 1);
        public Vector3d(double x, double y, double z) { X = x; Y = y; Z = z; }
    }
}

namespace Autodesk.AutoCAD.DatabaseServices
{
    using Autodesk.AutoCAD.Geometry;

    public abstract class Curve
    {
        public bool IsDisposed => false;
        public virtual double StartParam => throw new NotSupportedException();
        public virtual double EndParam => throw new NotSupportedException();
        public virtual Point3d GetPointAtParameter(double parameter) => throw new NotSupportedException();
    }

    public sealed class Line : Curve
    {
        public Point3d StartPoint { get; }
        public Point3d EndPoint { get; }
        public Line(Point3d start, Point3d end) { StartPoint = start; EndPoint = end; }
    }

    public sealed class Polyline : Curve
    {
        private readonly List<Point2d> points = new List<Point2d>();
        private readonly List<double> bulges = new List<double>();
        public bool Closed { get; set; }
        public double Elevation { get; set; }
        public Vector3d Normal { get; set; } = Vector3d.ZAxis;
        public int NumberOfVertices => points.Count;
        public void AddVertexAt(int index, Point2d point, double bulge, double startWidth, double endWidth)
        {
            points.Insert(index, point);
            bulges.Insert(index, bulge);
        }
        public Point2d GetPoint2dAt(int index) => points[index];
        public double GetBulgeAt(int index) => bulges[index];
        public Point3d GetPoint3dAt(int index)
        {
            // OCS for +/-Z: Autodesk's arbitrary-axis algorithm gives
            // X = world Y cross normal, Y = normal cross X.
            if (Normal.X != 0 || Normal.Y != 0 || Math.Abs(Normal.Z) != 1)
                throw new NotSupportedException("Only +/-Z normals are modeled by these tests.");
            Point2d point = points[index];
            return new Point3d(point.X * Normal.Z, point.Y, Elevation * Normal.Z);
        }
    }

    // These types allow the unmodified production discretizer to compile. Tests
    // below use lines and polylines; native Circle/Arc/Ellipse behavior is not modeled.
    public sealed class Circle : Curve
    {
        public Point3d Center => throw new NotSupportedException();
        public double Radius => throw new NotSupportedException();
    }

    public sealed class Arc : Curve
    {
        public Point3d Center => throw new NotSupportedException();
        public double Radius => throw new NotSupportedException();
        public double StartAngle => throw new NotSupportedException();
        public double EndAngle => throw new NotSupportedException();
        public Point3d StartPoint => throw new NotSupportedException();
        public Point3d EndPoint => throw new NotSupportedException();
    }

    public sealed class Ellipse : Curve
    {
        public Point3d Center => throw new NotSupportedException();
        public Vector3d MajorAxis => throw new NotSupportedException();
        public double RadiusRatio => throw new NotSupportedException();
    }
}
