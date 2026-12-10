using System;
using System.Reflection;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Optional link to DELIB_Bodycam by reflection on DELIB_Bodycam.Api (no DLL reference). Same approach as the
    /// DELIB_K9 tablet's BodycamBridge: look through AppDomain.CurrentDomain's loaded assemblies. LSPDFR loads its
    /// plugins from plugins\LSPDFR into one domain, so both DELIB plugins see each other there.
    /// DELIB_Bodycam.Api: static bool IsRunning(), static bool IsRecording(), static void StartRecording(),
    /// static void StopRecording(). StopRecording goes through the camera's normal RequestStop, so the
    /// reason / report-number prompt still appears.
    /// </summary>
    internal static class BodycamBridge
    {
        private static Type _api;
        private static MethodInfo _isRunning, _isRecording, _start, _stop;
        private static int _lastCheck = int.MinValue / 2;
        private static int _lastStopTick = int.MinValue / 2;
        private static bool _loggedFound;

        private static void Refresh()
        {
            int now = Environment.TickCount;
            if (unchecked(now - _lastCheck) < 3000) return;
            _lastCheck = now;
            try
            {
                if (_api != null && _api.Assembly != null && Array.IndexOf(AppDomain.CurrentDomain.GetAssemblies(), _api.Assembly) >= 0) return;
                _api = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        if (a.GetName().Name != "DELIB_Bodycam") continue;
                        Type t = a.GetType("DELIB_Bodycam.Api", false);
                        if (t != null) { Bind(t); break; }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void Bind(Type t)
        {
            const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
            _isRunning = t.GetMethod("IsRunning", F, null, Type.EmptyTypes, null);
            _isRecording = t.GetMethod("IsRecording", F, null, Type.EmptyTypes, null);
            _start = t.GetMethod("StartRecording", F, null, Type.EmptyTypes, null);
            _stop = t.GetMethod("StopRecording", F, null, Type.EmptyTypes, null);
            if (_isRecording == null || _start == null || _stop == null) return;
            _api = t;
            if (!_loggedFound)
            {
                _loggedFound = true;
                Game.LogTrivial("[DELIB_Interactions] DELIB_Bodycam found; Bodycam slice added to the SELF menu.");
            }
        }

        private static bool CallBool(MethodInfo m, bool fallback)
        {
            if (m == null) return fallback;
            try { object r = m.Invoke(null, null); return r is bool ? (bool)r : fallback; }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] bodycam " + m.Name + " failed: " + ex.Message); return fallback; }
        }

        /// <summary>True when the Bodycam slice should show (Bodycam loaded and running).</summary>
        internal static bool Available(out bool recording)
        {
            recording = false;
            Refresh();
            if (_api == null) return false;
            if (!CallBool(_isRunning, true)) return false;
            recording = CallBool(_isRecording, false);
            // Just asked it to stop: the prompt/stop is applied on a later frame; keep the label on "Start" meanwhile.
            if (recording && unchecked(Environment.TickCount - _lastStopTick) < 1500) recording = false;
            return true;
        }

        /// <summary>Start or stop by the camera's current state. Stop goes through RequestStop, so the entry prompt still shows.</summary>
        internal static void Toggle()
        {
            bool recording;
            if (!Available(out recording)) { Game.DisplayNotification("~y~DELIB Interactions~w~: DELIB Bodycam is not running."); return; }
            try
            {
                if (recording)
                {
                    _stop.Invoke(null, null);
                    _lastStopTick = Environment.TickCount;
                }
                else _start.Invoke(null, null);
                Game.LogTrivial("[DELIB_Interactions] SELF menu: bodycam " + (recording ? "stop" : "start") + " requested.");
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] bodycam toggle failed: " + ex.Message); }
        }
    }
}
