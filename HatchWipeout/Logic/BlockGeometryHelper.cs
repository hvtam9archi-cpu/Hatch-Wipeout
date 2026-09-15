using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    /// <summary>
    /// Helper class chứa các phương thức dùng chung giữa BlockHatchLogic và BlockWipeoutLogic.
    /// Tuân thủ DRY principle — tránh trùng lặp code.
    /// </summary>
    public static class BlockGeometryHelper
    {
        /// <summary>
        /// Lấy BlockTableRecord đang được dùng để hiển thị hình học của BlockReference.
        /// Dynamic block có thể dùng một anonymous block khác với definition gốc.
        /// </summary>
        public static ObjectId GetEffectiveBlockTableRecordId(BlockReference blockRef)
        {
            try
            {
                if (blockRef.IsDynamicBlock)
                {
                    ObjectId anonymousId = blockRef.AnonymousBlockTableRecord;
                    if (!anonymousId.IsNull)
                        return anonymousId;
                }
                return blockRef.BlockTableRecord;
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine($"[TH Tools] GetEffectiveBlockTableRecordId error: {ex.Message}");
                return blockRef.BlockTableRecord;
            }
        }

        /// <summary>
        /// Lấy BlockTableRecord có thể chỉnh sửa an toàn.
        /// Dynamic block bị bỏ qua vì anonymous definition là dữ liệu do AutoCAD quản lý;
        /// sửa definition gốc cũng không phản ánh đúng từng trạng thái stretch/visibility.
        /// Xref/layout cũng không được phép chỉnh sửa bởi các lệnh của plugin.
        /// </summary>
        public static bool TryGetEditableBlockTableRecordId(
            BlockReference blockRef, Transaction tr, out ObjectId blockRecordId, out string reason)
        {
            blockRecordId = ObjectId.Null;
            reason = null;

            if (blockRef == null)
            {
                reason = "block reference không hợp lệ";
                return false;
            }

            try
            {
                if (blockRef.IsDynamicBlock)
                {
                    reason = "dynamic block chưa thể chỉnh sửa definition an toàn";
                    return false;
                }

                blockRecordId = blockRef.BlockTableRecord;
                if (blockRecordId.IsNull)
                {
                    reason = "không tìm thấy block definition";
                    return false;
                }

                var blockRecord = tr.GetObject(blockRecordId, OpenMode.ForRead) as BlockTableRecord;
                if (blockRecord == null)
                {
                    reason = "block definition không hợp lệ";
                    blockRecordId = ObjectId.Null;
                    return false;
                }

                if (blockRecord.IsFromExternalReference ||
                    blockRecord.IsFromOverlayReference ||
                    blockRecord.IsUnloaded)
                {
                    reason = "xref/overlay là dữ liệu chỉ đọc";
                    blockRecordId = ObjectId.Null;
                    return false;
                }

                if (blockRecord.IsLayout)
                {
                    reason = "layout block không được hỗ trợ";
                    blockRecordId = ObjectId.Null;
                    return false;
                }

                return true;
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine($"[TH Tools] TryGetEditableBlockTableRecordId error: {ex.Message}");
                blockRecordId = ObjectId.Null;
                reason = "không thể mở block definition";
                return false;
            }
        }

        /// <summary>
        /// Đệ quy thu thập tất cả Curve từ BlockTableRecord (bao gồm nested block),
        /// đã transform về hệ tọa độ của block gốc và flatten về XY.
        /// Tối ưu: chỉ clone 1 lần, FlattenCurveInPlace modify in-place.
        /// </summary>
        public static void CollectCurvesFromBlock(
            BlockTableRecord btr, Transaction tr, Matrix3d parentTransform,
            List<Curve> allCurves)
        {
            CollectCurvesFromBlockCore(
                btr, tr, parentTransform, allCurves, new HashSet<ObjectId>());
        }

        private static void CollectCurvesFromBlockCore(
            BlockTableRecord btr, Transaction tr, Matrix3d parentTransform,
            List<Curve> allCurves, HashSet<ObjectId> activeBlockPath)
        {
            if (btr == null) return;

            ObjectId currentBlockId = btr.ObjectId;
            bool pathAdded = currentBlockId.IsNull || activeBlockPath.Add(currentBlockId);
            if (!pathAdded)
            {
                Debug.WriteLine($"[TH Tools] Bỏ qua block lồng vòng: {btr.Name}");
                return;
            }

            try
            {
                foreach (ObjectId id in btr)
                {
                    Entity clonedEnt = null;
                    try
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || !ent.Visible) continue;

                        if (ent is BlockReference nestedBlockRef)
                        {
                            try
                            {
                                ObjectId nestedRecordId = GetEffectiveBlockTableRecordId(nestedBlockRef);
                                var nestedRecord = tr.GetObject(nestedRecordId, OpenMode.ForRead) as BlockTableRecord;
                                if (nestedRecord != null &&
                                    !nestedRecord.IsFromExternalReference &&
                                    !nestedRecord.IsFromOverlayReference &&
                                    !nestedRecord.IsUnloaded)
                                {
                                    // BlockTransform của entity gốc chỉ chứa transform từ nested BTR
                                    // tới BTR cha. Không transform BlockReference trước khi nhân tích lũy.
                                    Matrix3d nestedTransform =
                                        parentTransform * nestedBlockRef.BlockTransform;
                                    CollectCurvesFromBlockCore(
                                        nestedRecord, tr, nestedTransform, allCurves, activeBlockPath);
                                }
                            }
                            catch (System.Exception ex)
                            {
                                Debug.WriteLine($"[TH Tools] Nested block error: {ex.Message}");
                            }
                            continue;
                        }

                        clonedEnt = ent.Clone() as Entity;
                        if (clonedEnt == null) continue;

                        clonedEnt.TransformBy(parentTransform);

                        if (clonedEnt is Curve curve)
                        {
                            FlattenCurveInPlace(curve);
                            allCurves.Add(curve);
                            clonedEnt = null; // Ownership transferred — không dispose
                        }
                        else
                        {
                            clonedEnt.Dispose();
                            clonedEnt = null;
                        }
                    }
                    catch (System.Exception ex)
                    {
                        Debug.WriteLine($"[TH Tools] CollectCurvesFromBlock error: {ex.Message}");
                        clonedEnt?.Dispose();
                    }
                }
            }
            finally
            {
                if (!currentBlockId.IsNull)
                    activeBlockPath.Remove(currentBlockId);
            }
        }

        /// <summary>
        /// Flatten Curve về mặt phẳng Z=0 (modify in-place).
        /// Curve đã phải là bản clone — KHÔNG clone thêm bên trong hàm này.
        /// Tiết kiệm 50% memory allocation so với phiên bản cũ (FlattenCurve).
        /// </summary>
        public static void FlattenCurveInPlace(Curve c)
        {
            try
            {
                if (c is Line ln)
                {
                    ln.StartPoint = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0);
                    ln.EndPoint = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0);
                }
                else if (c is Polyline pl)
                {
                    pl.Elevation = 0;
                    pl.Normal = Vector3d.ZAxis;
                }
                else if (c is Circle cir)
                {
                    cir.Center = new Point3d(cir.Center.X, cir.Center.Y, 0);
                    cir.Normal = Vector3d.ZAxis;
                }
                else if (c is Arc arc)
                {
                    arc.Center = new Point3d(arc.Center.X, arc.Center.Y, 0);
                    arc.Normal = Vector3d.ZAxis;
                }
                // Polyline3d, Polyline2d, Spline, Ellipse... — giữ nguyên (đã transform rồi)
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine($"[TH Tools] FlattenCurveInPlace error: {ex.Message}");
            }
        }

        /// <summary>
        /// Lấy (hoặc tạo mới) một Layer trong Database.
        /// Nếu layer đã tồn tại, trả về ObjectId của nó.
        /// Nếu chưa, tạo mới dựa trên properties của Layer "0".
        /// </summary>
        public static ObjectId GetOrCreateLayer(Database db, Transaction tr, string layerName)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(layerName))
            {
                return lt[layerName];
            }

            // Create new layer based on Layer 0 properties
            if (!lt.Has("0"))
            {
                Debug.WriteLine($"[TH Tools] Layer '0' không tồn tại! Không thể tạo layer: {layerName}");
                return ObjectId.Null;
            }

            var layer0 = (LayerTableRecord)tr.GetObject(lt["0"], OpenMode.ForRead);

            lt.UpgradeOpen();
            var newLayer = new LayerTableRecord();
            newLayer.Name = layerName;
            newLayer.Color = layer0.Color;
            newLayer.LineWeight = layer0.LineWeight;
            newLayer.LinetypeObjectId = layer0.LinetypeObjectId;

            ObjectId layerId = lt.Add(newLayer);
            tr.AddNewlyCreatedDBObject(newLayer, true);
            return layerId;
        }

        /// <summary>
        /// Đặt thứ tự vẽ (DrawOrder) của entity xuống dưới cùng (Bottom)
        /// để Hatch/Wipeout không che khuất các đối tượng chính.
        /// </summary>
        public static void SetDrawOrderToBottom(BlockTableRecord blockRecord, Transaction tr, ObjectId entityId)
        {
            try
            {
                var drawOrderTable = tr.GetObject(blockRecord.DrawOrderTableId, OpenMode.ForWrite) as DrawOrderTable;
                if (drawOrderTable == null) return;

                var entityIds = new ObjectIdCollection { entityId };
                drawOrderTable.MoveToBottom(entityIds);
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine($"[TH Tools] SetDrawOrderToBottom error: {ex.Message}");
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  SHARED: Boundary Filtering & Caching
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Data class lưu thông tin boundary đã tính toán sẵn (area, extents).
        /// </summary>
        public class BoundaryData
        {
            public List<Point2d> Points;
            public double Area;
            public double MinX, MinY, MaxX, MaxY;
            public bool IsRemoved;
        }

        /// <summary>
        /// Lọc các boundary lồng nhau — bỏ boundary nhỏ nằm hoàn toàn bên trong boundary lớn.
        /// Tránh tạo Hatch/Wipeout thừa cho các vùng nội bộ.
        /// Dùng chung cho cả BlockHatchLogic và BlockWipeoutLogic (DRY).
        /// </summary>
        public static List<BoundaryData> FilterNestedBoundaries(List<List<Point2d>> boundaries)
        {
            var dataList = new List<BoundaryData>(boundaries.Count);

            foreach (var boundary in boundaries)
            {
                if (boundary.Count < 3) continue;

                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                double area = 0;
                int n = boundary.Count;

                for (int i = 0; i < n; i++)
                {
                    var pt = boundary[i];
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;

                    int j = (i + 1) % n;
                    area += pt.X * boundary[j].Y - boundary[j].X * pt.Y;
                }
                area = Math.Abs(area * 0.5);

                dataList.Add(new BoundaryData
                {
                    Points = boundary,
                    Area = area,
                    MinX = minX, MinY = minY,
                    MaxX = maxX, MaxY = maxY,
                    IsRemoved = false
                });
            }

            // Sắp xếp theo diện tích giảm dần để xét polyline to trước
            dataList.Sort((a, b) => b.Area.CompareTo(a.Area));

            const double tol = 1e-6;
            for (int i = 0; i < dataList.Count; i++)
            {
                var inner = dataList[i];
                if (inner.IsRemoved) continue;

                for (int j = 0; j < i; j++) // Chỉ check với các boundary lớn hơn
                {
                    var outer = dataList[j];
                    if (outer.IsRemoved) continue;

                    // Kiểm tra bao hình trước cho nhanh (extents check)
                    if (inner.MinX >= outer.MinX - tol &&
                        inner.MinY >= outer.MinY - tol &&
                        inner.MaxX <= outer.MaxX + tol &&
                        inner.MaxY <= outer.MaxY + tol)
                    {
                        // Kiểm tra điểm đầu tiên của inner có nằm trong outer không
                        if (IsPointInsideBoundary(outer.Points, inner.Points[0]))
                        {
                            inner.IsRemoved = true;
                            break;
                        }
                    }
                }
            }

            return dataList;
        }

        /// <summary>
        /// Kiểm tra điểm có nằm bên trong polygon (ray casting algorithm).
        /// </summary>
        public static bool IsPointInsideBoundary(List<Point2d> poly, Point2d pt)
        {
            int intersectCount = 0;
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                var p1 = poly[i];
                var p2 = poly[(i + 1) % n];

                if ((p1.Y > pt.Y) != (p2.Y > pt.Y))
                {
                    double xIntersect = (p2.X - p1.X) * (pt.Y - p1.Y) / (p2.Y - p1.Y) + p1.X;
                    if (pt.X < xIntersect)
                        intersectCount++;
                }
            }
            return (intersectCount % 2) == 1;
        }

        /// <summary>
        /// Kiểm tra Block Definition đã có entity trên layer chỉ định chưa (caching).
        /// Nếu đã có → bỏ qua, không xử lý lại.
        /// </summary>
        public static bool HasExistingResult<T>(
            BlockTableRecord blockRecord, Transaction tr, string layerName)
            where T : Entity
        {
            foreach (ObjectId id in blockRecord)
            {
                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (ent is T && !ent.IsErased)
                {
                    if (PluginMetadata.IsPluginResult(ent) ||
                        string.Equals(ent.Layer, layerName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Kiểm tra user đã nhấn Escape/Cancel chưa (best-effort).
        /// Dùng HostApplicationServices.Current.UserBreak() — hoạt động trong AutoCAD 2020+.
        /// </summary>
        public static bool IsUserBreak()
        {
            try
            {
                return HostApplicationServices.Current.UserBreak();
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine("[HatchWipeout] UserBreak check failed: " + ex);
                return false;
            }
        }
    }
}
