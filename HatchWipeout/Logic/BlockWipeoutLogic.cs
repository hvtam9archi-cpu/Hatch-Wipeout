using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    public static class BlockWipeoutLogic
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
                progress.Start($"Đang tạo Wipeout cho {uniqueBlockRecordIds.Count} block definition...");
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

                    // Caching: bỏ qua nếu block đã có Wipeout trên layer TH_Wipeout
                    if (BlockGeometryHelper.HasExistingResult<Wipeout>(
                        blockRecord, tr, PluginConstants.WipeoutLayerName))
                    {
                        ed?.WriteMessage($"\n  - Block '{blockRecord.Name}' đã có Wipeout, bỏ qua.");
                        continue;
                    }

                    bool success = ProcessBlockRecord(blockRecord, tr, db);
                    if (success) processedCount++;
                }

                progress.Stop();
            }

            return processedCount;
        }

        private static bool ProcessBlockRecord(BlockTableRecord blockRecord, Transaction tr, Database db)
        {
            var ed = Application.DocumentManager.MdiActiveDocument.Editor;
            ed.WriteMessage($"\n[TW] Xử lý block: {blockRecord.Name}");

            var sw = Stopwatch.StartNew();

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
                sw.Restart();
                BoundaryPipelineResult pipeline = BoundaryPipeline.Extract(allCurves);
                ed.WriteMessage($"\n  - Discretize/làm sạch: {pipeline.DiscretizedSegmentCount} đoạn thẳng ({sw.ElapsedMilliseconds}ms).");

                if (pipeline.DiscretizedSegmentCount < 3)
                {
                    ed.WriteMessage($"\n  - Không đủ đoạn thẳng để tạo đường bao.");
                    return false;
                }

                ed.WriteMessage($"\n  - Fragment: {pipeline.FragmentedSegmentCount} đoạn sau bẻ gãy.");
                List<List<Point2d>> boundaries = pipeline.Boundaries;

                if (boundaries.Count == 0)
                {
                    ed.WriteMessage($"\n  - Không tìm được đường biên ngoài.");
                    return false;
                }

                ed.WriteMessage($"\n  - Tìm được {boundaries.Count} đường biên ngoài ({sw.ElapsedMilliseconds}ms).");

                // Lọc boundary lồng nhau — TRƯỚC ĐÂY THIẾU bước này, gây tạo Wipeout thừa
                var filteredBoundaries = BlockGeometryHelper.FilterNestedBoundaries(boundaries);

                int wipeoutCount = 0;
                foreach (var data in filteredBoundaries)
                {
                    if (data.IsRemoved) continue;

                    try
                    {
                        ObjectId layerId = BlockGeometryHelper.GetOrCreateLayer(
                            db, tr, PluginConstants.WipeoutLayerName);
                        if (layerId.IsNull)
                            throw new InvalidOperationException("Không thể tạo hoặc mở layer Wipeout.");
                        WipeoutFactory.Create(blockRecord, tr, db, data.Points, layerId,
                            PluginConstants.WipeoutResultKind, pipeline.Tolerance);
                        wipeoutCount++;
                    }
                    catch (System.Exception ex)
                    {
                        ed.WriteMessage($"\n  - Lỗi tạo Wipeout: {ex.Message}");
                        Debug.WriteLine($"[TH Tools] CreateWipeout error: {ex.Message}");
                    }
                }

                if (wipeoutCount > 0)
                {
                    ed.WriteMessage($"\n  - [Thành công] Tạo {wipeoutCount} Wipeout cho block: {blockRecord.Name}.");
                    result = true;
                }
                else
                {
                    ed.WriteMessage($"\n  - [Thất bại] Không tạo được Wipeout nào.");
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

    }
}
