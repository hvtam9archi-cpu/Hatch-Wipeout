using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using HatchWipeout.Logic;
using System;
using System.Collections.Generic;

[assembly: CommandClass(typeof(HatchWipeout.Commands.Commands))]

namespace HatchWipeout.Commands
{
    public class Commands
    {
        /// <summary>
        /// Lệnh TH: Chọn Block Reference → tạo Hatch Solid (Boundary Extraction) bên trong Block Definition.
        /// </summary>
        [CommandMethod("TH")]
        public void BlockHatchCommand()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;
            var db = doc.Database;

            try
            {
                // Chỉ cho phép chọn Block Reference (INSERT)
                ed.WriteMessage("\n>> Chọn các Block Reference để tạo Hatch Solid (Boundary Extraction): ");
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

                using (DocumentLock docLock = doc.LockDocument())
                {
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        int processedCount = BlockHatchLogic.Execute(db, tr, objectIds);
                        
                        // Cập nhật hiển thị — chỉ 1 lần cho mỗi Block Definition duy nhất
                        var notifiedBtrs = new HashSet<ObjectId>();
                        foreach (ObjectId blockRefId in objectIds)
                        {
                            var blockRef = tr.GetObject(blockRefId, OpenMode.ForWrite) as BlockReference;
                            if (blockRef == null) continue;
                            ObjectId btrId = BlockGeometryHelper.GetEffectiveBlockTableRecordId(blockRef);
                            if (notifiedBtrs.Add(btrId))
                            {
                                blockRef.RecordGraphicsModified(true);
                            }
                        }

                        tr.Commit();
                        
                        // Force AutoCAD vẽ lại màn hình làm việc (Regen) để lập tức hiển thị Hatch vừa chèn
                        ed.Regen();
                        
                        ed.WriteMessage($"\nHoàn tất! Đã tạo Hatch cho {processedCount} block definition.");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                ed.WriteMessage("\nĐã hủy. Không có thay đổi nào được lưu.");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nLệnh TH thất bại: {ex.Message}");
                System.Diagnostics.Debug.WriteLine("[HatchWipeout] TH failed: " + ex);
            }
        }
        /// <summary>
        /// Lệnh TW: Chọn Block Reference → tạo Wipeout (Boundary Extraction) bên trong Block Definition.
        /// </summary>
        [CommandMethod("TW")]
        public void BlockWipeoutCommand()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;
            var db = doc.Database;

            try
            {
                ed.WriteMessage("\n>> Chọn các Block Reference để tạo Wipeout (Boundary Extraction): ");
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

                using (DocumentLock docLock = doc.LockDocument())
                {
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        int processedCount = BlockWipeoutLogic.Execute(db, tr, objectIds);

                        // Cập nhật hiển thị — chỉ 1 lần cho mỗi Block Definition duy nhất
                        var notifiedBtrs = new HashSet<ObjectId>();
                        foreach (ObjectId blockRefId in objectIds)
                        {
                            var blockRef = tr.GetObject(blockRefId, OpenMode.ForWrite) as BlockReference;
                            if (blockRef == null) continue;
                            ObjectId btrId = BlockGeometryHelper.GetEffectiveBlockTableRecordId(blockRef);
                            if (notifiedBtrs.Add(btrId))
                            {
                                blockRef.RecordGraphicsModified(true);
                            }
                        }

                        tr.Commit();

                        // Force AutoCAD vẽ lại màn hình
                        ed.Regen();

                        ed.WriteMessage($"\nHoàn tất! Đã tạo Wipeout cho {processedCount} block definition.");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                ed.WriteMessage("\nĐã hủy. Không có thay đổi nào được lưu.");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nLệnh TW thất bại: {ex.Message}");
                System.Diagnostics.Debug.WriteLine("[HatchWipeout] TW failed: " + ex);
            }
        }

        /// <summary>
        /// Lệnh XH: Chọn Block Reference → xóa Hatch/Wipeout do plugin tạo trong Block Definition.
        /// </summary>
        [CommandMethod("XH")]
        public void BlockRemoveHatchWipeoutCommand()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;
            var db = doc.Database;

            try
            {
                ed.WriteMessage("\n>> Chọn các Block Reference để xóa Hatch/Wipeout: ");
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

                using (DocumentLock docLock = doc.LockDocument())
                {
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        int processedCount = BlockRemoveHatchWipeoutLogic.Execute(db, tr, objectIds);

                        // Cập nhật hiển thị — chỉ 1 lần cho mỗi Block Definition duy nhất
                        var notifiedBtrs = new HashSet<ObjectId>();
                        foreach (ObjectId blockRefId in objectIds)
                        {
                            var blockRef = tr.GetObject(blockRefId, OpenMode.ForWrite) as BlockReference;
                            if (blockRef == null) continue;
                            ObjectId btrId = BlockGeometryHelper.GetEffectiveBlockTableRecordId(blockRef);
                            if (notifiedBtrs.Add(btrId))
                            {
                                blockRef.RecordGraphicsModified(true);
                            }
                        }

                        tr.Commit();

                        // Force AutoCAD vẽ lại màn hình
                        ed.Regen();

                        ed.WriteMessage($"\nHoàn tất! Đã xóa Hatch/Wipeout khỏi {processedCount} block definition.");
                    }
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nLệnh XH thất bại: {ex.Message}");
                System.Diagnostics.Debug.WriteLine("[HatchWipeout] XH failed: " + ex);
            }
        }

        /// <summary>
        /// Lệnh O2W: tạo Wipeout trực tiếp từ Circle, Ellipse hoặc LWPOLYLINE kín
        /// trong current space. Kết quả giữ layer của đối tượng nguồn.
        /// </summary>
        [CommandMethod("O2W", CommandFlags.UsePickSet)]
        public void ObjectToWipeoutCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Editor ed = doc.Editor;
            Database db = doc.Database;
            try
            {
                var filter = new SelectionFilter(new[]
                {
                    new TypedValue((int)DxfCode.Start, "CIRCLE,ELLIPSE,LWPOLYLINE")
                });
                var selectionOptions = new PromptSelectionOptions
                {
                    MessageForAdding = "\nChọn Circle, Ellipse hoặc Polyline kín: "
                };
                PromptSelectionResult selection = ed.GetSelection(selectionOptions, filter);
                if (selection.Status == PromptStatus.Cancel) return;
                if (selection.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\nKhông có đối tượng hợp lệ được chọn.");
                    return;
                }

                var eraseOptions = new PromptKeywordOptions(
                    "\nXóa đối tượng nguồn sau khi tạo Wipeout? [Có/Không] <Không>: ",
                    "Có Không")
                {
                    AllowNone = true
                };
                eraseOptions.Keywords.Default = "Không";
                PromptResult eraseResult = ed.GetKeywords(eraseOptions);
                if (eraseResult.Status == PromptStatus.Cancel) return;
                bool eraseSources = eraseResult.Status == PromptStatus.OK && eraseResult.StringResult == "Có";

                using (DocumentLock documentLock = doc.LockDocument())
                using (Transaction transaction = db.TransactionManager.StartTransaction())
                {
                    int createdCount = DirectWipeoutLogic.Execute(
                        db, transaction, ed, selection.Value.GetObjectIds(), eraseSources);
                    transaction.Commit();
                    ed.Regen();
                    ed.WriteMessage($"\nĐã tạo {createdCount} Wipeout.");
                }
            }
            catch (OperationCanceledException)
            {
                ed.WriteMessage("\nĐã hủy. Không có thay đổi nào được lưu.");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nLệnh O2W thất bại: {ex.Message}");
                System.Diagnostics.Debug.WriteLine("[HatchWipeout] O2W failed: " + ex);
            }
        }

    }
}
