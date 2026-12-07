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
            Game.LogTrivial("[DELIB_Interactions] v" + typeof(Main).Assembly.GetName().Version +
                " loaded. Hold " + Config.InteractionKey + " to interact.");
        }

        public override void Finally()
        {
            InteractionEngine.Stop();
            DefaultInteractions.Cleanup();
            Game.LogTrivial("[DELIB_Interactions] unloaded.");
        }

        [ConsoleCommand("Shows the DELIB_Interactions status.")]
        public static void DELIB_Interactions_Status()
        {
            Game.Console.Print("DELIB_Interactions: hold " + Config.InteractionKey +
                " for interaction mode. Range: " + Config.Range + "m.");
        }
    }
}
