namespace HatchWipeout.Logic
{
    /// <summary>
    /// Tập hằng số dùng chung của plugin (tên layer, tên lệnh...).
    /// Tránh magic string rải rác trong code.
    /// </summary>
    internal static class PluginConstants
    {
        /// <summary>Layer chứa Hatch Solid do lệnh TH tạo.</summary>
        public const string HatchLayerName = "TH_Hatch";

        /// <summary>Layer chứa Wipeout do lệnh TW tạo.</summary>
        public const string WipeoutLayerName = "TH_Wipeout";
    }
}