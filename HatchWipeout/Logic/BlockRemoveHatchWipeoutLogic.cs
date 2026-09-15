using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.ApplicationServices;
using System.Collections.Generic;

namespace HatchWipeout.Logic
{
    public static class BlockRemoveHatchWipeoutLogic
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

            foreach (ObjectId blockRecordId in uniqueBlockRecordIds)
            {
                var blockRecord = tr.GetObject(blockRecordId, OpenMode.ForWrite) as BlockTableRecord;
                if (blockRecord == null) continue;

                bool success = ProcessBlockRecord(blockRecord, tr);
                if (success) processedCount++;
            }

            return processedCount;
        }

        /// <summary>
        /// Xử lý chính cho một BlockTableRecord:
        /// Xóa Hatch và Wipeout có metadata của plugin; đồng thời hỗ trợ kết quả
        /// phiên bản cũ trên các layer riêng của plugin.
        /// </summary>
        private static bool ProcessBlockRecord(BlockTableRecord blockRecord, Transaction tr)
        {
            var idsToErase = new List<ObjectId>();

            foreach (ObjectId entId in blockRecord)
            {
                var ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                if ((ent is Hatch || ent is Wipeout) && IsOwnedResult(ent))
                {
                    idsToErase.Add(entId);
                }
            }

            if (idsToErase.Count == 0) return false;

            foreach (ObjectId entId in idsToErase)
            {
                var ent = tr.GetObject(entId, OpenMode.ForWrite) as Entity;
                if (ent != null)
                {
                    ent.Erase();
                }
            }

            return true;
        }

        private static bool IsOwnedResult(Entity entity)
        {
            if (PluginMetadata.IsPluginResult(entity)) return true;

            // Compatibility với kết quả do các phiên bản plugin cũ tạo trước khi có XData.
            return (entity is Hatch &&
                    string.Equals(entity.Layer, PluginConstants.HatchLayerName,
                        System.StringComparison.OrdinalIgnoreCase)) ||
                   (entity is Wipeout &&
                    string.Equals(entity.Layer, PluginConstants.WipeoutLayerName,
                        System.StringComparison.OrdinalIgnoreCase));
        }
    }
}
