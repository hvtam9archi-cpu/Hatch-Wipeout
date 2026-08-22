using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    public static class BlockHatchLogic
    {
        public static int Execute(Database db, Transaction tr, ObjectId[] selectedBlockRefIds)
        {
            return BlockGeometryHelper.ExecuteForUniqueBlocks(
                db, tr, selectedBlockRefIds,
                count => $"Đang tạo Hatch cho {count} block definition...",
                SkipIfAlreadyHasHatch,
                ProcessBlockRecord);
        }

        /// <summary>Caching: bỏ qua nếu block đã có Hatch trên layer TH_Hatch.</summary>
        private static bool SkipIfAlreadyHasHatch(BlockTableRecord blockRecord, Transaction tr)
        {
            if (!BlockGeometryHelper.HasExistingResult<Hatch>(
                blockRecord, tr, PluginConstants.HatchLayerName))
            {
                return false;
            }

            BlockGeometryHelper.GetActiveEditor()?.WriteMessage(
                $"\n  - Block '{blockRecord.Name}' đã có Hatch, bỏ qua.");
            return true;
        }

        /// <summary>
        /// Xử lý chính cho một BlockTableRecord:
        /// Thu thập Curve → Discretize → Fragment → Boundary Walk → Lọc lồng nhau → Tạo Hatch Solid.
        /// </summary>
        private static bool ProcessBlockRecord(BlockTableRecord blockRecord, Transaction tr, Database db)
        {
            var ed = BlockGeometryHelper.GetActiveEditor();
            ed?.WriteMessage($"\n[TH] Xử lý block: {blockRecord.Name}");

            List<BlockGeometryHelper.BoundaryData> filteredBoundaries;
            try
            {
                filteredBoundaries = BlockGeometryHelper.ExtractFilteredBoundaries(blockRecord, tr, ed);
            }
            catch (System.Exception ex)
            {
                ed?.WriteMessage($"\n  - [Lỗi] {ex.Message}");
                Debug.WriteLine($"[TH Tools] ProcessBlockRecord error: {ex}");
                return false;
            }

            if (filteredBoundaries == null) return false;

            int hatchCount = 0;
            foreach (var data in filteredBoundaries)
            {
                if (data.IsRemoved) continue;

                try
                {
                    // Tạo Hatch từ Point2d qua Polyline trung gian có vòng đời an toàn.
                    CreateSolidHatchFromBoundary(blockRecord, tr, db, data.Points);
                    hatchCount++;
                }
                catch (System.Exception ex)
                {
                    ed?.WriteMessage($"\n  - Lỗi tạo Hatch: {ex.Message}");
                    Debug.WriteLine($"[TH Tools] CreateHatch error: {ex.Message}");
                }
            }

            if (hatchCount > 0)
            {
                ed?.WriteMessage($"\n  - [Thành công] Tạo {hatchCount} Solid Hatch cho block: {blockRecord.Name}.");
                return true;
            }

            ed?.WriteMessage("\n  - [Thất bại] Không tạo được Hatch nào.");
            return false;
        }

        /// <summary>
        /// Tạo Solid Hatch từ danh sách Point2d thông qua Polyline trung gian.
        /// Dùng AppendLoop overload nhận ObjectIdCollection (đáng tin cậy hơn Point2dCollection
        /// vì AutoCAD đánh giá boundary chính xác hơn khi trace từ Curve thực tế).
        /// </summary>
        private static void CreateSolidHatchFromBoundary(
            BlockTableRecord blockRecord, Transaction tr, Database db, List<Point2d> boundary)
        {
            if (boundary == null || boundary.Count < 3)
                throw new ArgumentException("Boundary Hatch phải có ít nhất 3 điểm.", nameof(boundary));

            Hatch hatch = null;
            Polyline polyline = null;
            try
            {
                ObjectId layerId = BlockGeometryHelper.GetOrCreateLayer(db, tr, PluginConstants.HatchLayerName);
                if (layerId.IsNull)
                    throw new InvalidOperationException("Không thể tạo hoặc mở layer " + PluginConstants.HatchLayerName + ".");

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

                // Tạo Polyline trung gian để AutoCAD đánh giá loop ổn định.
                polyline = new Polyline();
                for (int i = 0; i < boundary.Count; i++)
                    polyline.AddVertexAt(i, boundary[i], 0, 0, 0);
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
                BlockGeometryHelper.CleanupFailedEntity(polyline);
                BlockGeometryHelper.CleanupFailedEntity(hatch);
                throw;
            }
        }
    }
}