using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    internal static class WipeoutFactory
    {
        public static ObjectId Create(
            BlockTableRecord owner, Transaction transaction, Database database,
            IList<Point2d> points, ObjectId layerId, string resultKind, double tolerance,
            Vector3d? normal = null)
        {
            List<Point2d> cleanPoints = BoundarySanitizer.SanitizeBoundary(points, tolerance);
            string reason;
            if (!BoundarySanitizer.IsValidSimpleBoundary(cleanPoints, tolerance, out reason))
                throw new ArgumentException("Không thể tạo Wipeout: " + reason + ".", nameof(points));

            var wipeoutPoints = new Point2dCollection();
            foreach (Point2d point in cleanPoints) wipeoutPoints.Add(point);
            wipeoutPoints.Add(cleanPoints[0]);

            Wipeout wipeout = null;
            try
            {
                wipeout = new Wipeout();
                wipeout.SetDatabaseDefaults(database);
                wipeout.LayerId = layerId;
                wipeout.SetFrom(wipeoutPoints, normal ?? Vector3d.ZAxis);

                ObjectId wipeoutId = owner.AppendEntity(wipeout);
                transaction.AddNewlyCreatedDBObject(wipeout, true);
                PluginMetadata.Attach(wipeout, database, transaction, resultKind);
                BlockGeometryHelper.SetDrawOrderToBottom(owner, transaction, wipeoutId);
                return wipeoutId;
            }
            catch
            {
                CleanupFailedEntity(wipeout);
                throw;
            }
        }

        private static void CleanupFailedEntity(Entity entity)
        {
            if (entity == null) return;
            try
            {
                if (!entity.ObjectId.IsNull)
                {
                    if (!entity.IsErased) entity.Erase();
                }
                else if (!entity.IsDisposed)
                {
                    entity.Dispose();
                }
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine("[HatchWipeout] Cleanup failed Wipeout: " + ex);
            }
        }
    }
}
