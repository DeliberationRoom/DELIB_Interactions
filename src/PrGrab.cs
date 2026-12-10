using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// Policing Redefined's own grab/escort, triggered from the wheel by sending PR's keybinds.
    /// PR 1.0.0.5 has no public "start grab" API (PedAPI.IsPedGrabbed is read-only). From PR's code:
    ///  - Start: InputController.ProcessShortcuts -> InteractionSettings.IsGrabPressed (KeybindGrab +
    ///    KeybindGrabModifier, edge-triggered Game.IsKeyDown) -> GetNearestGrabablePed(3 m): the NEAREST
    ///    grabable ped within 3 m that the player faces (65 deg), not in combat/vehicle, not a cop/backup,
    ///    not surrendering on the ground or in another PR task -> new PedGrabTask.
    ///  - Let go: while PR is escorting, PedGrabTask.HandlePlayerInstanceInput releases on
    ///    IsOpenMenuPressed (KeybindOpenMenu + modifier). Near an open patrol-car door PR puts the ped in
    ///    that vehicle instead.
    /// So this sends PR's grab combo to start and PR's open-menu combo to let go.
    /// </summary>
    internal static class PrGrab
    {
        private const string PrIniRelative = @"plugins\LSPDFR\PolicingRedefined\Settings\InteractionSettings.ini";
        internal const float PrGrabRadius = 3f;          // GetNearestGrabablePed(ped, 3)
        private const float PrFacingConeDegrees = 65f;   // IsFacingPed(player, ped, 65)
        private const int PollMs = 1500;
        private const int KeyHoldMs = 70;

        internal struct Combo
        {
            internal Keys Key;
            internal Keys Modifier; // Keys.None = no modifier
            internal string Source;
            internal bool Valid { get { return Key != Keys.None; } }
            public override string ToString()
            {
                if (!Valid) return "(none)";
                return (Modifier != Keys.None ? Modifier + "+" : "") + Key;
            }
        }

        // ---------------- Keybind discovery ----------------

        private static Dictionary<string, string> ReadPrKeybinds()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(Directory.GetCurrentDirectory(), PrIniRelative);
                if (!File.Exists(path)) return map;
                string section = "";
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("//") || line.StartsWith(";") || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim(); continue; }
                    if (!section.Equals("Keybind", StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] PR grab: couldn't read PR's InteractionSettings.ini: " + ex.Message);
            }
            return map;
        }

        private static bool ParseKey(string text, out Keys key)
        {
            key = Keys.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            int n;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { key = (Keys)n; return true; }
            Keys k;
            if (Enum.TryParse(text, true, out k)) { key = k; return true; }
            return false;
        }

        /// <summary>Combo for starting PR's grab. INI override wins; otherwise PR's own KeybindGrab(+Modifier).</summary>
        internal static Combo GrabCombo()
        {
            return Resolve(Config.PRGrabKey, Config.PRGrabModifier, "KeybindGrab", "KeybindGrabModifier");
        }

        /// <summary>Combo for letting go of PR's grab (PR uses its open-menu key for that).</summary>
        internal static Combo ReleaseCombo()
        {
            return Resolve(Config.PRReleaseKey, Config.PRReleaseModifier, "KeybindOpenMenu", "KeybindOpenMenuModifier");
        }

        private static Combo Resolve(string iniKey, string iniMod, string prKeyName, string prModName)
        {
            var c = new Combo { Key = Keys.None, Modifier = Keys.None, Source = "none" };
            Keys k, m;
            if (!string.IsNullOrWhiteSpace(iniKey) && ParseKey(iniKey, out k) && k != Keys.None)
            {
                c.Key = k;
                if (ParseKey(iniMod, out m)) c.Modifier = m;
                c.Source = "DELIB_Interactions.ini [Grab]";
                return c;
            }
            Dictionary<string, string> pr = ReadPrKeybinds();
            string v, mv;
            if (pr.TryGetValue(prKeyName, out v) && ParseKey(v, out k) && k != Keys.None)
            {
                c.Key = k;
                if (pr.TryGetValue(prModName, out mv) && ParseKey(mv, out m)) c.Modifier = m;
                c.Source = "PR InteractionSettings.ini";
            }
            return c;
        }

        internal static void LogKeybinds()
        {
            Combo g = GrabCombo(), r = ReleaseCombo();
            Game.LogTrivial("[DELIB_Interactions] PR grab: start combo " + g + " (" + g.Source + "), let-go combo " + r + " (" + r.Source + ").");
        }

        // ---------------- SendInput (scan codes) ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT { internal uint type; internal InputUnion U; }
        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] internal KEYBDINPUT ki;
            [FieldOffset(0)] internal MOUSEINPUT mi;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT { internal ushort wVk; internal ushort wScan; internal uint dwFlags; internal uint time; internal UIntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT { internal int dx; internal int dy; internal uint mouseData; internal uint dwFlags; internal uint time; internal UIntPtr dwExtraInfo; }

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        private static bool IsExtended(Keys k)
        {
            switch (k)
            {
                case Keys.RControlKey: case Keys.RMenu: case Keys.Insert: case Keys.Delete: case Keys.Home: case Keys.End:
                case Keys.PageUp: case Keys.PageDown: case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right:
                case Keys.NumLock: case Keys.Divide: case Keys.Snapshot:
                    return true;
                default: return false;
            }
        }

        private static INPUT KeyEvent(Keys k, bool up)
        {
            ushort scan = (ushort)MapVirtualKey((uint)k, 0);
            uint flags = KEYEVENTF_SCANCODE | (up ? KEYEVENTF_KEYUP : 0) | (IsExtended(k) ? KEYEVENTF_EXTENDEDKEY : 0);
            var i = new INPUT { type = INPUT_KEYBOARD };
            i.U.ki = new KEYBDINPUT { wVk = 0, wScan = scan, dwFlags = flags, time = 0, dwExtraInfo = UIntPtr.Zero };
            return i;
        }

        private static bool PhysicallyDown(Keys k)
        {
            if (k == Keys.None) return false;
            return (GetAsyncKeyState((int)k) & 0x8000) != 0;
        }

        private static bool GameIsForeground()
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            }
            catch { return true; }
        }

        /// <summary>Press modifier (if any), tap key, release modifier. Keys the player already holds are left alone.</summary>
        private static bool SendCombo(Combo c, out string why)
        {
            why = null;
            if (!c.Valid) { why = "no keybind"; return false; }
            if (!GameIsForeground()) { why = "GTA isn't the foreground window"; return false; }
            bool modHeld = PhysicallyDown(c.Modifier);
            bool keyHeld = PhysicallyDown(c.Key);
            try
            {
                if (c.Modifier != Keys.None && !modHeld)
                {
                    SendInput(1, new[] { KeyEvent(c.Modifier, false) }, Marshal.SizeOf(typeof(INPUT)));
                    GameFiber.Sleep(40);
                }
                if (!keyHeld) SendInput(1, new[] { KeyEvent(c.Key, false) }, Marshal.SizeOf(typeof(INPUT)));
                GameFiber.Sleep(KeyHoldMs);
                if (!keyHeld) SendInput(1, new[] { KeyEvent(c.Key, true) }, Marshal.SizeOf(typeof(INPUT)));
                GameFiber.Sleep(30);
                if (c.Modifier != Keys.None && !modHeld)
                    SendInput(1, new[] { KeyEvent(c.Modifier, true) }, Marshal.SizeOf(typeof(INPUT)));
                return true;
            }
            catch (Exception ex)
            {
                // Never leave a simulated modifier stuck down.
                try
                {
                    if (!keyHeld) SendInput(1, new[] { KeyEvent(c.Key, true) }, Marshal.SizeOf(typeof(INPUT)));
                    if (c.Modifier != Keys.None && !modHeld) SendInput(1, new[] { KeyEvent(c.Modifier, true) }, Marshal.SizeOf(typeof(INPUT)));
                }
                catch { }
                why = ex.Message;
                return false;
            }
        }

        // ---------------- Checks ----------------

        private static float AngleTo(Ped from, Ped to)
        {
            float want = Anim.HeadingTo(from.Position, to.Position);
            float d = Math.Abs(want - from.Heading) % 360f;
            return d > 180f ? 360f - d : d;
        }

        /// <summary>Turns the player to face the ped if they aren't inside PR's facing cone.</summary>
        private static void FaceTarget(Ped player, Ped ped)
        {
            try
            {
                if (AngleTo(player, ped) <= PrFacingConeDegrees * 0.6f) return;
                NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(player, ped, 600);
                uint deadline = Game.GameTime + 900;
                while (Game.GameTime < deadline && ped.Exists() && AngleTo(player, ped) > 15f) GameFiber.Sleep(50);
                GameFiber.Sleep(50);
            }
            catch { }
        }

        /// <summary>Another human ped closer to the player than the target, inside PR's 3 m radius (PR grabs the nearest).</summary>
        private static bool CloserPedExists(Ped player, Ped target)
        {
            try
            {
                float targetDist = player.Position.DistanceTo(target.Position);
                foreach (Entity e in World.GetEntities(player.Position, PrGrabRadius, GetEntitiesFlags.ConsiderHumanPeds))
                {
                    Ped p = e as Ped;
                    if (p == null || !p.Exists() || p == player || p == target || !p.IsAlive) continue;
                    if (p.IsInAnyVehicle(false)) continue;
                    if (p.Position.DistanceTo(player.Position) < targetDist - 0.05f) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool WaitFor(Ped ped, bool grabbed, int timeoutMs)
        {
            uint deadline = Game.GameTime + (uint)timeoutMs;
            while (true)
            {
                if (!ped.Exists()) return false;
                if (PRBridge.IsPedGrabbed(ped) == grabbed) return true;
                if (Game.GameTime >= deadline) return false;
                GameFiber.Sleep(100);
            }
        }

        // ---------------- Actions ----------------

        /// <summary>Wheel "Grab": start PR's escort on this ped.</summary>
        internal static void StartEscort(Ped ped)
        {
            if (ped == null || !ped.Exists() || ped.IsDead) return;
            if (!PRBridge.IsLoaded())
            {
                Game.DisplayNotification("~r~DELIB Interactions~w~: Grab needs ~b~Policing Redefined~w~, which isn't loaded.");
                return;
            }
            Ped player = Game.LocalPlayer.Character;
            if (player == null || !player.Exists() || player.IsDead) return;
            if (player.IsInAnyVehicle(false))
            {
                Game.DisplayNotification("~y~DELIB Interactions~w~: get out of the vehicle to grab this person.");
                return;
            }
            if (PRBridge.IsPedGrabbed(ped)) return; // wheel shows Release instead

            Combo combo = GrabCombo();
            if (!combo.Valid)
            {
                Game.LogTrivial("[DELIB_Interactions] PR grab: no grab keybind found (PR ini unreadable and [Grab] PRGrabKey empty).");
                Game.DisplayNotification("~r~DELIB Interactions~w~: couldn't find Policing Redefined's grab key. Set ~y~PRGrabKey~w~ in DELIB_Interactions.ini [Grab].");
                return;
            }
            if (player.Position.DistanceTo(ped.Position) >= PrGrabRadius - 0.2f)
            {
                Game.LogTrivial("[DELIB_Interactions] PR grab: target is " + player.Position.DistanceTo(ped.Position).ToString("0.0") + " m away; PR needs under 3 m.");
                Game.DisplayNotification("~y~DELIB Interactions~w~: PR escort didn't start - get closer/face the suspect.");
                return;
            }

            // The wheel is still up while Left Alt is held; close it first so our simulated keys (and PR's
            // modifier) can't interact with the menu.
            InteractionEngine.DismissForOutsideAction();
            GameFiber.Sleep(150);

            FaceTarget(player, ped);
            bool closer = CloserPedExists(player, ped);

            string why;
            if (!SendCombo(combo, out why))
            {
                Game.LogTrivial("[DELIB_Interactions] PR grab: couldn't send " + combo + ": " + why);
                Game.DisplayNotification("~r~DELIB Interactions~w~: couldn't send Policing Redefined's grab key (" + why + ").");
                return;
            }
            Game.LogTrivial("[DELIB_Interactions] PR grab: sent " + combo + " (" + combo.Source + ").");

            if (WaitFor(ped, true, PollMs))
            {
                Game.LogTrivial("[DELIB_Interactions] PR grab: Policing Redefined is escorting the target.");
                return;
            }
            string extra = closer ? " (another person is closer to you; PR grabs the nearest one)" : "";
            Game.LogTrivial("[DELIB_Interactions] PR grab: target not grabbed within " + PollMs + " ms" + extra + ".");
            Game.DisplayNotification("~y~DELIB Interactions~w~: PR escort didn't start - get closer/face the suspect." +
                (closer ? "~n~~w~Someone else is closer to you; PR grabs the nearest person." : ""));
        }

        /// <summary>Wheel "Release": let go of PR's escort (PR's open-menu key while escorting).</summary>
        internal static void ReleaseEscort(Ped ped)
        {
            if (ped == null || !ped.Exists()) return;
            if (!PRBridge.IsPedGrabbed(ped)) return;
            Combo combo = ReleaseCombo();
            if (!combo.Valid)
            {
                Game.LogTrivial("[DELIB_Interactions] PR release: no let-go keybind found.");
                Game.DisplayNotification("~r~DELIB Interactions~w~: couldn't find Policing Redefined's let-go key. Set ~y~PRReleaseKey~w~ in DELIB_Interactions.ini [Grab].");
                return;
            }
            InteractionEngine.DismissForOutsideAction();
            GameFiber.Sleep(150);

            string why;
            if (!SendCombo(combo, out why))
            {
                Game.LogTrivial("[DELIB_Interactions] PR release: couldn't send " + combo + ": " + why);
                Game.DisplayNotification("~r~DELIB Interactions~w~: couldn't send Policing Redefined's let-go key (" + why + ").");
                return;
            }
            Game.LogTrivial("[DELIB_Interactions] PR release: sent " + combo + " (" + combo.Source + ").");
            if (WaitFor(ped, false, PollMs))
                Game.LogTrivial("[DELIB_Interactions] PR release: Policing Redefined let go.");
            else
            {
                Game.LogTrivial("[DELIB_Interactions] PR release: still grabbed after " + PollMs + " ms.");
                Game.DisplayNotification("~y~DELIB Interactions~w~: PR didn't let go. Press PR's " + combo + " key.");
            }
        }
    }
}

