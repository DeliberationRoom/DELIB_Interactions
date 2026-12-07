using System;
using System.Globalization;
using System.Windows.Forms;
using Rage;

namespace DELIB_Interactions
{
    internal static class Config
    {
        private const string IniPath = @"plugins\LSPDFR\DELIB_Interactions.ini";

        internal static Keys InteractionKey = Keys.LMenu;
        internal static float Range = 10f;
        internal static float InteractionDistance = 1.524f; // meters (5 feet default)
        internal static bool DisableReplayRecording = false;
        internal static float PoliceVehicleSearchRange = 20f; // metres, for Place in Vehicle

        internal static void Load()
        {
            try
            {
                var ini = new InitializationFile(IniPath);
                if (!ini.Exists()) ini.Create();

                if (!ini.DoesKeyExist("General", "InteractionKey")) ini.Write("General", "InteractionKey", "LMenu");
                Keys parsed;
                if (Enum.TryParse(ini.ReadString("General", "InteractionKey", "LMenu"), true, out parsed))
                    InteractionKey = parsed;

                if (!ini.DoesKeyExist("General", "Range")) ini.Write("General", "Range", "10");
                float range;
                if (float.TryParse(ini.ReadString("General", "Range", "10"), NumberStyles.Float, CultureInfo.InvariantCulture, out range))
                    Range = Math.Max(2f, Math.Min(30f, range));

                if (!ini.DoesKeyExist("General", "InteractionDistanceFeet")) ini.Write("General", "InteractionDistanceFeet", "5");
                float feet;
                if (float.TryParse(ini.ReadString("General", "InteractionDistanceFeet", "5"), NumberStyles.Float, CultureInfo.InvariantCulture, out feet))
                    InteractionDistance = Math.Max(2f, Math.Min(50f, feet)) * 0.3048f;

                if (!ini.DoesKeyExist("General", "DisableReplayRecording")) ini.Write("General", "DisableReplayRecording", "false");
                bool disableReplay;
                if (bool.TryParse(ini.ReadString("General", "DisableReplayRecording", "false"), out disableReplay))
                    DisableReplayRecording = disableReplay;

                if (!ini.DoesKeyExist("General", "PoliceVehicleSearchRange")) ini.Write("General", "PoliceVehicleSearchRange", "20");
                float pvRange;
                if (float.TryParse(ini.ReadString("General", "PoliceVehicleSearchRange", "20"), NumberStyles.Float, CultureInfo.InvariantCulture, out pvRange))
                    PoliceVehicleSearchRange = Math.Max(5f, Math.Min(60f, pvRange));
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] Failed to read config: " + ex);
            }
        }
    }
}
