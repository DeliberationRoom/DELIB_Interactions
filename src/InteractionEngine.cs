using System;
using System.Collections.Generic;
using System.Drawing;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    internal sealed class InteractionDot
    {
        internal PointF Screen;
        internal bool Focused;
        internal bool InRange;
        internal string[] Options;
        internal int HoveredOption = -1;
    }

    internal static partial class InteractionEngine
    {
        private const float FocusRadius = 48f;
        private const float RowHeight = 28f;
        private const float PanelOffsetX = 18f;
        private const ulong SetMouseCursorActiveThisFrameHash = 0xAAE7CE1D63167423;

        private static readonly object Sync = new object();
        private static bool _running;
        private static GameFiber _fiber;
        private static GameFiber _actionFiber;
        private static uint _lastBusyNotice;
        private static bool _active;
        private static List<InteractionDot> _snapshot = new List<InteractionDot>();
        private static PointF _cursor;
        private static bool _wasMouseDown;
        private static Entity _focusedEntity;
        private static Texture _handIcon;
        private static Texture _handIconActive;
        private static Texture _handIconFar;

        // Heartbeat / diagnostics (read by the DELIB_Interactions_Status console command).
        private static long _tickCount;
        private static int _lastTickTickCount;
        private static long _loopErrors;
        private static string _lastLoopError;
        private static uint _lastBlockedLog;
        private static uint _holdUntilKeysUpSince;
        private const uint HoldUntilKeysUpTimeoutMs = 2000;
        private const uint BlockedLogIntervalMs = 5000;

        internal static void Start()
        {
            Stop();
            _handIcon = LoadTexture(@"plugins\LSPDFR\DELIB_Interactions\hand.png");
            _handIconActive = LoadTexture(@"plugins\LSPDFR\DELIB_Interactions\hand_active.png");
            _handIconFar = LoadTexture(@"plugins\LSPDFR\DELIB_Interactions\hand_far.png");
            _running = true;
            Game.RawFrameRender += Render;
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_Interactions engine");
        }

        private static Texture LoadTexture(string path)
        {
            try { return Game.CreateTextureFromFile(path); }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] failed to load texture '" + path + "': " + ex);
                return null;
            }
        }

        internal static void Stop()
        {
            _running = false;
            _active = false;
            _selfActive = false;
            Game.RawFrameRender -= Render;
            GameFiber action = _actionFiber;
            _actionFiber = null;
            try { if (action != null && action.IsAlive) action.Abort(); } catch { }
            GameFiber main = _fiber;
            _fiber = null;
            try { if (main != null && main.IsAlive) main.Abort(); } catch { }
        }

        /// <summary>Don't take over the interaction key while the console, pause menu, a cutscene or the phone is up.</summary>
        private static bool IsUiBlocked()
        {
            return UiBlockedReason() != null;
        }

        /// <summary>Why the interaction key is ignored right now, or null when it isn't.</summary>
        private static string UiBlockedReason()
        {
            try
            {
                if (Game.Console.IsOpen) return "RPH console open";
                if (Game.IsPaused) return "game paused";
                if (NativeFunction.Natives.IS_PAUSE_MENU_ACTIVE<bool>()) return "pause menu active";
                string cutscene = CutsceneBlockReason();
                if (cutscene != null) return cutscene;
                Ped player = Game.LocalPlayer.Character;
                if (player != null && player.Exists() && NativeFunction.Natives.IS_PED_RUNNING_MOBILE_PHONE_TASK<bool>(player)) return "phone";
                // Look-at sniff (and bite targeting) need the camera; don't open a world/self menu over them.
                if (K9Bridge.IsTargeting()) return "K9 targeting";
            }
            catch { } // same as before: a failed check does not block the menu
            return null;
        }

        private static bool _cutsceneFlagWithControlLogged;

        /// <summary>
        /// Cutscenes only block the menu when one is really playing AND the player has no control.
        /// IS_CUTSCENE_ACTIVE alone can stay true with no cutscene on screen (seen 12/8 11:41 PM onward),
        /// which used to refuse every Left Alt press.
        /// </summary>
        private static string CutsceneBlockReason()
        {
            bool playing = NativeFunction.Natives.IS_CUTSCENE_PLAYING<bool>();
            bool active = NativeFunction.Natives.IS_CUTSCENE_ACTIVE<bool>();
            bool control = NativeFunction.Natives.IS_PLAYER_CONTROL_ON<bool>(Game.LocalPlayer);
            string flags = "IS_CUTSCENE_PLAYING=" + playing + ", IS_CUTSCENE_ACTIVE=" + active + ", IS_PLAYER_CONTROL_ON=" + control;
            if (playing && !control) return "cutscene (" + flags + ")";
            if ((playing || active) && !_cutsceneFlagWithControlLogged)
            {
                _cutsceneFlagWithControlLogged = true;
                Game.LogTrivial("[DELIB_Interactions] cutscene flag set but not blocking the menu (" + flags + "). Logged once per session.");
            }
            return null;
        }

        private static bool PlayerInVehicle()
        {
            try
            {
                Ped player = Game.LocalPlayer.Character;
                return player != null && player.Exists() && player.IsInAnyVehicle(false);
            }
            catch { return false; }
        }

        /// <summary>One line for the DELIB_Interactions_Status console command.</summary>
        internal static string DiagnosticsText()
        {
            bool alive = false;
            try { alive = _fiber != null && _fiber.IsAlive; } catch { }
            string age = _tickCount == 0 ? "never ticked" :
                unchecked(Environment.TickCount - _lastTickTickCount) + " ms ago";
            string mode = _selfActive ? "self" : (_active ? "world" : "closed");
            string blocked = UiBlockedReason() ?? "no";
            return "engine fiber alive=" + alive + ", running=" + _running + ", ticks=" + _tickCount +
                ", last tick " + age + ", menu=" + mode + ", holdUntilKeysUp=" + _holdUntilKeysUp +
                ", ui blocked=" + blocked + ", loop errors=" + _loopErrors +
                (_lastLoopError != null ? " (last: " + _lastLoopError + ")" : "");
        }

        private sealed class Candidate
        {
            internal Entity Entity;
            internal List<InteractionOption> Options;
        }

        private enum Mode { None, World, Self }

        // With a self-menu modifier configured, wait this long after Left Alt goes down before opening the
        // world menu, so Shift pressed a hair after Alt doesn't flash the world menu first.
        private const uint WorldGraceMs = 90;

        private static void UpdateLoop()
        {
            var candidates = new List<Candidate>();
            uint lastScan = 0;
            bool scanned = false;
            uint altDownSince = 0;

            while (_running)
            {
                _tickCount++;
                _lastTickTickCount = Environment.TickCount;
                try
                {
                    LoopTick(candidates, ref lastScan, ref scanned, ref altDownSince);
                }
                catch (System.Threading.ThreadAbortException) { throw; }
                catch (Exception ex)
                {
                    _loopErrors++;
                    _lastLoopError = ex.GetType().Name + ": " + ex.Message;
                    Game.LogTrivial("[DELIB_Interactions] engine loop error #" + _loopErrors + " (loop kept alive): " + ex);
                    // Reset transient menu state so a half-finished tick can't leave a menu stuck open.
                    try
                    {
                        _active = false;
                        _focusedEntity = null;
                        candidates.Clear();
                        scanned = false;
                        lock (Sync) { _snapshot = new List<InteractionDot>(); }
                        SelfClose();
                    }
                    catch { }
                    GameFiber.Sleep(250);
                }
            }
        }

        private static void LoopTick(List<Candidate> candidates, ref uint lastScan, ref bool scanned, ref uint altDownSince)
        {
                // Diagnostic only: notice a stuck cutscene flag even when Left Alt isn't held.
                try { CutsceneBlockReason(); } catch { }
                if (_holdUntilKeysUp)
                {
                    bool keysHeld = Game.IsKeyDownRightNow(Config.InteractionKey) || IsSelfModifierDown();
                    // Safety net: a missed key-up (e.g. released while alt-tabbed) must not lock the menu out forever.
                    bool timedOut = unchecked(Game.GameTime - _holdUntilKeysUpSince) >= HoldUntilKeysUpTimeoutMs;
                    if (!keysHeld || timedOut)
                    {
                        if (keysHeld)
                            Game.LogTrivial("[DELIB_Interactions] hold-until-keys-up timed out after " +
                                HoldUntilKeysUpTimeoutMs + " ms; menu input unlocked.");
                        _holdUntilKeysUp = false;
                    }
                    else
                    {
                        if (_selfActive) SelfClose();
                        if (_active)
                        {
                            _active = false;
                            _focusedEntity = null;
                            lock (Sync) { _snapshot = new List<InteractionDot>(); }
                        }
                        GameFiber.Yield();
                        return;
                    }
                }
                bool altDown = Game.IsKeyDownRightNow(Config.InteractionKey);
                Mode want = Mode.None;
                string blockedReason = altDown ? UiBlockedReason() : null;
                if (blockedReason != null && (_lastBlockedLog == 0 ||
                    unchecked(Game.GameTime - _lastBlockedLog) >= BlockedLogIntervalMs))
                {
                    _lastBlockedLog = Game.GameTime == 0 ? 1 : Game.GameTime;
                    Game.LogTrivial("[DELIB_Interactions] " + Config.InteractionKey +
                        " held but menu open refused: " + blockedReason + ".");
                }
                if (altDown && blockedReason == null)
                {
                    if (altDownSince == 0) altDownSince = Game.GameTime;
                    if (IsSelfModifierDown())
                    {
                        want = Mode.Self;
                    }
                    else if (_active || _selfActive || Config.SelfMenuModifier == System.Windows.Forms.Keys.None ||
                        Game.GameTime - altDownSince >= WorldGraceMs)
                    {
                        want = Mode.World;
                    }
                    else
                    {
                        GameFiber.Yield(); // still inside the grace window: neither menu yet
                        return;
                    }
                }
                else
                {
                    altDownSince = 0;
                }

                if (want != Mode.Self && _selfActive) SelfClose();

                if (want != Mode.World)
                {
                    if (_active)
                    {
                        _active = false;
                        _focusedEntity = null;
                        candidates.Clear();
                        scanned = false;
                        lock (Sync) { _snapshot = new List<InteractionDot>(); }
                    }
                    if (want == Mode.None)
                    {
                        if (Config.DisableReplayRecording)
                        {
                            // Needs to run every frame to keep the controls suppressed.
                            DisableReplayControls();
                            GameFiber.Yield();
                        }
                        else
                        {
                            GameFiber.Sleep(50);
                        }
                        return;
                    }
                }

                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists())
                {
                    GameFiber.Yield();
                    return;
                }

                if (want == Mode.Self)
                {
                    if (_active)
                    {
                        _active = false;
                        _focusedEntity = null;
                        candidates.Clear();
                        scanned = false;
                        lock (Sync) { _snapshot = new List<InteractionDot>(); }
                    }
                    bool selfOpening = !_selfActive;
                    try
                    {
                        SelfFrame(player);
                    }
                    catch (Exception ex)
                    {
                        Game.LogTrivial("[DELIB_Interactions] self menu frame failed: " + ex);
                    }
                    if (selfOpening && _selfActive)
                        Game.LogTrivial("[DELIB_Interactions] self menu opened: in vehicle=" + PlayerInVehicle() +
                            ", options shown=" + CountSelectableSelfItems() + ".");
                    GameFiber.Yield();
                    return;
                }

                bool worldOpening = !_active;
                if (!_active)
                {
                    Size startRes = Game.Resolution;
                    _cursor = new PointF(startRes.Width / 2f, startRes.Height / 2f);
                    // Swallow any button already held when interaction mode opens.
                    _wasMouseDown = true;
                }
                _active = true;
                SuppressControls();

                if (!scanned || Game.GameTime - lastScan > 250)
                {
                    Scan(player, candidates);
                    lastScan = Game.GameTime;
                    scanned = true;
                }

                if (worldOpening)
                {
                    int options = 0, inRange = 0;
                    foreach (Candidate c in candidates)
                    {
                        if (c.Options != null) options += c.Options.Count;
                        try
                        {
                            if (c.Entity != null && c.Entity.Exists() && (c.Entity == player.CurrentVehicle ||
                                c.Entity.Position.DistanceTo(player.Position) <= Config.InteractionDistance)) inRange++;
                        }
                        catch { }
                    }
                    Game.LogTrivial("[DELIB_Interactions] world menu opened: in vehicle=" + PlayerInVehicle() +
                        ", targets=" + candidates.Count + " (" + inRange + " in reach), options shown=" + options + ".");
                }

                try
                {
                    UpdateFrame(player, candidates);
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_Interactions] frame update failed: " + ex);
                }
                GameFiber.Yield();
            }

        private static bool IsSelfModifierDown()
        {
            System.Windows.Forms.Keys key = Config.SelfMenuModifier;
            if (key == System.Windows.Forms.Keys.None) return false;
            if (key == System.Windows.Forms.Keys.ShiftKey)
                return Game.IsKeyDownRightNow(System.Windows.Forms.Keys.LShiftKey) || Game.IsKeyDownRightNow(System.Windows.Forms.Keys.RShiftKey);
            if (key == System.Windows.Forms.Keys.ControlKey)
                return Game.IsKeyDownRightNow(System.Windows.Forms.Keys.LControlKey) || Game.IsKeyDownRightNow(System.Windows.Forms.Keys.RControlKey);
            return Game.IsKeyDownRightNow(key);
        }

        private static void DisableReplayControls()
        {
            try
            {
                // INPUT_REPLAY_START_STOP_RECORDING (288), _SECONDARY (289) and INPUT_SAVE_REPLAY_CLIP (337).
                NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, 288, true);
                NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, 289, true);
                NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, 337, true);
            }
            catch { }
        }

        private static void SuppressControls()
        {
            try
            {
                NativeFunction.CallByHash<int>(SetMouseCursorActiveThisFrameHash);
                // Look, attack/aim, melee, weapon-select, character wheel and
                // replay-recording controls stay disabled while interacting.
                int[] controls = { 1, 2, 14, 15, 16, 17, 19, 24, 25, 140, 141, 142, 257, 288, 289, 337 };
                for (int i = 0; i < controls.Length; i++)
                    NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, controls[i], true);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] control suppression failed: " + ex);
            }
        }

        private static void Scan(Ped player, List<Candidate> candidates)
        {
            candidates.Clear();
            foreach (Entity entity in World.GetEntities(player.Position, Config.Range,
                GetEntitiesFlags.ConsiderAllPeds | GetEntitiesFlags.ConsiderAllVehicles))
            {
                if (entity == null || !entity.Exists()) continue;
                if (entity == player) continue;

                List<InteractionOption> options = null;
                Ped ped = entity as Ped;
                if (ped != null)
                {
                    options = InteractionApi.GetPedOptions(ped);
                }
                else
                {
                    Vehicle vehicle = entity as Vehicle;
                    if (vehicle != null) options = InteractionApi.GetVehicleOptions(vehicle);
                }
                if (options == null || options.Count == 0) continue;
                candidates.Add(new Candidate { Entity = entity, Options = options });
            }
        }

        private static void UpdateFrame(Ped player, List<Candidate> candidates)
        {
            Size res = Game.Resolution;
            Vector3 camPos = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_COORD<Vector3>();
            Vector3 camRot = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_ROT<Vector3>(2);
            float fov = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_FOV<float>();

            double pitch = camRot.X * Math.PI / 180d;
            double yaw = camRot.Z * Math.PI / 180d;
            var forward = new Vector3(
                (float)(-Math.Sin(yaw) * Math.Cos(pitch)),
                (float)(Math.Cos(yaw) * Math.Cos(pitch)),
                (float)Math.Sin(pitch));
            var right = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0f);
            Vector3 up = Vector3.Cross(right, forward);

            float tanY = (float)Math.Tan(fov * Math.PI / 360d);
            float tanX = tanY * res.Width / (float)res.Height;

            // The game's own cursor input: proven to track correctly. The dot overlay
            // is drawn at the same position, above the option panels.
            MouseState mouse = Game.GetMouseState();
            float cursorX = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * res.Width;
            float cursorY = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * res.Height;
            _cursor = new PointF(cursorX, cursorY);
            PointF cursor = _cursor;

            var dots = new List<InteractionDot>();
            var dotCandidates = new List<Candidate>();
            foreach (Candidate candidate in candidates)
            {
                if (candidate.Entity == null || !candidate.Entity.Exists()) continue;
                PointF screen;
                if (!WorldToScreen(candidate.Entity.Position, camPos, right, forward, up, tanX, tanY, res, out screen))
                    continue;
                var labels = new string[candidate.Options.Count];
                for (int i = 0; i < labels.Length; i++) labels[i] = candidate.Options[i].Label;
                // The vehicle the player occupies is always within reach.
                bool inRange = candidate.Entity == player.CurrentVehicle ||
                    candidate.Entity.Position.DistanceTo(player.Position) <= Config.InteractionDistance;
                dots.Add(new InteractionDot { Screen = screen, Options = labels, InRange = inRange });
                dotCandidates.Add(candidate);
            }

            // Focus the in-range dot closest to the cursor; keep the current focus
            // while the cursor travels across its option panel.
            int focusIndex = -1;
            float best = FocusRadius;
            for (int i = 0; i < dots.Count; i++)
            {
                if (!dots[i].InRange) continue;
                float dx = dots[i].Screen.X - cursor.X;
                float dy = dots[i].Screen.Y - cursor.Y;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist < best) { best = dist; focusIndex = i; }
            }
            if (focusIndex < 0 && _focusedEntity != null)
            {
                for (int i = 0; i < dotCandidates.Count; i++)
                {
                    if (dotCandidates[i].Entity == _focusedEntity)
                    {
                        if (dots[i].InRange &&
                            GetPanelBounds(dots[i].Screen, dots[i].Options).Contains(cursor)) focusIndex = i;
                        break;
                    }
                }
            }
            _focusedEntity = focusIndex >= 0 ? dotCandidates[focusIndex].Entity : null;

            if (focusIndex >= 0)
            {
                InteractionDot focused = dots[focusIndex];
                focused.Focused = true;
                for (int i = 0; i < focused.Options.Length; i++)
                {
                    if (GetOptionRect(focused.Screen, focused.Options, i).Contains(cursor))
                    {
                        focused.HoveredOption = i;
                        break;
                    }
                }

                bool clicked = mouse.IsLeftButtonDown && !_wasMouseDown;

                if (clicked && focused.HoveredOption >= 0)
                {
                    InteractionOption option = dotCandidates[focusIndex].Options[focused.HoveredOption];
                    if (_actionFiber != null && _actionFiber.IsAlive)
                    {
                        // One action at a time: ignore double-clicks and clicks during a running action.
                        if (Game.GameTime - _lastBusyNotice > 1500)
                        {
                            _lastBusyNotice = Game.GameTime;
                            Game.DisplaySubtitle("~y~Finishing the current action...", 1200);
                        }
                    }
                    else
                    {
                        _actionFiber = GameFiber.StartNew(delegate
                        {
                            try { option.Execute(); }
                            catch (System.Threading.ThreadAbortException) { }
                            catch (Exception ex)
                            {
                                Game.LogTrivial("[DELIB_Interactions] option '" + option.Label + "' failed: " + ex);
                            }
                        }, "DELIB_Interactions action");
                    }
                }
            }

            _wasMouseDown = mouse.IsLeftButtonDown;

            lock (Sync)
            {
                _snapshot = dots;
            }
        }

        private static bool WorldToScreen(Vector3 world, Vector3 camPos, Vector3 right, Vector3 forward,
            Vector3 up, float tanX, float tanY, Size res, out PointF screen)
        {
            screen = PointF.Empty;
            Vector3 rel = world - camPos;
            float depth = Vector3.Dot(rel, forward);
            if (depth < 0.2f) return false;
            float lateral = Vector3.Dot(rel, right);
            float vertical = Vector3.Dot(rel, up);
            float nx = 0.5f + 0.5f * (lateral / (depth * tanX));
            float ny = 0.5f - 0.5f * (vertical / (depth * tanY));
            if (nx < -0.05f || nx > 1.05f || ny < -0.05f || ny > 1.05f) return false;
            screen = new PointF(nx * res.Width, ny * res.Height);
            return true;
        }

        private static float PanelWidth(string[] labels)
        {
            int max = 0;
            foreach (string label in labels)
                if (label != null && label.Length > max) max = label.Length;
            float width = 60f + max * 9f;
            return width < 140f ? 140f : (width > 320f ? 320f : width);
        }

        private static RectangleF GetOptionRect(PointF dot, string[] labels, int index)
        {
            return new RectangleF(dot.X + PanelOffsetX, dot.Y - 6f + index * RowHeight, PanelWidth(labels), RowHeight - 4f);
        }

        private static RectangleF GetPanelBounds(PointF dot, string[] labels)
        {
            return new RectangleF(dot.X - 10f, dot.Y - 16f, PanelOffsetX + PanelWidth(labels) + 26f,
                labels.Length * RowHeight + 24f);
        }

        private static void Render(object sender, GraphicsEventArgs e)
        {
            if (_selfActive) { RenderSelf(e); return; }
            if (!_active) return;
            List<InteractionDot> dots;
            lock (Sync)
            {
                dots = _snapshot;
            }

            try
            {
                Rage.Graphics g = e.Graphics;
                Size res = Game.Resolution;

                foreach (InteractionDot dot in dots)
                {
                    if (!dot.InRange)
                    {
                        // Visible but out of reach: small faded hand.
                        if (_handIconFar != null)
                            g.DrawTexture(_handIconFar, new RectangleF(dot.Screen.X - 10f, dot.Screen.Y - 10f, 20f, 20f));
                        else
                            g.DrawRectangle(new RectangleF(dot.Screen.X - 3f, dot.Screen.Y - 3f, 6f, 6f),
                                Color.FromArgb(110, 255, 255, 255));
                        continue;
                    }

                    if (!dot.Focused)
                    {
                        if (_handIcon != null)
                            g.DrawTexture(_handIcon, new RectangleF(dot.Screen.X - 13f, dot.Screen.Y - 13f, 26f, 26f));
                        else
                            g.DrawRectangle(new RectangleF(dot.Screen.X - 4f, dot.Screen.Y - 4f, 8f, 8f),
                                Color.FromArgb(210, 255, 255, 255));
                        continue;
                    }

                    Texture icon = _handIconActive != null ? _handIconActive : _handIcon;
                    if (icon != null)
                        g.DrawTexture(icon, new RectangleF(dot.Screen.X - 19f, dot.Screen.Y - 19f, 38f, 38f));
                    else
                        g.DrawRectangle(new RectangleF(dot.Screen.X - 7f, dot.Screen.Y - 7f, 14f, 14f),
                            Color.FromArgb(255, 57, 130, 181));

                    // Connector from the hand to the option panel.
                    g.DrawRectangle(new RectangleF(dot.Screen.X + 12f, dot.Screen.Y - 1f, PanelOffsetX - 10f, 2f),
                        Color.FromArgb(200, 57, 130, 181));

                    // Backing card behind the option rows.
                    float width = PanelWidth(dot.Options);
                    g.DrawRectangle(new RectangleF(dot.Screen.X + PanelOffsetX - 6f, dot.Screen.Y - 12f,
                        width + 12f, dot.Options.Length * RowHeight + 16f), Color.FromArgb(200, 4, 10, 16));

                    for (int i = 0; i < dot.Options.Length; i++)
                    {
                        RectangleF rect = GetOptionRect(dot.Screen, dot.Options, i);
                        bool hovered = i == dot.HoveredOption;
                        g.DrawRectangle(rect, hovered
                            ? Color.FromArgb(245, 28, 65, 92)
                            : Color.FromArgb(235, 10, 22, 34));
                        g.DrawRectangle(new RectangleF(rect.X, rect.Y, 3f, rect.Height), hovered
                            ? Color.FromArgb(255, 130, 195, 240)
                            : Color.FromArgb(255, 57, 130, 181));
                        g.DrawText(dot.Options[i], "Arial", 14f, new PointF(rect.X + 12f, rect.Y + 3f),
                            hovered ? Color.White : Color.FromArgb(255, 190, 210, 224));
                    }
                }

                float hintWidth = 560f;
                var hintRect = new RectangleF(res.Width / 2f - hintWidth / 2f, res.Height - 54f, hintWidth, 26f);
                g.DrawRectangle(hintRect, Color.FromArgb(170, 4, 10, 16));
                g.DrawText("DELIB Interactions  -  hover a hand, click an option  -  release " +
                    Config.InteractionKey + " to exit", "Arial", 12f,
                    new PointF(hintRect.X + 14f, hintRect.Y + 5f), Color.FromArgb(235, 200, 220, 235));
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] render failed: " + ex);
            }
        }
    }
}
