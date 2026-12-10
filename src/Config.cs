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
        // Hold this together with InteractionKey to open the SELF menu (K9 / Equipment) instead of the world menu. None disables it.
        internal static Keys SelfMenuModifier = Keys.LShiftKey;
        internal static float PoliceVehicleSearchRange = 20f; // metres, for Place in Vehicle

        // [Loadout]
        internal const string DefaultLoadoutWeapons =
            "WEAPON_NIGHTSTICK:0,WEAPON_STUNGUN:25,WEAPON_CARBINERIFLE:180,WEAPON_FLASHLIGHT:0"; // no pistol: Policing Redefined's loadout already gives the sidearm
        internal static bool LoadoutEnabled = true;
        internal static bool LoadoutPistolFlashlight = true;
        internal static bool LoadoutRifleFlashlight = true;
        internal static List<KeyValuePair<string, int>> LoadoutWeapons = ParseLoadout(DefaultLoadoutWeapons);

        // [Trunk] (DLMT-40): patrol car trunk radial. The rifle lives in the trunk now, not in the duty loadout.
        internal static bool TrunkEnabled = true;
        internal static bool TrunkRifleOnly = true;
        internal static string TrunkRifleWeapon = "WEAPON_CARBINERIFLE";
        internal static int TrunkRifleAmmo = 180;
        internal static string SpikeStripModel = "p_ld_stinger_s";
        internal static int FlareBurnSeconds = 240;
        internal static int FieldTestFalseNegativePercent = 5;
        internal static int FieldTestMinutes = 45;        // how long a find stays on the Field Test list
        internal static int FieldTestRangeMeters = 40;    // find (or the person / car it came from) must be this close to the player
        internal static bool FieldTestWatchPR = true;     // pick up Policing Redefined's own pat-downs and vehicle searches
        // [Grab]: wheel Grab / Release use Policing Redefined's own escort. Empty = read PR's keybinds from
        // plugins\LSPDFR\PolicingRedefined\Settings\InteractionSettings.ini (KeybindGrab / KeybindOpenMenu).
        internal static string PRGrabKey = "";
        internal static string PRGrabModifier = "";
        internal static string PRReleaseKey = "";
        internal static string PRReleaseModifier = "";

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

        /// <summary>The self-menu modifier may be None, a Shift/Control key (Hanson's choice: LShiftKey), A-Z, 0-9 or F13-F24; never the interaction key itself.</summary>
        internal static bool IsAllowedSelfModifier(Keys key)
        {
            if (key == Keys.None) return true;
            if (key == InteractionKey || key == Keys.Menu || key == Keys.LMenu || key == Keys.RMenu) return false;
            if (key == Keys.ShiftKey || key == Keys.LShiftKey || key == Keys.RShiftKey) return true;
            if (key == Keys.ControlKey || key == Keys.LControlKey || key == Keys.RControlKey) return true;
            if (key >= Keys.A && key <= Keys.Z) return true;
            if (key >= Keys.D0 && key <= Keys.D9) return true;
            if (key >= Keys.F13 && key <= Keys.F24) return true;
            return false;
        }
        private static bool ReadBool(InitializationFile ini, string section, string key, bool def)
        {
            if (!ini.DoesKeyExist(section, key)) ini.Write(section, key, def ? "true" : "false");
            bool v;
            return bool.TryParse(ini.ReadString(section, key, def ? "true" : "false"), out v) ? v : def;
        }

        private static int ReadInt(InitializationFile ini, string section, string key, int def, int min, int max)
        {
            if (!ini.DoesKeyExist(section, key)) ini.Write(section, key, def.ToString(CultureInfo.InvariantCulture));
            int v;
            if (!int.TryParse(ini.ReadString(section, key, def.ToString(CultureInfo.InvariantCulture)).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) v = def;
            return Math.Max(min, Math.Min(max, v));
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

                if (!ini.DoesKeyExist("General", "SelfMenuModifier")) ini.Write("General", "SelfMenuModifier", "LShiftKey");
                string modText = ini.ReadString("General", "SelfMenuModifier", "LShiftKey").Trim();
                Keys mod;
                if (Enum.TryParse(modText, true, out mod) && IsAllowedSelfModifier(mod))
                {
                    SelfMenuModifier = mod;
                }
                else
                {
                    SelfMenuModifier = Keys.LShiftKey;
                    Game.LogTrivial("[DELIB_Interactions] SelfMenuModifier '" + modText + "' is not allowed (use None, a Shift/Control key, A-Z, 0-9 or F13-F24, and not the interaction key); using LShiftKey.");
                }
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

                TrunkEnabled = ReadBool(ini, "Trunk", "Enabled", true);
                TrunkRifleOnly = ReadBool(ini, "Trunk", "RifleOnlyFromTrunk", true);
                if (!ini.DoesKeyExist("Trunk", "RifleWeapon")) ini.Write("Trunk", "RifleWeapon", "WEAPON_CARBINERIFLE");
                string rifle = ini.ReadString("Trunk", "RifleWeapon", "WEAPON_CARBINERIFLE").Trim().ToUpperInvariant();
                if (rifle.StartsWith("WEAPON_")) TrunkRifleWeapon = rifle;
                int defaultAmmo = 180;
                foreach (KeyValuePair<string, int> w in LoadoutWeapons)
                    if (w.Key == TrunkRifleWeapon && w.Value > 0) defaultAmmo = w.Value;
                TrunkRifleAmmo = ReadInt(ini, "Trunk", "RifleAmmo", defaultAmmo, 1, 9999);
                if (!ini.DoesKeyExist("Trunk", "SpikeStripModel")) ini.Write("Trunk", "SpikeStripModel", "p_ld_stinger_s");
                string spike = ini.ReadString("Trunk", "SpikeStripModel", "p_ld_stinger_s").Trim();
                if (spike.Length > 0) SpikeStripModel = spike;
                FlareBurnSeconds = ReadInt(ini, "Trunk", "FlareBurnSeconds", 240, 20, 1800);
                FieldTestFalseNegativePercent = ReadInt(ini, "Trunk", "FieldTestFalseNegativePercent", 5, 0, 50);
                FieldTestMinutes = ReadInt(ini, "Trunk", "FieldTestMinutes", 45, 5, 240);
                FieldTestRangeMeters = ReadInt(ini, "Trunk", "FieldTestRangeMeters", 40, 10, 150);
                FieldTestWatchPR = ReadBool(ini, "Trunk", "FieldTestWatchPR", true);

                if (!ini.DoesKeyExist("Grab", "PRGrabKey")) ini.Write("Grab", "PRGrabKey", "");
                PRGrabKey = ini.ReadString("Grab", "PRGrabKey", "").Trim();
                if (!ini.DoesKeyExist("Grab", "PRGrabModifier")) ini.Write("Grab", "PRGrabModifier", "");
                PRGrabModifier = ini.ReadString("Grab", "PRGrabModifier", "").Trim();
                if (!ini.DoesKeyExist("Grab", "PRReleaseKey")) ini.Write("Grab", "PRReleaseKey", "");
                PRReleaseKey = ini.ReadString("Grab", "PRReleaseKey", "").Trim();
                if (!ini.DoesKeyExist("Grab", "PRReleaseModifier")) ini.Write("Grab", "PRReleaseModifier", "");
                PRReleaseModifier = ini.ReadString("Grab", "PRReleaseModifier", "").Trim();
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] Failed to read config: " + ex);
            }
        }
    }
}
