using System;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// Animation helpers: dictionaries are checked with DOES_ANIM_DICT_EXIST, requested with a
    /// timeout, and every Play has a matching Stop for cleanup when an action is interrupted.
    /// </summary>
    internal static class Anim
    {
        // TASK_PLAY_ANIM flags
        internal const int Normal = 0;
        internal const int Loop = 1;
        internal const int UpperBodyLoop = 1 | 16 | 32; // loop, upper body only, keep movement

        internal static bool Load(string dict, int timeoutMs = 2500)
        {
            try
            {
                if (!NativeFunction.Natives.DOES_ANIM_DICT_EXIST<bool>(dict))
                {
                    Game.LogTrivial("[DELIB_Interactions] anim dict missing: " + dict);
                    return false;
                }
                if (NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>(dict)) return true;
                NativeFunction.Natives.REQUEST_ANIM_DICT(dict);
                uint deadline = Game.GameTime + (uint)timeoutMs;
                while (Game.GameTime < deadline)
                {
                    if (NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>(dict)) return true;
                    GameFiber.Yield();
                }
                Game.LogTrivial("[DELIB_Interactions] anim dict timed out: " + dict);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] anim load failed (" + dict + "): " + ex.Message); }
            return false;
        }

        /// <summary>Clip length in ms, or the fallback when the clip can't be measured.</summary>
        internal static int DurationMs(string dict, string clip, int fallbackMs)
        {
            try
            {
                float s = NativeFunction.Natives.GET_ANIM_DURATION<float>(dict, clip);
                if (s > 0.05f) return (int)(s * 1000f);
            }
            catch { }
            return fallbackMs;
        }

        internal static bool Play(Ped ped, string dict, string clip, int durationMs, int flags, float blendIn = 4f, float blendOut = -4f)
        {
            if (ped == null || !ped.Exists() || !Load(dict)) return false;
            try
            {
                NativeFunction.Natives.TASK_PLAY_ANIM(ped, dict, clip, blendIn, blendOut, durationMs, flags, 0f, false, false, false);
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] anim play failed (" + dict + "/" + clip + "): " + ex.Message);
                return false;
            }
        }

        internal static bool IsPlaying(Ped ped, string dict, string clip)
        {
            try { return ped != null && ped.Exists() && NativeFunction.Natives.IS_ENTITY_PLAYING_ANIM<bool>(ped, dict, clip, 3); }
            catch { return false; }
        }

        internal static void Stop(Ped ped, string dict, string clip)
        {
            try
            {
                if (IsPlaying(ped, dict, clip)) NativeFunction.Natives.STOP_ANIM_TASK(ped, dict, clip, -4f);
            }
            catch { }
        }

        internal static bool Scenario(Ped ped, string scenario)
        {
            try
            {
                if (ped == null || !ped.Exists()) return false;
                NativeFunction.Natives.TASK_START_SCENARIO_IN_PLACE(ped, scenario, 0, true);
                return true;
            }
            catch { return false; }
        }

        /// <summary>The player is trying to walk away (movement input), which cancels a running action.</summary>
        internal static bool PlayerWantsOut()
        {
            try
            {
                return NativeFunction.Natives.IS_CONTROL_PRESSED<bool>(0, 32) || NativeFunction.Natives.IS_CONTROL_PRESSED<bool>(0, 33) ||
                       NativeFunction.Natives.IS_CONTROL_PRESSED<bool>(0, 34) || NativeFunction.Natives.IS_CONTROL_PRESSED<bool>(0, 35);
            }
            catch { return false; }
        }

        /// <summary>Sleeps up to ms, returning false as soon as keepGoing() fails.</summary>
        internal static bool Wait(int ms, Func<bool> keepGoing)
        {
            uint end = Game.GameTime + (uint)Math.Max(0, ms);
            while (Game.GameTime < end)
            {
                if (!keepGoing()) return false;
                GameFiber.Sleep(100);
            }
            return keepGoing();
        }

        /// <summary>Heading that looks from 'from' toward 'to'.</summary>
        internal static float HeadingTo(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float h = (float)(Math.Atan2(-d.X, d.Y) * 180.0 / Math.PI);
            return h < 0 ? h + 360f : h;
        }

        /// <summary>Walks a ped to a point and waits (true if it got there).</summary>
        internal static bool WalkTo(Ped ped, Vector3 point, float finalHeading, int timeoutMs, Func<bool> keepGoing, float tolerance = 0.45f)
        {
            try { NativeFunction.Natives.TASK_GO_STRAIGHT_TO_COORD(ped, point.X, point.Y, point.Z, 1.0f, timeoutMs, finalHeading, 0.1f); }
            catch { return false; }
            uint end = Game.GameTime + (uint)timeoutMs;
            GameFiber.Sleep(150);
            while (Game.GameTime < end)
            {
                if (!keepGoing()) return false;
                if (ped.Position.DistanceTo2D(point) <= tolerance) return true;
                GameFiber.Sleep(100);
            }
            return ped.Position.DistanceTo2D(point) <= tolerance + 0.4f;
        }

        internal static bool NavTo(Ped ped, Vector3 point, int timeoutMs, Func<bool> keepGoing, float tolerance = 0.6f)
        {
            try { NativeFunction.Natives.TASK_FOLLOW_NAV_MESH_TO_COORD(ped, point.X, point.Y, point.Z, 1.0f, timeoutMs, 0.25f, 0, 40000f); }
            catch { return false; }
            uint end = Game.GameTime + (uint)timeoutMs;
            GameFiber.Sleep(150);
            while (Game.GameTime < end)
            {
                if (!keepGoing()) return false;
                if (ped.Position.DistanceTo2D(point) <= tolerance) return true;
                GameFiber.Sleep(100);
            }
            return ped.Position.DistanceTo2D(point) <= tolerance + 0.5f;
        }
    }
}