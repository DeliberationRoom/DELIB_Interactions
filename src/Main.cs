using System;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Attributes;

namespace DELIB_Interactions
{
    public class Main : Plugin
    {
        public override void Initialize()
        {
            StartSession();
        }

        /// <summary>
        /// LSPDFR calls this on a later on-duty (after Finally) instead of creating a new plugin
        /// instance. The default implementation is empty, which is why we stayed dead until ReloadAllPlugins.
        /// </summary>
        public override void InitializeAgain()
        {
            StartSession();
        }

        public override void Finally()
        {
            StopSession();
            Game.LogTrivial("[DELIB_Interactions] unloaded.");
        }

        private static void StartSession()
        {
            StopSession();
            Config.Load();
            DefaultInteractions.Register();
            InteractionEngine.Start();
            Loadout.Start();
            PrSearchWatch.Start();
            try { PrGrab.LogKeybinds(); } catch { }
            Game.LogTrivial("[DELIB_Interactions] v" + typeof(Main).Assembly.GetName().Version +
                " loaded. Hold " + Config.InteractionKey + " to interact.");
        }

        private static void StopSession()
        {
            try { PrSearchWatch.Stop(); } catch { }
            try { Loadout.Stop(); } catch { }
            try { InteractionEngine.Stop(); } catch { }
            try { DefaultInteractions.Cleanup(); } catch { }
            InteractionApi.ClearAll();
        }

        [ConsoleCommand("Gives the DELIB_Interactions duty loadout now (if enabled in the INI).")]
        public static void DELIB_Loadout_Give()
        {
            Loadout.GiveNowFromConsole();
            Game.Console.Print("DELIB_Interactions: duty loadout will be applied in a moment.");
        }

        [ConsoleCommand("Shows the DELIB_Interactions status.")]
        public static void DELIB_Interactions_Status()
        {
            Game.Console.Print("DELIB_Interactions: hold " + Config.InteractionKey +
                " for interaction mode. Range: " + Config.Range + "m.");
            try { Game.Console.Print("DELIB_Interactions: " + InteractionEngine.DiagnosticsText()); }
            catch (Exception ex) { Game.Console.Print("DELIB_Interactions: diagnostics failed: " + ex.Message); }
        }
    }
}
