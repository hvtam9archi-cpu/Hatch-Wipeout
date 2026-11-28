using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    /// <summary>
    /// Represents a 2D line segment after discretization of a curve.
    /// Stores start point (AX, AY) and end point (BX, BY) as flat doubles for performance.
    /// </summary>
    public struct Seg2d
    {
        /// <summary>Start point X coordinate.</summary>
        public readonly double AX;
        /// <summary>Start point Y coordinate.</summary>
        public readonly double AY;
        /// <summary>End point X coordinate.</summary>
        public readonly double BX;
        /// <summary>End point Y coordinate.</summary>
        public readonly double BY;

        /// <summary>
        /// Initializes a new 2D segment with raw coordinate values.
        /// </summary>
        public Seg2d(double ax, double ay, double bx, double by)
        {
            AX = ax; AY = ay; BX = bx; BY = by;
        }

        public Seg2d(Point2d a, Point2d b)
        {
            AX = a.X; AY = a.Y; BX = b.X; BY = b.Y;
        }

        /// <summary>Gets the squared length of this segment (avoids costly Math.Sqrt).</summary>
        public double LengthSquared
        {
            get
            {
                double dx = BX - AX, dy = BY - AY;
                return dx * dx + dy * dy;
            }
        }
    }

    /// <summary>
    /// Core boundary extraction engine implementing a 3-phase algorithm:
    /// <list type="number">
    ///   <item><description><b>Discretization</b> — Converts all Curve entities into straight segments (adaptive segment count).</description></item>
    ///   <item><description><b>Fragmentation</b> — Finds all intersection points (cross + T-junction) using a bounded Spatial Grid, then splits segments at those points.</description></item>
    ///   <item><description><b>Boundary Walk</b> — Traces the outermost boundary face using (k+1) rule on sorted adjacency — always follows the RIGHT face (outer boundary).</description></item>
    /// </list>
    /// </summary>
    public static class BoundaryEngine
    {
        private const double Tol = 1e-6;
        private const double TolSq = Tol * Tol;

        /// <summary>
        /// Cache vector, độ dài và bounding box để mỗi cặp candidate không phải
        /// tính lại cùng một dữ liệu nhiều lần.
        /// </summary>
        private struct SegmentData
        {
            public readonly Seg2d Segment;
            public readonly double DX;
            public readonly double DY;
            public readonly double LengthSquared;
            public readonly double MinX;
            public readonly double MinY;
            public readonly double MaxX;
            public readonly double MaxY;

            public SegmentData(Seg2d segment)
            {
                Segment = segment;
                DX = segment.BX - segment.AX;
                DY = segment.BY - segment.AY;
                LengthSquared = DX * DX + DY * DY;
                MinX = Math.Min(segment.AX, segment.BX);
                MinY = Math.Min(segment.AY, segment.BY);
                MaxX = Math.Max(segment.AX, segment.BX);
                MaxY = Math.Max(segment.AY, segment.BY);
            }
        }

        private struct Edge
        {
            public readonly int A;
            public readonly int B;

            public Edge(int a, int b)
            {
                A = a;
                B = b;
            }
        }

        // ── Adaptive Segmentation Parameters ──
        private const int DefaultSegments = 60;    // Fallback cho generic curves
        private const double MaxDeviation = 0.5;   // drawing units — sai số mục tiêu chord-to-arc
        private const int MinSegments = 8;
        private const int MaxSegments = 16384;     // Safety cap cho geometry cực lớn/bất thường

        /// <summary>
        /// Tính số segment tối ưu dựa trên chiều dài cung và bán kính cong.
        /// Mục tiêu giữ sai số giữa chord và arc không vượt quá MaxDeviation.
        /// Dùng công thức sagitta chính xác:
        /// maxAngle = 2 × acos(1 - maxDeviation / radius).
        /// MaxSegments là giới hạn an toàn, nên geometry cực lớn có thể chỉ đạt best-effort.
        /// </summary>
        private static int CalculateSegmentCount(double arcLength, double radius)
        {
            if (radius < Tol || arcLength < Tol) return MinSegments;

            double ratio = MaxDeviation / radius;
            double cosValue = Math.Max(-1.0, Math.Min(1.0, 1.0 - ratio));
            double maxAngle = 2.0 * Math.Acos(cosValue);

            // Tránh mất chính xác số thực khi radius rất lớn so với MaxDeviation.
            if (maxAngle < 1e-12)
                maxAngle = 2.0 * Math.Sqrt(2.0 * ratio);
            if (maxAngle < 1e-12 || double.IsNaN(maxAngle))
                return MaxSegments;

            double sweep = arcLength / radius;
            double required = Math.Ceiling(Math.Abs(sweep) / maxAngle);
            if (double.IsNaN(required) || double.IsInfinity(required) ||
                required >= MaxSegments)
                return MaxSegments;

            return Math.Max(MinSegments, (int)required);
        }

        // ════════════════════════════════════════════════════════════════
        //  GIAI ĐOẠN 1: DISCRETIZATION
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Chuyển toàn bộ danh sách Curve (đã flatten về mặt phẳng XY) thành các đoạn thẳng.
        /// Mỗi đường cong được chia thành số đoạn thẳng adaptive dựa trên kích thước thực tế.
        /// </summary>
        public static List<Seg2d> DiscretizeCurves(List<Curve> curves)
        {
            // 4 segment/curve phù hợp hơn cho block thiên về Line/Polyline và tránh
            // reserve gấp 60 lần khi phần lớn curve chỉ sinh một segment.
            int initialCapacity = curves.Count <= int.MaxValue / 4
                ? Math.Max(curves.Count * 4, 16)
                : curves.Count;
            var result = new List<Seg2d>(initialCapacity);
            foreach (var c in curves)
            {
                if (c == null || c.IsDisposed) continue;
                try { DiscretizeSingle(c, result); }
                catch (System.Exception ex) { Debug.WriteLine($"[TH Tools] Discretize error: {ex.Message}"); }
            }
            return result;
        }

        private static void DiscretizeSingle(Curve curve, List<Seg2d> output)
        {
            if (curve is Line ln)
                DiscretizeLine(ln, output);
            else if (curve is Polyline pl)
                DiscretizePolyline(pl, output);
            else if (curve is Circle ci)
                DiscretizeCircle(ci, output);
            else if (curve is Arc ar)
                DiscretizeArcEntity(ar, output);
            else if (curve is Ellipse el)
                DiscretizeEllipse(el, output);
            else
                DiscretizeGeneric(curve, output);
        }

        private static void DiscretizeLine(Line ln, List<Seg2d> output)
        {
            double dx = ln.EndPoint.X - ln.StartPoint.X;
            double dy = ln.EndPoint.Y - ln.StartPoint.Y;
            if (dx * dx + dy * dy < TolSq) return;
            output.Add(new Seg2d(ln.StartPoint.X, ln.StartPoint.Y,
                                  ln.EndPoint.X, ln.EndPoint.Y));
        }

        private static void DiscretizePolyline(Polyline pl, List<Seg2d> output)
        {
            int n = pl.NumberOfVertices;
            if (n < 2) return;
            int limit = pl.Closed ? n : n - 1;
            bool reverseBulges = pl.Normal.Z < 0;

            for (int i = 0; i < limit; i++)
            {
                int j = (i + 1) % n;
                // GetPoint2dAt trả về OCS. O2W cũng nhận polyline có normal -Z,
                // nên lấy WCS trước khi chiếu XY và đảo chiều cung khi phản chiếu.
                Point3d worldA = pl.GetPoint3dAt(i);
                Point3d worldB = pl.GetPoint3dAt(j);
                var a = new Point2d(worldA.X, worldA.Y);
                var b = new Point2d(worldB.X, worldB.Y);
                double bulge = pl.GetBulgeAt(i);
                if (reverseBulges) bulge = -bulge;

                if (Math.Abs(bulge) < Tol)
                {
                    double ddx = b.X - a.X, ddy = b.Y - a.Y;
                    if (ddx * ddx + ddy * ddy >= TolSq)
                        output.Add(new Seg2d(a, b));
                }
                else
                {
                    SubdivideArc(a.X, a.Y, b.X, b.Y, bulge, output);
                }
            }
        }

        /// <summary>
        /// Chia cung tròn (xác định bởi 2 endpoint + bulge) thành các đoạn thẳng.
        /// Số lượng đoạn được tính adaptive dựa trên bán kính và chiều dài cung.
        /// </summary>
        private static void SubdivideArc(double x1, double y1, double x2, double y2,
                                          double bulge, List<Seg2d> output)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord < Tol) return;

            double theta = 4.0 * Math.Atan(Math.Abs(bulge));
            double halfSin = Math.Sin(theta * 0.5);
            if (Math.Abs(halfSin) < Tol) return;

            double r = chord / (2.0 * halfSin);
            double mx = (x1 + x2) * 0.5, my = (y1 + y2) * 0.5;
            double nx = -dy / chord, ny = dx / chord;
            double d = r * Math.Cos(theta * 0.5);

            double cx, cy;
            if (bulge > 0) { cx = mx + d * nx; cy = my + d * ny; }
            else            { cx = mx - d * nx; cy = my - d * ny; }

            double sa = Math.Atan2(y1 - cy, x1 - cx);
            double ea = Math.Atan2(y2 - cy, x2 - cx);
            double sweep = ea - sa;
            if (bulge > 0) { if (sweep <= Tol) sweep += Math.PI * 2; }
            else            { if (sweep >= -Tol) sweep -= Math.PI * 2; }

            // Adaptive segment count dựa trên arc length và radius
            int segCount = CalculateSegmentCount(r * Math.Abs(sweep), r);
            double angleStep = sweep / segCount;

            double px = x1, py = y1;
            for (int k = 1; k <= segCount; k++)
            {
                double qx, qy;
                if (k == segCount)
                {
                    // Giữ endpoint gốc tuyệt đối để các curve nối nhau vẫn snap chính xác.
                    qx = x2;
                    qy = y2;
                }
                else
                {
                    double a = sa + angleStep * k;
                    qx = cx + r * Math.Cos(a);
                    qy = cy + r * Math.Sin(a);
                }
                output.Add(new Seg2d(px, py, qx, qy));
                px = qx; py = qy;
            }
        }

        private static void DiscretizeCircle(Circle ci, List<Seg2d> output)
        {
            double cx = ci.Center.X, cy = ci.Center.Y, r = ci.Radius;
            int segCount = CalculateSegmentCount(2.0 * Math.PI * r, r);
            double angleStep = Math.PI * 2.0 / segCount;
            double px = cx + r, py = cy;
            for (int k = 1; k <= segCount; k++)
            {
                double qx, qy;
                if (k == segCount)
                {
                    qx = cx + r;
                    qy = cy;
                }
                else
                {
                    double a = angleStep * k;
                    qx = cx + r * Math.Cos(a);
                    qy = cy + r * Math.Sin(a);
                }
                output.Add(new Seg2d(px, py, qx, qy));
                px = qx; py = qy;
            }
        }

        private static void DiscretizeArcEntity(Arc arc, List<Seg2d> output)
        {
            double cx = arc.Center.X, cy = arc.Center.Y, r = arc.Radius;
            double sa = arc.StartAngle, ea = arc.EndAngle;
            double sweep = ea - sa;
            if (sweep <= 0) sweep += Math.PI * 2;

            int segCount = CalculateSegmentCount(r * sweep, r);
            double angleStep = sweep / segCount;

            double px = arc.StartPoint.X, py = arc.StartPoint.Y;
            for (int k = 1; k <= segCount; k++)
            {
                double qx, qy;
                if (k == segCount)
                {
                    qx = arc.EndPoint.X;
                    qy = arc.EndPoint.Y;
                }
                else
                {
                    double a = sa + angleStep * k;
                    qx = cx + r * Math.Cos(a);
                    qy = cy + r * Math.Sin(a);
                }
                output.Add(new Seg2d(px, py, qx, qy));
                px = qx; py = qy;
            }
        }

        private static void DiscretizeEllipse(Ellipse el, List<Seg2d> output)
        {
            double ccx = el.Center.X, ccy = el.Center.Y;
            var maj = el.MajorAxis;
            double semiA = maj.Length;
            if (semiA < Tol) return;
            double semiB = semiA * el.RadiusRatio;

            // Trục chính (unit)
            double ux = maj.X / semiA, uy = maj.Y / semiA;
            // Trục phụ vuông góc
            double vx = -uy, vy = ux;

            double sp = el.StartParam, ep = el.EndParam;
            double range = ep - sp;
            if (Math.Abs(range) < Tol) return;

            // Cận bảo thủ: tốc độ tham số tối đa = bán trục lớn; bán kính cong
            // nhỏ nhất của ellipse = b²/a. Cách này tránh thiếu segment ở ellipse dẹt.
            double majorRadius = Math.Max(semiA, semiB);
            double minorRadius = Math.Min(semiA, semiB);
            if (minorRadius < Tol) return;
            double maxArcLength = majorRadius * Math.Abs(range);
            double minCurvatureRadius = minorRadius * minorRadius / majorRadius;
            int segCount = CalculateSegmentCount(maxArcLength, minCurvatureRadius);
            double parameterStep = range / segCount;

            double px = 0, py = 0;
            for (int k = 0; k <= segCount; k++)
            {
                double t = k == segCount ? ep : sp + parameterStep * k;
                double lx = semiA * Math.Cos(t), ly = semiB * Math.Sin(t);
                double qx = ccx + lx * ux + ly * vx;
                double qy = ccy + lx * uy + ly * vy;
                if (k > 0) output.Add(new Seg2d(px, py, qx, qy));
                px = qx; py = qy;
            }
        }

        /// <summary>
        /// Fallback cho Spline và các loại Curve khác: dùng GetPointAtParameter chia đều.
        /// Giữ DefaultSegments vì không thể ước lượng bán kính cong chính xác.
        /// </summary>
        private static void DiscretizeGeneric(Curve curve, List<Seg2d> output)
        {
            try
            {
                double sp = curve.StartParam, ep = curve.EndParam;
                double range = ep - sp;
                if (Math.Abs(range) < Tol) return;
                double parameterStep = range / DefaultSegments;

                double px = 0, py = 0;
                for (int k = 0; k <= DefaultSegments; k++)
                {
                    double param = k == DefaultSegments ? ep : sp + parameterStep * k;
                    var pt = curve.GetPointAtParameter(param);
                    if (k > 0) output.Add(new Seg2d(px, py, pt.X, pt.Y));
                    px = pt.X; py = pt.Y;
                }
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine($"[TH Tools] DiscretizeGeneric error: {ex.Message}");
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  GIAI ĐOẠN 2: FRAGMENTATION (Spatial Grid tối ưu)
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Finds all intersection points between segment pairs (cross + T-intersection)
        /// and splits segments at those points.
        /// Uses a bounded Spatial Grid; oversized segment boxes fall back to safe pair checks.
        /// Precompute vector/AABB cho từng segment; split list chỉ được tạo khi cần.
        /// </summary>
        /// <param name="segs">Input segments (from discretization phase).</param>
        /// <returns>Fragmented segments — all original segments split at intersection points.</returns>
        public static List<Seg2d> FragmentAtIntersections(List<Seg2d> segs)
        {
            int n = segs.Count;
            if (n < 2) return new List<Seg2d>(segs);

            var segmentData = new SegmentData[n];
            for (int i = 0; i < n; i++)
                segmentData[i] = new SegmentData(segs[i]);

            var grid = new SpatialGrid(segmentData);
            // Mảng lookup O(1), nhưng List chỉ allocate cho segment thực sự có split.
            var splits = new List<double>[n];

            for (int i = 0; i < n; i++)
            {
                foreach (int j in grid.GetCandidates(i))
                {
                    if (j <= i) continue;

                    ref SegmentData first = ref segmentData[i];
                    ref SegmentData second = ref segmentData[j];
                    if (!BoundsOverlap(ref first, ref second)) continue;

                    // Pass 1: Cross intersection (cả t và s đều nằm trong segment)
                    double ti, tj;
                    if (CrossIntersect(ref first, ref second, out ti, out tj))
                    {
                        GetOrCreateSplitList(splits, i).Add(ti);
                        GetOrCreateSplitList(splits, j).Add(tj);
                        continue; // Giao cắt nội bộ không thể đồng thời là T-junction.
                    }

                    // Pass 2: T-intersection (endpoint của segment này nằm trên interior segment kia)
                    PointOnInterior(second.Segment.AX, second.Segment.AY, ref first, splits, i);
                    PointOnInterior(second.Segment.BX, second.Segment.BY, ref first, splits, i);
                    PointOnInterior(first.Segment.AX, first.Segment.AY, ref second, splits, j);
                    PointOnInterior(first.Segment.BX, first.Segment.BY, ref second, splits, j);
                }
            }

            // Chặt từng segment tại các điểm giao
            int initialCapacity = n <= int.MaxValue / 2 ? n * 2 : n;
            var result = new List<Seg2d>(initialCapacity);
            for (int i = 0; i < n; i++)
            {
                List<double> sl = splits[i];
                if (sl == null) { result.Add(segs[i]); continue; }
                sl.Sort();
                SplitSegment(ref segmentData[i], sl, result);
            }
            return result;
        }

        /// <summary>Helper: lấy hoặc tạo mới List split cho segment index.</summary>
        private static List<double> GetOrCreateSplitList(List<double>[] splits, int idx)
        {
            var list = splits[idx];
            if (list == null)
            {
                list = new List<double>(4);
                splits[idx] = list;
            }
            return list;
        }

        private static bool BoundsOverlap(ref SegmentData first, ref SegmentData second)
        {
            return first.MaxX + Tol >= second.MinX && second.MaxX + Tol >= first.MinX &&
                   first.MaxY + Tol >= second.MinY && second.MaxY + Tol >= first.MinY;
        }

        /// <summary>Tìm giao điểm nội bộ (cả t và s nằm trong (0,1)).</summary>
        private static bool CrossIntersect(
            ref SegmentData first, ref SegmentData second, out double t, out double s)
        {
            t = s = 0;
            double denom = first.DX * second.DY - first.DY * second.DX;

            // Bình phương hai vế để bỏ Math.Sqrt nhưng giữ nguyên ngưỡng song song.
            if (denom * denom < TolSq * first.LengthSquared * second.LengthSquared)
                return false;

            double ox = second.Segment.AX - first.Segment.AX;
            double oy = second.Segment.AY - first.Segment.AY;
            t = (ox * second.DY - oy * second.DX) / denom;
            s = (ox * first.DY - oy * first.DX) / denom;
            return t > Tol && t < 1 - Tol && s > Tol && s < 1 - Tol;
        }

        /// <summary>Kiểm tra điểm (px,py) có nằm trên phần nội bộ của segment không → thêm split.</summary>
        private static void PointOnInterior(double px, double py, ref SegmentData data,
            List<double>[] splits, int segIdx)
        {
            if (data.LengthSquared < TolSq ||
                px < data.MinX - Tol || px > data.MaxX + Tol ||
                py < data.MinY - Tol || py > data.MaxY + Tol)
                return;

            double ox = px - data.Segment.AX;
            double oy = py - data.Segment.AY;
            double t = (ox * data.DX + oy * data.DY) / data.LengthSquared;
            if (t <= Tol || t >= 1.0 - Tol) return;

            double cross = ox * data.DY - oy * data.DX;
            if (cross * cross > TolSq * data.LengthSquared) return;

            GetOrCreateSplitList(splits, segIdx).Add(t);
        }

        /// <summary>Chặt segment thành nhiều sub-segment tại các giá trị t đã sắp xếp.</summary>
        private static void SplitSegment(
            ref SegmentData data, List<double> ts, List<Seg2d> output)
        {
            double previous = 0.0;
            foreach (double t in ts)
            {
                if (t - previous <= Tol) continue;
                AddSubSegment(ref data, previous, t, output);
                previous = t;
            }

            if (1.0 - previous >= Tol)
                AddSubSegment(ref data, previous, 1.0, output);
        }

        private static void AddSubSegment(
            ref SegmentData data, double t0, double t1, List<Seg2d> output)
        {
            output.Add(new Seg2d(
                data.Segment.AX + t0 * data.DX,
                data.Segment.AY + t0 * data.DY,
                data.Segment.AX + t1 * data.DX,
                data.Segment.AY + t1 * data.DY));
        }

        // ════════════════════════════════════════════════════════════════
        //  GIAI ĐOẠN 3: BOUNDARY EXTRACTION (Outer Face Walking)
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Finds all outer boundaries from a list of fragmented segments.
        /// Each connected component produces closed CCW loops, splitting at shared vertices.
        /// Pipeline: Snap vertex → Dedup edges → Prune dangling (degree-1) → Sort adjacency by angle
        /// → Build O(1) adjLookup → Walk outer face (k+1 rule).
        /// </summary>
        /// <param name="segments">Fragmented segments from <see cref="FragmentAtIntersections"/>.</param>
        /// <returns>List of closed boundary loops (each loop is a CCW list of Point2d).</returns>
        public static List<List<Point2d>> FindAllOuterBoundaries(List<Seg2d> segments)
        {
            if (segments.Count == 0) return new List<List<Point2d>>();

            // Bước 1: Snap vertex — gộp các điểm gần nhau
            int expectedVertices = segments.Count <= int.MaxValue / 2
                ? segments.Count * 2
                : segments.Count;
            var vm = new VertexMap(Tol, expectedVertices);
            var edgeSet = new HashSet<long>();
            var uniqueEdges = new List<Edge>(segments.Count);
            foreach (var seg in segments)
            {
                if (seg.LengthSquared < TolSq) continue;
                int vi = vm.GetOrAdd(seg.AX, seg.AY);
                int vj = vm.GetOrAdd(seg.BX, seg.BY);
                if (vi == vj) continue;

                int a = Math.Min(vi, vj), b = Math.Max(vi, vj);
                if (edgeSet.Add(((long)a << 32) | (uint)b))
                    uniqueEdges.Add(new Edge(vi, vj));
            }

            int vc = vm.Count;
            if (vc < 3 || uniqueEdges.Count < 3) return new List<List<Point2d>>();

            // Bước 2: Build adjacency với capacity chính xác để tránh List resize.
            var degrees = new int[vc];
            foreach (var edge in uniqueEdges)
            {
                degrees[edge.A]++;
                degrees[edge.B]++;
            }

            var adj = new List<int>[vc];
            for (int i = 0; i < vc; i++) adj[i] = new List<int>(degrees[i]);
            foreach (var edge in uniqueEdges)
            {
                adj[edge.A].Add(edge.B);
                adj[edge.B].Add(edge.A);
            }

            // Bước 3: Prune dangling edges (degree=1) lặp đi lặp lại
            var pruneQueue = new Queue<int>();
            for (int v = 0; v < vc; v++)
                if (adj[v].Count == 1) pruneQueue.Enqueue(v);
            while (pruneQueue.Count > 0)
            {
                int v = pruneQueue.Dequeue();
                if (adj[v].Count != 1) continue;
                int nb = adj[v][0];
                adj[v].Clear();
                adj[nb].Remove(v);
                if (adj[nb].Count == 1) pruneQueue.Enqueue(nb);
            }

            // Bước 4: Sort adjacency by angle (cần cho boundary walking)
            double[] pts = vm.GetAllPoints(); // flat array: [x0,y0, x1,y1, ...]
            for (int v = 0; v < vc; v++)
            {
                if (adj[v].Count < 2) continue;
                double vx = pts[v * 2], vy = pts[v * 2 + 1];
                adj[v].Sort((a, b) =>
                {
                    double angA = Math.Atan2(pts[a * 2 + 1] - vy, pts[a * 2] - vx);
                    double angB = Math.Atan2(pts[b * 2 + 1] - vy, pts[b * 2] - vx);
                    return angA.CompareTo(angB);
                });
            }

            // Bước 5: Build O(1) lookup cho WalkOuterFace — tránh O(degree) IndexOf.
            int directedEdgeCount = 0;
            for (int v = 0; v < vc; v++) directedEdgeCount += adj[v].Count;
            var adjLookup = new Dictionary<long, int>(directedEdgeCount);
            for (int v = 0; v < vc; v++)
                for (int k = 0; k < adj[v].Count; k++)
                    adjLookup[((long)v << 32) | (uint)adj[v][k]] = k;

            // Bước 6: Duyệt từng component, đồng thời tìm đỉnh trái nhất và walk.
            // Không lưu List<List<int>> trung gian và không quét toàn graph cho mỗi loop.
            var visited = new bool[vc];
            var stack = new Stack<int>();
            var boundaries = new List<List<Point2d>>();
            int maxWalkSteps = directedEdgeCount > int.MaxValue / 2
                ? int.MaxValue
                : Math.Max(directedEdgeCount * 2, 200);

            for (int v = 0; v < vc; v++)
            {
                if (visited[v] || adj[v].Count < 2) continue;

                int componentSize = 0;
                int startVertex = v;
                double startX = pts[v * 2], startY = pts[v * 2 + 1];
                stack.Clear();
                stack.Push(v);
                visited[v] = true;

                while (stack.Count > 0)
                {
                    int u = stack.Pop();
                    if (adj[u].Count < 2) continue;
                    componentSize++;

                    double ux = pts[u * 2], uy = pts[u * 2 + 1];
                    if (ux < startX - Tol ||
                        (Math.Abs(ux - startX) < Tol && uy < startY - Tol))
                    {
                        startVertex = u;
                        startX = ux;
                        startY = uy;
                    }

                    foreach (int w in adj[u])
                        if (!visited[w]) { visited[w] = true; stack.Push(w); }
                }
                if (componentSize < 3 || adj[startVertex].Count < 2) continue;

                // Cạnh khởi đầu: góc nhỏ nhất (hướng xuống-phải nhất) từ đỉnh trái nhất
                int firstNext = adj[startVertex][0];

                var loop = WalkOuterFace(
                    startVertex, firstNext, adj, adjLookup, maxWalkSteps);
                if (loop == null || loop.Count < 3) continue;

                // Outer face có thể đi qua cùng một đỉnh nhiều lần (các vùng
                // chạm nhau hoặc nối bằng bridge). Tách thành các vòng đơn.
                foreach (List<int> simpleLoop in SplitBoundaryWalk(loop))
                {
                    var boundary = new List<Point2d>(simpleLoop.Count);
                    foreach (int loopVertex in simpleLoop)
                        boundary.Add(new Point2d(
                            pts[loopVertex * 2], pts[loopVertex * 2 + 1]));

                    double area = BoundarySanitizer.CalculateSignedArea(boundary);
                    if (Math.Abs(area) < Tol) continue;
                    if (area < 0) boundary.Reverse();

                    boundaries.Add(boundary);
                }
            }

            return boundaries;
        }

        /// <summary>
        /// Truy vết mặt ngoài (outer face) từ đỉnh bắt đầu.
        /// Sử dụng quy tắc (k+1): tại mỗi đỉnh, chọn cạnh kế tiếp theo chiều ngược kim đồng hồ
        /// trong danh sách adjacency đã sort theo góc → luôn đi theo mặt PHẢI (outer face).
        /// Tối ưu: dùng adjLookup O(1) thay vì IndexOf O(degree).
        /// </summary>
        private static List<int> WalkOuterFace(int startV, int firstNext,
                                                List<int>[] adj,
                                                Dictionary<long, int> adjLookup,
                                                int maxSteps)
        {
            var path = new List<int> { startV };
            int prev = startV, curr = firstNext;

            for (int step = 0; step < maxSteps; step++)
            {
                path.Add(curr);

                var nb = adj[curr];
                if (nb.Count < 2) return null; // Dead-end (không nên xảy ra sau pruning)

                // O(1) lookup thay vì O(degree) IndexOf
                long lookupKey = ((long)curr << 32) | (uint)prev;
                int k;
                if (!adjLookup.TryGetValue(lookupKey, out k)) return null; // Lỗi đồ thị

                // Quy tắc (k+1): cạnh kế tiếp trong sorted list = mặt phải = outer face
                int next = nb[(k + 1) % nb.Count];

                // Chỉ kết thúc khi quay lại cạnh có hướng ban đầu. startV có
                // thể là điểm chung của nhiều vùng và xuất hiện giữa outer walk.
                if (curr == startV && next == firstNext)
                {
                    path.RemoveAt(path.Count - 1);
                    return path;
                }

                prev = curr;
                curr = next;
            }
            return null; // Vượt quá giới hạn bước
        }

        private static IEnumerable<List<int>> SplitBoundaryWalk(List<int> walk)
        {
            var path = new List<int>();
            var positions = new Dictionary<int, int>();
            for (int i = 0; i <= walk.Count; i++)
            {
                int vertex = walk[i % walk.Count];
                int previousIndex;
                if (positions.TryGetValue(vertex, out previousIndex))
                {
                    int count = path.Count - previousIndex;
                    if (count >= 3) yield return path.GetRange(previousIndex, count);

                    // Vòng hai cạnh là bridge đi và về, không tạo diện tích.
                    for (int j = path.Count - 1; j > previousIndex; j--)
                    {
                        positions.Remove(path[j]);
                        path.RemoveAt(j);
                    }
                }
                else
                {
                    positions.Add(vertex, path.Count);
                    path.Add(vertex);
                }
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  HELPER CLASSES
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Khóa ô lưới dùng tọa độ 64-bit. VertexMap trước đây dùng int nên bị
        /// overflow từ khoảng ±6.400 drawing units khi tolerance = 1e-6.
        /// </summary>
        private struct GridCell : IEquatable<GridCell>
        {
            public readonly long X;
            public readonly long Y;

            public GridCell(long x, long y)
            {
                X = x;
                Y = y;
            }

            public bool Equals(GridCell other) => X == other.X && Y == other.Y;
            public override bool Equals(object obj) => obj is GridCell other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hx = (int)(X ^ (X >> 32));
                    int hy = (int)(Y ^ (Y >> 32));
                    return (hx * 397) ^ hy;
                }
            }
        }

        private static long ToCellIndex(double value, double cellSize)
        {
            double scaled = Math.Floor(value / cellSize);
            if (double.IsNaN(scaled)) return 0;
            if (scaled <= long.MinValue) return long.MinValue;
            if (scaled >= long.MaxValue) return long.MaxValue;
            return (long)scaled;
        }

        private static long OffsetCellIndex(long value, int delta)
        {
            if (delta < 0 && value == long.MinValue) return long.MinValue;
            if (delta > 0 && value == long.MaxValue) return long.MaxValue;
            return value + delta;
        }

        /// <summary>
        /// Bản đồ vertex: gộp các điểm gần nhau (trong tolerance) thành cùng một index.
        /// Sử dụng spatial hash grid cho tra cứu O(1) trung bình.
        /// </summary>
        private class VertexMap
        {
            private readonly double tolSq, cell;
            private readonly Dictionary<GridCell, List<int>> grid;
            private readonly List<double> coords; // flat: [x0,y0, x1,y1, ...]

            public VertexMap(double tolerance, int expectedVertices)
            {
                tolSq = tolerance * tolerance;
                cell = tolerance * 3;
                int capacity = Math.Max(expectedVertices, 0);
                grid = new Dictionary<GridCell, List<int>>(capacity);
                int coordinateCapacity = capacity <= int.MaxValue / 2
                    ? capacity * 2
                    : capacity;
                coords = new List<double>(coordinateCapacity);
            }

            public int Count => coords.Count / 2;

            public int GetOrAdd(double x, double y)
            {
                long cx = ToCellIndex(x, cell);
                long cy = ToCellIndex(y, cell);

                // Kiểm tra 9 ô lân cận
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var key = new GridCell(
                            OffsetCellIndex(cx, dx), OffsetCellIndex(cy, dy));
                        if (grid.TryGetValue(key, out var list))
                            foreach (int idx in list)
                            {
                                double ex = coords[idx * 2] - x;
                                double ey = coords[idx * 2 + 1] - y;
                                if (ex * ex + ey * ey <= tolSq) return idx;
                            }
                    }

                // Thêm vertex mới
                int ni = coords.Count / 2;
                coords.Add(x); coords.Add(y);
                var ck = new GridCell(cx, cy);
                if (!grid.TryGetValue(ck, out var cl)) { cl = new List<int>(); grid[ck] = cl; }
                cl.Add(ni);
                return ni;
            }

            /// <summary>Trả về mảng phẳng [x0,y0, x1,y1, ...]. Truy cập: pts[i*2]=X, pts[i*2+1]=Y.</summary>
            public double[] GetAllPoints() => coords.ToArray();
        }

        /// <summary>
        /// Spatial Grid tăng tốc tìm giao điểm trong trường hợp thông thường.
        /// Segment phủ quá nhiều ô dùng fallback pair checks để tránh bùng nổ bộ nhớ.
        /// Tối ưu: reusable HashSet + List tránh allocate mỗi lần gọi GetCandidates.
        /// </summary>
        private class SpatialGrid
        {
            private const long MaxCellsPerSegment = 4096;

            private readonly Dictionary<GridCell, List<int>> cells;
            private readonly double cellSize, ox, oy;
            private readonly SegmentData[] segments;
            private readonly bool[] largeSegmentFlags;
            private readonly List<int> largeSegments = new List<int>();

            // Generation marks thay HashSet<int>: O(1), không hashing/allocate mỗi lần gọi.
            private readonly int[] candidateMarks;
            private int currentCandidateMark;
            private readonly List<int> _reusableCandidates = new List<int>();

            public SpatialGrid(SegmentData[] segmentData)
            {
                segments = segmentData;
                cells = new Dictionary<GridCell, List<int>>();
                largeSegmentFlags = new bool[segments.Length];
                candidateMarks = new int[segments.Length];

                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                foreach (var data in segments)
                {
                    if (data.MinX < minX) minX = data.MinX;
                    if (data.MinY < minY) minY = data.MinY;
                    if (data.MaxX > maxX) maxX = data.MaxX;
                    if (data.MaxY > maxY) maxY = data.MaxY;
                }

                ox = minX; oy = minY;
                double width = Math.Max(maxX - minX, 0);
                double height = Math.Max(maxY - minY, 0);
                double dominantSpan = Math.Max(width, height);
                double targetCellsPerAxis = Math.Sqrt(Math.Max(segments.Length, 1));

                // Dựa vào trục dài nhất thay vì diện tích để bbox phẳng/đồng tuyến
                // không làm cellSize tụt xuống 1e-4 và sinh hàng triệu ô.
                double sizeFromExtent = dominantSpan / Math.Max(targetCellsPerAxis, 1.0);
                cellSize = Math.Max(sizeFromExtent, Tol * 100);

                for (int i = 0; i < segments.Length; i++) Insert(i, ref segments[i]);
            }

            private void Insert(int idx, ref SegmentData data)
            {
                long x0 = CellIdx(data.MinX - ox);
                long y0 = CellIdx(data.MinY - oy);
                long x1 = CellIdx(data.MaxX - ox);
                long y1 = CellIdx(data.MaxY - oy);

                if (ExceedsCellLimit(x0, y0, x1, y1))
                {
                    largeSegmentFlags[idx] = true;
                    largeSegments.Add(idx);
                    return;
                }

                for (long cx = x0; ; cx++)
                {
                    for (long cy = y0; ; cy++)
                    {
                        var k = new GridCell(cx, cy);
                        if (!cells.TryGetValue(k, out var l)) { l = new List<int>(); cells[k] = l; }
                        l.Add(idx);
                        if (cy == y1) break;
                    }
                    if (cx == x1) break;
                }
            }

            private long CellIdx(double v) => ToCellIndex(v, cellSize);

            private static bool ExceedsCellLimit(
                long x0, long y0, long x1, long y1)
            {
                if (x1 < x0 || y1 < y0) return true;

                double spanX = (double)x1 - x0 + 1.0;
                double spanY = (double)y1 - y0 + 1.0;
                if (spanX <= 0 || spanY <= 0 ||
                    spanX > MaxCellsPerSegment || spanY > MaxCellsPerSegment)
                    return true;

                return spanX * spanY > MaxCellsPerSegment;
            }

            /// <summary>
            /// Trả về danh sách candidate (reusable) — caller PHẢI consume trước khi gọi lại.
            /// </summary>
            public List<int> GetCandidates(int idx)
            {
                _reusableCandidates.Clear();
                BeginCandidateGeneration();

                if (largeSegmentFlags[idx])
                {
                    for (int j = 0; j < segments.Length; j++)
                        if (j != idx)
                            _reusableCandidates.Add(j);
                    return _reusableCandidates;
                }

                SegmentData data = segments[idx];
                long x0 = CellIdx(data.MinX - ox);
                long y0 = CellIdx(data.MinY - oy);
                long x1 = CellIdx(data.MaxX - ox);
                long y1 = CellIdx(data.MaxY - oy);
                for (long cx = x0; ; cx++)
                {
                    for (long cy = y0; ; cy++)
                    {
                        var k = new GridCell(cx, cy);
                        if (cells.TryGetValue(k, out var l))
                            foreach (int j in l)
                                if (j != idx && MarkCandidate(j))
                                    _reusableCandidates.Add(j);
                        if (cy == y1) break;
                    }
                    if (cx == x1) break;
                }

                // Segment có bbox quá lớn không được insert vào grid; luôn thêm chúng
                // vào candidate để không bỏ sót giao điểm.
                foreach (int j in largeSegments)
                    if (j != idx && MarkCandidate(j))
                        _reusableCandidates.Add(j);

                return _reusableCandidates;
            }

            private void BeginCandidateGeneration()
            {
                if (currentCandidateMark == int.MaxValue)
                {
                    Array.Clear(candidateMarks, 0, candidateMarks.Length);
                    currentCandidateMark = 1;
                }
                else
                {
                    currentCandidateMark++;
                }
            }

            private bool MarkCandidate(int idx)
            {
                if (candidateMarks[idx] == currentCandidateMark) return false;
                candidateMarks[idx] = currentCandidateMark;
                return true;
            }
        }
    }
}
