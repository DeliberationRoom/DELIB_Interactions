using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Attributes;

namespace DELIB_Interactions
{
    public class Main : Plugin
    {
        public override void Initialize()
        {
            Config.Load();
            DefaultInteractions.Register();
            InteractionEngine.Start();
            Loadout.Start();
            Game.LogTrivial("[DELIB_Interactions] v" + typeof(Main).Assembly.GetName().Version +
                " loaded. Hold " + Config.InteractionKey + " to interact.");
        }

        public override void Finally()
        {
            Loadout.Stop();
            InteractionEngine.Stop();
            DefaultInteractions.Cleanup();
            Game.LogTrivial("[DELIB_Interactions] unloaded.");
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
        }
    }
}
