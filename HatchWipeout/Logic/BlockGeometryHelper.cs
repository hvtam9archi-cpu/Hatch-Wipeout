using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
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
                if (ent is T && !ent.IsErased &&
                    string.Equals(ent.Layer, layerName, StringComparison.OrdinalIgnoreCase))
                    return true;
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
            catch
            {
                return false;
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  SHARED: Command Orchestration (dùng chung cho TH / TW / XH)
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Lấy Editor của document đang active (có thể null nếu không có document nào).
        /// </summary>
        public static Editor GetActiveEditor()
        {
            return Application.DocumentManager.MdiActiveDocument?.Editor;
        }

        /// <summary>
        /// Gom danh sách BlockReference được chọn thành tập BlockTableRecord duy nhất
        /// có thể chỉnh sửa an toàn. Block không hợp lệ bị bỏ qua kèm thông báo lý do.
        /// Dùng chung cho cả ba logic (DRY).
        /// </summary>
        public static HashSet<ObjectId> CollectUniqueEditableBlockRecordIds(
            ObjectId[] selectedBlockRefIds, Transaction tr, Editor ed)
        {
            var uniqueBlockRecordIds = new HashSet<ObjectId>();
            foreach (ObjectId blockRefId in selectedBlockRefIds)
            {
                var blockRef = tr.GetObject(blockRefId, OpenMode.ForRead) as BlockReference;
                if (blockRef == null) continue;

                if (!TryGetEditableBlockTableRecordId(
                    blockRef, tr, out ObjectId blockRecordId, out string skipReason))
                {
                    ed?.WriteMessage($"\n  - Bỏ qua block: {skipReason}.");
                    continue;
                }
                uniqueBlockRecordIds.Add(blockRecordId);
            }
            return uniqueBlockRecordIds;
        }

        /// <summary>
        /// Điều phối chung cho các lệnh tạo/xóa Hatch-Wipeout trên tập block definition duy nhất:
        /// hiển thị ProgressMeter, hỗ trợ hủy bằng Esc, bỏ qua block đã xử lý và đếm số block thành công.
        /// </summary>
        /// <param name="progressMessageFactory">Tạo thông báo ProgressMeter từ số block definition.</param>
        /// <param name="skipIfAlreadyProcessed">Trả về true nếu block đã có kết quả (kèm thông báo).</param>
        /// <param name="processBlock">Xử lý một BlockTableRecord; trả về true nếu thành công.</param>
        public static int ExecuteForUniqueBlocks(
            Database db, Transaction tr, ObjectId[] selectedBlockRefIds,
            Func<int, string> progressMessageFactory,
            Func<BlockTableRecord, Transaction, bool> skipIfAlreadyProcessed,
            Func<BlockTableRecord, Transaction, Database, bool> processBlock)
        {
            var ed = GetActiveEditor();
            var uniqueBlockRecordIds =
                CollectUniqueEditableBlockRecordIds(selectedBlockRefIds, tr, ed);

            int processedCount = 0;

            using (var progress = new ProgressMeter())
            {
                progress.Start(progressMessageFactory(uniqueBlockRecordIds.Count));
                progress.SetLimit(uniqueBlockRecordIds.Count);

                foreach (ObjectId blockRecordId in uniqueBlockRecordIds)
                {
                    // Kiểm tra cancellation
                    if (IsUserBreak())
                    {
                        ed?.WriteMessage("\n  - Đã hủy bởi người dùng.");
                        break;
                    }

                    progress.MeterProgress();

                    var blockRecord = tr.GetObject(blockRecordId, OpenMode.ForWrite) as BlockTableRecord;
                    if (blockRecord == null) continue;

                    if (skipIfAlreadyProcessed(blockRecord, tr)) continue;

                    if (processBlock(blockRecord, tr, db)) processedCount++;
                }

                progress.Stop();
            }

            return processedCount;
        }

        /// <summary>
        /// Pipeline dùng chung: thu thập Curve → Discretize → Fragment → Boundary Walk
        /// → lọc boundary lồng nhau. Trả về null nếu không đủ dữ liệu để tạo kết quả
        /// (thông báo đã được ghi ra Editor). Curve trung gian luôn được dispose.
        /// </summary>
        public static List<BoundaryData> ExtractFilteredBoundaries(
            BlockTableRecord blockRecord, Transaction tr, Editor ed)
        {
            var sw = Stopwatch.StartNew();

            // Bước 1: Thu thập tất cả Curve (bao gồm nested block, đã flatten về XY)
            var allCurves = new List<Curve>();
            CollectCurvesFromBlock(blockRecord, tr, Matrix3d.Identity, allCurves);

            try
            {
                if (allCurves.Count == 0)
                {
                    ed?.WriteMessage("\n  - Không tìm thấy đối tượng hợp lệ trong block.");
                    return null;
                }
                ed?.WriteMessage($"\n  - Thu thập được {allCurves.Count} đối tượng dạng đường ({sw.ElapsedMilliseconds}ms).");

                // Bước 2: Discretization — chuyển tất cả Curve thành đoạn thẳng (adaptive)
                sw.Restart();
                List<Seg2d> segments = BoundaryEngine.DiscretizeCurves(allCurves);
                ed?.WriteMessage($"\n  - Discretize: {segments.Count} đoạn thẳng ({sw.ElapsedMilliseconds}ms).");

                if (segments.Count < 3)
                {
                    ed?.WriteMessage("\n  - Không đủ đoạn thẳng để tạo đường bao.");
                    return null;
                }

                // Bước 3: Fragmentation — tìm giao điểm và bẻ gãy (Spatial Grid tối ưu)
                sw.Restart();
                List<Seg2d> fragmented = BoundaryEngine.FragmentAtIntersections(segments);
                ed?.WriteMessage($"\n  - Fragment: {fragmented.Count} đoạn sau bẻ gãy ({sw.ElapsedMilliseconds}ms).");

                // Bước 4: Boundary Walk — truy vết biên ngoài cùng
                sw.Restart();
                List<List<Point2d>> boundaries = BoundaryEngine.FindAllOuterBoundaries(fragmented);
                if (boundaries.Count == 0)
                {
                    ed?.WriteMessage("\n  - Không tìm được đường biên ngoài.");
                    return null;
                }
                ed?.WriteMessage($"\n  - Tìm được {boundaries.Count} đường biên ngoài ({sw.ElapsedMilliseconds}ms).");

                // Bước 5: Lọc boundary lồng nhau
                return FilterNestedBoundaries(boundaries);
            }
            finally
            {
                foreach (var c in allCurves)
                    if (c != null && !c.IsDisposed) c.Dispose();
            }
        }

        /// <summary>
        /// Nếu quá trình tạo entity lỗi sau AppendEntity, xóa object đã đăng ký với
        /// transaction để transaction ngoài không commit entity rỗng/rác.
        /// </summary>
        public static void CleanupFailedEntity(Entity entity)
        {
            if (entity == null) return;
            try
            {
                if (!entity.ObjectId.IsNull)
                {
                    if (!entity.IsErased)
                        entity.Erase();
                }
                else if (!entity.IsDisposed)
                {
                    entity.Dispose();
                }
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine($"[TH Tools] Cleanup failed entity error: {ex.Message}");
            }
        }
    }
}
