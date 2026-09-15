using Autodesk.AutoCAD.DatabaseServices;
using System;
using System.Diagnostics;

namespace HatchWipeout.Logic
{
    internal static class PluginMetadata
    {
        public static void Attach(Entity entity, Database database, Transaction transaction, string resultKind)
        {
            EnsureRegApp(database, transaction);
            using (var data = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, PluginConstants.RegAppName),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, PluginConstants.MetadataVersion),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, resultKind)))
            {
                entity.XData = data;
            }
        }

        public static bool IsPluginResult(Entity entity)
        {
            if (entity == null) return false;

            try
            {
                using (ResultBuffer data = entity.GetXDataForApplication(PluginConstants.RegAppName))
                {
                    if (data == null) return false;
                    TypedValue[] values = data.AsArray();
                    return values.Length >= 3 &&
                           string.Equals(values[1].Value as string, PluginConstants.MetadataVersion, StringComparison.Ordinal) &&
                           values[2].Value is string;
                }
            }
            catch (System.Exception ex)
            {
                Debug.WriteLine("[HatchWipeout] Read metadata failed: " + ex);
                return false;
            }
        }

        private static void EnsureRegApp(Database database, Transaction transaction)
        {
            var table = (RegAppTable)transaction.GetObject(database.RegAppTableId, OpenMode.ForRead);
            if (table.Has(PluginConstants.RegAppName)) return;

            table.UpgradeOpen();
            var record = new RegAppTableRecord { Name = PluginConstants.RegAppName };
            table.Add(record);
            transaction.AddNewlyCreatedDBObject(record, true);
        }
    }
}
