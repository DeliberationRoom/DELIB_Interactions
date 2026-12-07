using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;
using Rage;

namespace DELIB_Interactions
{
    internal static class Config
    {
        private const string IniPath = @"plugins\LSPDFR\DELIB_Interactions.ini";

        internal static Keys InteractionKey = Keys.LMenu;
        internal static float Range = 15f; // metres; third-eye scan (was 10)
        internal static float InteractionDistance = 2.286f; // metres (7.5 feet; was 5)
        internal static bool DisableReplayRecording = false;
        internal static float PoliceVehicleSearchRange = 20f; // metres, for Place in Vehicle

        // [Loadout]
        internal const string DefaultLoadoutWeapons =
            "WEAPON_COMBATPISTOL:120,WEAPON_NIGHTSTICK:0,WEAPON_STUNGUN:25,WEAPON_CARBINERIFLE:180,WEAPON_FLASHLIGHT:0";
        internal static bool LoadoutEnabled = true;
        internal static bool LoadoutPistolFlashlight = true;
        internal static bool LoadoutRifleFlashlight = true;
        internal static List<KeyValuePair<string, int>> LoadoutWeapons = ParseLoadout(DefaultLoadoutWeapons);

        /// <summary>"WEAPON_X:ammo,WEAPON_Y:ammo" -> list. Bad entries are skipped; ammo is clamped to 0-9999.</summary>
        internal static List<KeyValuePair<string, int>> ParseLoadout(string text)
        {
            var list = new List<KeyValuePair<string, int>>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (string raw in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = raw.Split(':');
                string name = parts[0].Trim().ToUpperInvariant();
                if (name.Length == 0) continue;
                int ammo = 0;
                if (parts.Length > 1) int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ammo);
                list.Add(new KeyValuePair<string, int>(name, Math.Max(0, Math.Min(9999, ammo))));
            }
            return list;
        }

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

                if (!ini.DoesKeyExist("General", "Range")) ini.Write("General", "Range", "15");
                float range;
                if (float.TryParse(ini.ReadString("General", "Range", "15"), NumberStyles.Float, CultureInfo.InvariantCulture, out range))
                {
                    // Old shipped default was 10; raise it to 15 unless Hanson picked another value.
                    if (Math.Abs(range - 10f) < 0.01f) { range = 15f; ini.Write("General", "Range", "15"); }
                    Range = Math.Max(2f, Math.Min(40f, range));
                }

                if (!ini.DoesKeyExist("General", "InteractionDistanceFeet")) ini.Write("General", "InteractionDistanceFeet", "7.5");
                float feet;
                if (float.TryParse(ini.ReadString("General", "InteractionDistanceFeet", "7.5"), NumberStyles.Float, CultureInfo.InvariantCulture, out feet))
                {
                    if (Math.Abs(feet - 5f) < 0.01f) { feet = 7.5f; ini.Write("General", "InteractionDistanceFeet", "7.5"); }
                    InteractionDistance = Math.Max(2f, Math.Min(50f, feet)) * 0.3048f;
                }

                if (!ini.DoesKeyExist("General", "DisableReplayRecording")) ini.Write("General", "DisableReplayRecording", "false");
                bool disableReplay;
                if (bool.TryParse(ini.ReadString("General", "DisableReplayRecording", "false"), out disableReplay))
                    DisableReplayRecording = disableReplay;

                if (!ini.DoesKeyExist("General", "PoliceVehicleSearchRange")) ini.Write("General", "PoliceVehicleSearchRange", "20");
                float pvRange;
                if (float.TryParse(ini.ReadString("General", "PoliceVehicleSearchRange", "20"), NumberStyles.Float, CultureInfo.InvariantCulture, out pvRange))
                    PoliceVehicleSearchRange = Math.Max(5f, Math.Min(60f, pvRange));

                if (!ini.DoesKeyExist("Loadout", "Enabled")) ini.Write("Loadout", "Enabled", "true");
                bool lo;
                if (bool.TryParse(ini.ReadString("Loadout", "Enabled", "true"), out lo)) LoadoutEnabled = lo;

                // WEAPON_CARBINERIFLE is GTA's police rifle (the "combat rifle"); WEAPON_COMBATRIFLE is not a base-game weapon.
                if (!ini.DoesKeyExist("Loadout", "Weapons")) ini.Write("Loadout", "Weapons", DefaultLoadoutWeapons);
                List<KeyValuePair<string, int>> parsedLoadout = ParseLoadout(ini.ReadString("Loadout", "Weapons", DefaultLoadoutWeapons));
                if (parsedLoadout.Count > 0 || ini.ReadString("Loadout", "Weapons", DefaultLoadoutWeapons).Trim().Length == 0)
                    LoadoutWeapons = parsedLoadout;

                if (!ini.DoesKeyExist("Loadout", "PistolFlashlight")) ini.Write("Loadout", "PistolFlashlight", "true");
                bool pf;
                if (bool.TryParse(ini.ReadString("Loadout", "PistolFlashlight", "true"), out pf)) LoadoutPistolFlashlight = pf;

                if (!ini.DoesKeyExist("Loadout", "RifleFlashlight")) ini.Write("Loadout", "RifleFlashlight", "true");
                bool rf;
                if (bool.TryParse(ini.ReadString("Loadout", "RifleFlashlight", "true"), out rf)) LoadoutRifleFlashlight = rf;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] Failed to read config: " + ex);
            }
        }
    }
}
