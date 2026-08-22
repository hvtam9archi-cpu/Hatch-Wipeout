using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    public static class BlockWipeoutLogic
    {
        public static int Execute(Database db, Transaction tr, ObjectId[] selectedBlockRefIds)
        {
            return BlockGeometryHelper.ExecuteForUniqueBlocks(
                db, tr, selectedBlockRefIds,
                count => $"Đang tạo Wipeout cho {count} block definition...",
                SkipIfAlreadyHasWipeout,
                ProcessBlockRecord);
        }

        /// <summary>Caching: bỏ qua nếu block đã có Wipeout trên layer TH_Wipeout.</summary>
        private static bool SkipIfAlreadyHasWipeout(BlockTableRecord blockRecord, Transaction tr)
        {
            if (!BlockGeometryHelper.HasExistingResult<Wipeout>(
                blockRecord, tr, PluginConstants.WipeoutLayerName))
            {
                return false;
            }

            BlockGeometryHelper.GetActiveEditor()?.WriteMessage(
                $"\n  - Block '{blockRecord.Name}' đã có Wipeout, bỏ qua.");
            return true;
        }

        /// <summary>
        /// Xử lý chính cho một BlockTableRecord:
        /// Thu thập Curve → Discretize → Fragment → Boundary Walk → Lọc lồng nhau → Tạo Wipeout.
        /// </summary>
        private static bool ProcessBlockRecord(BlockTableRecord blockRecord, Transaction tr, Database db)
        {
            var ed = BlockGeometryHelper.GetActiveEditor();
            ed?.WriteMessage($"\n[TW] Xử lý block: {blockRecord.Name}");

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

            int wipeoutCount = 0;
            foreach (var data in filteredBoundaries)
            {
                if (data.IsRemoved) continue;

                try
                {
                    CreateWipeoutFromPoints(blockRecord, tr, db, data.Points);
                    wipeoutCount++;
                }
                catch (System.Exception ex)
                {
                    ed?.WriteMessage($"\n  - Lỗi tạo Wipeout: {ex.Message}");
                    Debug.WriteLine($"[TH Tools] CreateWipeout error: {ex.Message}");
                }
            }

            if (wipeoutCount > 0)
            {
                ed?.WriteMessage($"\n  - [Thành công] Tạo {wipeoutCount} Wipeout cho block: {blockRecord.Name}.");
                return true;
            }

            ed?.WriteMessage("\n  - [Thất bại] Không tạo được Wipeout nào.");
            return false;
        }

        private static void CreateWipeoutFromPoints(
            BlockTableRecord blockRecord, Transaction tr, Database db, List<Point2d> points)
        {
            if (points == null || points.Count < 3)
                throw new ArgumentException("Boundary Wipeout phải có ít nhất 3 điểm.", nameof(points));

            var wipeoutPoints = new Point2dCollection();
            foreach (var pt in points)
            {
                wipeoutPoints.Add(pt);
            }

            // Đảm bảo đóng kín
            if (wipeoutPoints.Count > 0 &&
                wipeoutPoints[0].GetDistanceTo(wipeoutPoints[wipeoutPoints.Count - 1]) > 1e-4)
            {
                wipeoutPoints.Add(wipeoutPoints[0]);
            }

            Wipeout wipeout = null;
            try
            {
                ObjectId layerId = BlockGeometryHelper.GetOrCreateLayer(db, tr, PluginConstants.WipeoutLayerName);
                if (layerId.IsNull)
                    throw new InvalidOperationException("Không thể tạo hoặc mở layer " + PluginConstants.WipeoutLayerName + ".");

                wipeout = new Wipeout();
                wipeout.SetDatabaseDefaults(db);
                wipeout.LayerId = layerId;
                wipeout.SetFrom(wipeoutPoints, Vector3d.ZAxis);

                ObjectId wipeoutId = blockRecord.AppendEntity(wipeout);
                tr.AddNewlyCreatedDBObject(wipeout, true);

                BlockGeometryHelper.SetDrawOrderToBottom(blockRecord, tr, wipeoutId);
            }
            catch
            {
                BlockGeometryHelper.CleanupFailedEntity(wipeout);
                throw;
            }
        }
    }
}