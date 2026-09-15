using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    internal static class DirectWipeoutLogic
    {
        public static int Execute(
            Database database, Transaction transaction, Editor editor,
            ObjectId[] sourceIds, bool eraseSources)
        {
            var owner = transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite) as BlockTableRecord;
            if (owner == null) throw new InvalidOperationException("Không thể mở current space để ghi.");

            int createdCount = 0;
            foreach (ObjectId sourceId in sourceIds)
            {
                if (BlockGeometryHelper.IsUserBreak())
                    throw new OperationCanceledException("Người dùng đã hủy lệnh.");

                Curve clone = null;
                try
                {
                    var source = transaction.GetObject(sourceId, OpenMode.ForRead) as Curve;
                    if (!(source is Circle) && !(source is Ellipse) && !(source is Polyline))
                        continue;

                    if (!IsParallelToWorldZ(source))
                    {
                        editor.WriteMessage($"\n  - Bỏ qua {source.GetType().Name} {source.Handle}: O2W chỉ hỗ trợ đối tượng nằm trên mặt phẳng song song XY.");
                        continue;
                    }

                    clone = source.Clone() as Curve;
                    if (clone == null) continue;

                    var curves = new List<Curve> { clone };
                    BoundaryPipelineResult pipeline = BoundaryPipeline.Extract(curves);
                    if (pipeline.Boundaries.Count == 0)
                    {
                        editor.WriteMessage($"\n  - Bỏ qua {source.GetType().Name} {source.Handle}: không tạo được đường bao kín hợp lệ.");
                        continue;
                    }

                    int createdForSource = 0;
                    double elevation = source.StartPoint.Z;
                    foreach (List<Point2d> boundary in pipeline.Boundaries)
                    {
                        ObjectId wipeoutId = WipeoutFactory.Create(owner, transaction, database, boundary,
                            source.LayerId, PluginConstants.DirectWipeoutResultKind,
                            pipeline.Tolerance, Vector3d.ZAxis);
                        if (Math.Abs(elevation) > pipeline.Tolerance)
                        {
                            var wipeout = transaction.GetObject(wipeoutId, OpenMode.ForWrite) as Wipeout;
                            wipeout?.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, elevation)));
                        }
                        createdForSource++;
                    }

                    if (createdForSource > 0 && eraseSources)
                    {
                        source.UpgradeOpen();
                        source.Erase();
                    }
                    createdCount += createdForSource;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (System.Exception ex)
                {
                    editor.WriteMessage($"\n  - Không thể xử lý đối tượng {sourceId.Handle}: {ex.Message}");
                    Debug.WriteLine("[HatchWipeout] O2W entity error: " + ex);
                }
                finally
                {
                    clone?.Dispose();
                }
            }
            return createdCount;
        }

        private static bool IsParallelToWorldZ(Curve curve)
        {
            Vector3d normal;
            if (curve is Circle circle) normal = circle.Normal;
            else if (curve is Ellipse ellipse) normal = ellipse.Normal;
            else if (curve is Polyline polyline) normal = polyline.Normal;
            else return false;

            return normal.CrossProduct(Vector3d.ZAxis).Length <= 1e-9;
        }
    }
}
