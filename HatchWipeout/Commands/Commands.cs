using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using HatchWipeout.Logic;
using System;
using System.Collections.Generic;
using System.Diagnostics;

[assembly: CommandClass(typeof(HatchWipeout.Commands.Commands))]

namespace HatchWipeout.Commands
{
    public class Commands
    {
        /// <summary>Delegate xử lý nghiệp vụ trên tập Block Reference đã chọn.</summary>
        private delegate int BlockLogicHandler(Database db, Transaction tr, ObjectId[] blockRefIds);

        /// <summary>
        /// Lệnh TH: Chọn Block Reference → tạo Hatch Solid (Boundary Extraction) bên trong Block Definition.
        /// </summary>
        [CommandMethod("TH")]
        public void BlockHatchCommand()
        {
            RunBlockCommand(
                "\n>> Chọn các Block Reference để tạo Hatch Solid (Boundary Extraction): ",
                "\nHoàn tất! Đã tạo Hatch cho {0} block definition.",
                BlockHatchLogic.Execute);
        }

        /// <summary>
        /// Lệnh TW: Chọn Block Reference → tạo Wipeout (Boundary Extraction) bên trong Block Definition.
        /// </summary>
        [CommandMethod("TW")]
        public void BlockWipeoutCommand()
        {
            RunBlockCommand(
                "\n>> Chọn các Block Reference để tạo Wipeout (Boundary Extraction): ",
                "\nHoàn tất! Đã tạo Wipeout cho {0} block definition.",
                BlockWipeoutLogic.Execute);
        }

        /// <summary>
        /// Lệnh XH: Chọn Block Reference → xóa toàn bộ Hatch/Wipeout trong Block Definition.
        /// </summary>
        [CommandMethod("XH")]
        public void BlockRemoveHatchWipeoutCommand()
        {
            RunBlockCommand(
                "\n>> Chọn các Block Reference để xóa Hatch/Wipeout: ",
                "\nHoàn tất! Đã xóa Hatch/Wipeout khỏi {0} block definition.",
                BlockRemoveHatchWipeoutLogic.Execute);
        }

        /// <summary>
        /// Luồng chung cho mọi lệnh: chọn INSERT → lock document → mở 1 transaction
        /// → chạy logic → refresh graphics → commit → regen. Cancel selection không phải lỗi.
        /// </summary>
        private static void RunBlockCommand(
            string prompt, string completionMessageFormat, BlockLogicHandler logic)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;
            var db = doc.Database;

            try
            {
                // Chỉ cho phép chọn Block Reference (INSERT)
                ed.WriteMessage(prompt);
                var filter = new SelectionFilter(new[]
                {
                    new TypedValue((int)DxfCode.Start, "INSERT")
                });

                var selResult = ed.GetSelection(filter);
                if (selResult.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\nKhông có đối tượng nào được chọn.");
                    return;
                }

                var objectIds = selResult.Value.GetObjectIds();

                using (doc.LockDocument())
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    int processedCount = logic(db, tr, objectIds);

                    // Cập nhật hiển thị — chỉ 1 lần cho mỗi Block Definition duy nhất
                    NotifyBlockDefinitionsModified(tr, objectIds);

                    tr.Commit();

                    // Force AutoCAD vẽ lại màn hình làm việc để hiển thị kết quả ngay
                    ed.Regen();

                    ed.WriteMessage(string.Format(completionMessageFormat, processedCount));
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nLỗi: {ex.Message}");
                Debug.WriteLine($"[HatchWipeout] Command error: {ex}");
            }
        }

        /// <summary>
        /// Đánh dấu graphics của các Block Definition liên quan cần vẽ lại
        /// (mỗi definition chỉ được thông báo một lần).
        /// </summary>
        private static void NotifyBlockDefinitionsModified(Transaction tr, ObjectId[] blockRefIds)
        {
            var notifiedBtrs = new HashSet<ObjectId>();
            foreach (ObjectId blockRefId in blockRefIds)
            {
                var blockRef = tr.GetObject(blockRefId, OpenMode.ForWrite) as BlockReference;
                if (blockRef == null) continue;

                ObjectId btrId = BlockGeometryHelper.GetEffectiveBlockTableRecordId(blockRef);
                if (notifiedBtrs.Add(btrId))
                {
                    blockRef.RecordGraphicsModified(true);
                }
            }
        }
    }
}