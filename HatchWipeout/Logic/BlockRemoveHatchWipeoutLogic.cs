using Autodesk.AutoCAD.DatabaseServices;
using System.Collections.Generic;

namespace HatchWipeout.Logic
{
    public static class BlockRemoveHatchWipeoutLogic
    {
        public static int Execute(Database db, Transaction tr, ObjectId[] selectedBlockRefIds)
        {
            var ed = BlockGeometryHelper.GetActiveEditor();
            var uniqueBlockRecordIds =
                BlockGeometryHelper.CollectUniqueEditableBlockRecordIds(selectedBlockRefIds, tr, ed);

            int processedCount = 0;

            foreach (ObjectId blockRecordId in uniqueBlockRecordIds)
            {
                var blockRecord = tr.GetObject(blockRecordId, OpenMode.ForWrite) as BlockTableRecord;
                if (blockRecord == null) continue;

                if (ProcessBlockRecord(blockRecord, tr)) processedCount++;
            }

            return processedCount;
        }

        /// <summary>
        /// Xử lý chính cho một BlockTableRecord:
        /// Xóa toàn bộ Hatch và Wipeout trong block, bao gồm cả đối tượng
        /// do plugin tạo và đối tượng có sẵn của người dùng.
        /// </summary>
        private static bool ProcessBlockRecord(BlockTableRecord blockRecord, Transaction tr)
        {
            var idsToErase = new List<ObjectId>();

            foreach (ObjectId entId in blockRecord)
            {
                var ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                if (ent is Hatch || ent is Wipeout)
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
    }
}