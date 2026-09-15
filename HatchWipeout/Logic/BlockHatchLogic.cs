using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    public static class BlockHatchLogic
    {
        public static int Execute(Database db, Transaction tr, ObjectId[] selectedBlockRefIds)
        {
            var ed = Application.DocumentManager.MdiActiveDocument?.Editor;

            var uniqueBlockRecordIds = new HashSet<ObjectId>();
            foreach (ObjectId blockRefId in selectedBlockRefIds)
            {
                var blockRef = tr.GetObject(blockRefId, OpenMode.ForRead) as BlockReference;
                if (blockRef == null) continue;

                ObjectId blockRecordId;
                string skipReason;
                if (!BlockGeometryHelper.TryGetEditableBlockTableRecordId(
                    blockRef, tr, out blockRecordId, out skipReason))
                {
                    ed?.WriteMessage($"\n  - Bỏ qua block: {skipReason}.");
                    continue;
                }
                uniqueBlockRecordIds.Add(blockRecordId);
            }

            int processedCount = 0;

            using (var progress = new ProgressMeter())
            {
                progress.Start($"Đang tạo Hatch cho {uniqueBlockRecordIds.Count} block definition...");
                progress.SetLimit(uniqueBlockRecordIds.Count);

                foreach (ObjectId blockRecordId in uniqueBlockRecordIds)
                {
                    // Kiểm tra cancellation
                    if (BlockGeometryHelper.IsUserBreak())
                    {
                        throw new OperationCanceledException("Người dùng đã hủy lệnh.");
                    }

                    progress.MeterProgress();

                    var blockRecord = tr.GetObject(blockRecordId, OpenMode.ForWrite) as BlockTableRecord;
                    if (blockRecord == null) continue;

                    // Caching: bỏ qua nếu block đã có Hatch trên layer TH_Hatch
                    if (BlockGeometryHelper.HasExistingResult<Hatch>(
                        blockRecord, tr, PluginConstants.HatchLayerName))
                    {
                        ed?.WriteMessage($"\n  - Block '{blockRecord.Name}' đã có Hatch, bỏ qua.");
                        continue;
                    }

                    bool success = ProcessBlockRecord(blockRecord, tr, db);
                    if (success) processedCount++;
                }

                progress.Stop();
            }

            return processedCount;
        }

        /// <summary>
        /// Xử lý chính cho một BlockTableRecord:
        /// Thu thập Curve → Discretize → Fragment → Boundary Walk → Lọc lồng nhau → Tạo Hatch Solid.
        /// </summary>
        private static bool ProcessBlockRecord(BlockTableRecord blockRecord, Transaction tr, Database db)
        {
            var ed = Application.DocumentManager.MdiActiveDocument.Editor;
            ed.WriteMessage($"\n[TH] Xử lý block: {blockRecord.Name}");

            var sw = Stopwatch.StartNew();

            // Bước 1: Thu thập tất cả Curve (bao gồm nested block, đã flatten về XY)
            var allCurves = new List<Curve>();
            BlockGeometryHelper.CollectCurvesFromBlock(blockRecord, tr, Matrix3d.Identity, allCurves);

            if (allCurves.Count == 0)
            {
                ed.WriteMessage($"\n  - Không tìm thấy đối tượng hợp lệ trong block.");
                return false;
            }
            ed.WriteMessage($"\n  - Thu thập được {allCurves.Count} đối tượng dạng đường ({sw.ElapsedMilliseconds}ms).");

            bool result = false;
            try
            {
                // Bước 2: Discretization — chuyển tất cả Curve thành đoạn thẳng (adaptive)
                sw.Restart();
                BoundaryPipelineResult pipeline = BoundaryPipeline.Extract(allCurves);
                ed.WriteMessage($"\n  - Discretize/làm sạch: {pipeline.DiscretizedSegmentCount} đoạn thẳng ({sw.ElapsedMilliseconds}ms).");

                if (pipeline.DiscretizedSegmentCount < 3)
                {
                    ed.WriteMessage($"\n  - Không đủ đoạn thẳng để tạo đường bao.");
                    return false;
                }

                // Bước 3: Fragmentation — tìm giao điểm và bẻ gãy (Spatial Grid tối ưu)
                ed.WriteMessage($"\n  - Fragment: {pipeline.FragmentedSegmentCount} đoạn sau bẻ gãy.");
                List<List<Point2d>> boundaries = pipeline.Boundaries;

                if (boundaries.Count == 0)
                {
                    ed.WriteMessage($"\n  - Không tìm được đường biên ngoài.");
                    return false;
                }
                ed.WriteMessage($"\n  - Tìm được {boundaries.Count} đường biên ngoài ({sw.ElapsedMilliseconds}ms).");

                // Bước 5: Lọc boundary lồng nhau (shared helper — DRY)
                var filteredBoundaries = BlockGeometryHelper.FilterNestedBoundaries(boundaries);

                int hatchCount = 0;
                foreach (var data in filteredBoundaries)
                {
                    if (data.IsRemoved) continue;

                    try
                    {
                        // Tạo Hatch từ Point2d qua Polyline trung gian có vòng đời an toàn.
                        CreateSolidHatchFromBoundary(blockRecord, tr, db, data.Points, pipeline.Tolerance);
                        hatchCount++;
                    }
                    catch (System.Exception ex)
                    {
                        ed.WriteMessage($"\n  - Lỗi tạo Hatch: {ex.Message}");
                        Debug.WriteLine($"[TH Tools] CreateHatch error: {ex.Message}");
                    }
                }

                if (hatchCount > 0)
                {
                    ed.WriteMessage($"\n  - [Thành công] Tạo {hatchCount} Solid Hatch cho block: {blockRecord.Name}.");
                    result = true;
                }
                else
                {
                    ed.WriteMessage($"\n  - [Thất bại] Không tạo được Hatch nào.");
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\n  - [Lỗi] {ex.Message}");
                Debug.WriteLine($"[TH Tools] ProcessBlockRecord error: {ex.Message}");
            }
            finally
            {
                foreach (var c in allCurves)
                    if (c != null && !c.IsDisposed) c.Dispose();
            }

            return result;
        }

        /// <summary>
        /// Tạo Solid Hatch từ danh sách Point2d thông qua Polyline trung gian.
        /// Dùng AppendLoop overload nhận ObjectIdCollection (đáng tin cậy hơn Point2dCollection
        /// vì AutoCAD đánh giá boundary chính xác hơn khi trace từ Curve thực tế).
        /// </summary>
        private static void CreateSolidHatchFromBoundary(
            BlockTableRecord blockRecord, Transaction tr, Database db, List<Point2d> boundary,
            double tolerance)
        {
            if (boundary == null || boundary.Count < 3)
                throw new ArgumentException("Boundary Hatch phải có ít nhất 3 điểm.", nameof(boundary));

            Hatch hatch = null;
            Polyline polyline = null;
            try
            {
                List<Point2d> cleanBoundary = BoundarySanitizer.SanitizeBoundary(boundary, tolerance);
                string invalidReason;
                if (!BoundarySanitizer.IsValidSimpleBoundary(cleanBoundary, tolerance, out invalidReason))
                    throw new ArgumentException("Boundary Hatch không hợp lệ: " + invalidReason + ".", nameof(boundary));

                ObjectId layerId = BlockGeometryHelper.GetOrCreateLayer(db, tr, PluginConstants.HatchLayerName);
                if (layerId.IsNull)
                    throw new InvalidOperationException("Không thể tạo hoặc mở layer TH_Hatch.");

                hatch = new Hatch();
                hatch.SetDatabaseDefaults(db);
                hatch.LayerId = layerId;
                hatch.Color = Color.FromRgb(222, 222, 222);
                hatch.PatternScale = 1.0;
                hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
                hatch.HatchStyle = HatchStyle.Normal;

                ObjectId hatchId = blockRecord.AppendEntity(hatch);
                tr.AddNewlyCreatedDBObject(hatch, true);
                hatch.Associative = false;
                PluginMetadata.Attach(hatch, db, tr, PluginConstants.HatchResultKind);

                // Tạo Polyline trung gian để AutoCAD đánh giá loop ổn định.
                polyline = new Polyline();
                for (int i = 0; i < cleanBoundary.Count; i++)
                    polyline.AddVertexAt(i, cleanBoundary[i], 0, 0, 0);
                polyline.Closed = true;

                ObjectId curveId = blockRecord.AppendEntity(polyline);
                tr.AddNewlyCreatedDBObject(polyline, true);

                var loopIds = new ObjectIdCollection { curveId };
                hatch.AppendLoop(HatchLoopTypes.External, loopIds);
                hatch.EvaluateHatch(true);

                // Hatch không associative nên có thể xóa curve trung gian sau khi evaluate.
                polyline.Erase();
                BlockGeometryHelper.SetDrawOrderToBottom(blockRecord, tr, hatchId);
            }
            catch
            {
                CleanupFailedEntity(polyline);
                CleanupFailedEntity(hatch);
                throw;
            }
        }

        /// <summary>
        /// Nếu quá trình tạo Hatch lỗi sau AppendEntity, xóa object đã đăng ký với
        /// transaction để transaction ngoài không commit entity rỗng/rác.
        /// </summary>
        private static void CleanupFailedEntity(Entity entity)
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
