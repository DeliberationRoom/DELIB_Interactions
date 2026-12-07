using System;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    internal static class PoliceCheck
    {
        private static readonly string[] PoliceWords = { "police", "sheriff", "pbus", "fbi", "riot", "pranger", "policet", "lspd", "lssd", "sahp", "bcso", "trooper", "unmarked" };

        internal static bool IsPoliceVehicle(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists()) return false;
            try
            {
                if (vehicle.IsPoliceVehicle) return true;
                int cls = NativeFunction.Natives.GET_VEHICLE_CLASS<int>(vehicle);
                if (cls == 18) return true; // Emergency
                string name = vehicle.Model.Name ?? string.Empty;
                foreach (string w in PoliceWords)
                    if (name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch { }
            return false;
        }

        internal static bool IsCop(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            try
            {
                if (Functions.IsPedACop(ped)) return true;
                if (NativeFunction.Natives.GET_PED_TYPE<int>(ped) == 6) return true;
            }
            catch { }
            return false;
        }
    }
}