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
        internal string[] Options;
        internal int HoveredOption = -1;
    }

    internal static class InteractionEngine
    {
        private const float FocusRadius = 48f;
        private const float RowHeight = 28f;
        private const float PanelOffsetX = 18f;
        private const ulong SetMouseCursorActiveThisFrameHash = 0xAAE7CE1D63167423;

        private static readonly object Sync = new object();
        private static bool _running;
        private static GameFiber _fiber;
        private static bool _active;
        private static List<InteractionDot> _snapshot = new List<InteractionDot>();
        private static Entity _focusedEntity;

        internal static void Start()
        {
            _running = true;
            Game.RawFrameRender += Render;
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_Interactions engine");
        }

        internal static void Stop()
        {
            _running = false;
            _active = false;
            Game.RawFrameRender -= Render;
            if (_fiber != null) { _fiber.Abort(); _fiber = null; }
        }

        private sealed class Candidate
        {
            internal Entity Entity;
            internal List<InteractionOption> Options;
        }

        private static void UpdateLoop()
        {
            var candidates = new List<Candidate>();
            uint lastScan = 0;
            bool scanned = false;

            while (_running)
            {
                if (!Game.IsKeyDownRightNow(Config.InteractionKey))
                {
                    if (_active)
                    {
                        _active = false;
                        _focusedEntity = null;
                        candidates.Clear();
                        scanned = false;
                        lock (Sync) { _snapshot = new List<InteractionDot>(); }
                    }
                    GameFiber.Sleep(50);
                    continue;
                }

                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists())
                {
                    GameFiber.Yield();
                    continue;
                }

                _active = true;
                SuppressControls();

                if (!scanned || Game.GameTime - lastScan > 250)
                {
                    Scan(player, candidates);
                    lastScan = Game.GameTime;
                    scanned = true;
                }

                try
                {
                    UpdateFrame(candidates);
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_Interactions] frame update failed: " + ex);
                }
                GameFiber.Yield();
            }
        }

        private static void SuppressControls()
        {
            try
            {
                NativeFunction.CallByHash<int>(SetMouseCursorActiveThisFrameHash);
                // Look, attack/aim, melee, weapon-select, character wheel and
                // replay-recording controls stay disabled while interacting.
                int[] controls = { 1, 2, 14, 15, 16, 17, 19, 24, 25, 140, 141, 142, 257, 289, 290, 337 };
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
            Vehicle playerVehicle = player.CurrentVehicle;
            foreach (Entity entity in World.GetEntities(player.Position, Config.Range,
                GetEntitiesFlags.ConsiderAllPeds | GetEntitiesFlags.ConsiderAllVehicles))
            {
                if (entity == null || !entity.Exists()) continue;
                if (entity == player) continue;
                if (playerVehicle != null && entity == playerVehicle) continue;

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

        private static void UpdateFrame(List<Candidate> candidates)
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

            float cursorX = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * res.Width;
            float cursorY = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * res.Height;
            var cursor = new PointF(cursorX, cursorY);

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
                dots.Add(new InteractionDot { Screen = screen, Options = labels });
                dotCandidates.Add(candidate);
            }

            // Focus the dot closest to the cursor; keep the current focus while the
            // cursor travels across its option panel.
            int focusIndex = -1;
            float best = FocusRadius;
            for (int i = 0; i < dots.Count; i++)
            {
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
                        if (GetPanelBounds(dots[i].Screen, dots[i].Options).Contains(cursor)) focusIndex = i;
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

                bool clicked = false;
                try
                {
                    clicked = NativeFunction.Natives.IS_DISABLED_CONTROL_JUST_PRESSED<bool>(0, 237) ||
                              NativeFunction.Natives.IS_CONTROL_JUST_PRESSED<bool>(0, 237);
                }
                catch { }

                if (clicked && focused.HoveredOption >= 0)
                {
                    InteractionOption option = dotCandidates[focusIndex].Options[focused.HoveredOption];
                    GameFiber.StartNew(delegate
                    {
                        try { option.Execute(); }
                        catch (Exception ex)
                        {
                            Game.LogTrivial("[DELIB_Interactions] option '" + option.Label + "' failed: " + ex);
                        }
                    }, "DELIB_Interactions action");
                }
            }

            lock (Sync) { _snapshot = dots; }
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
            if (!_active) return;
            List<InteractionDot> dots;
            lock (Sync) { dots = _snapshot; }

            try
            {
                Rage.Graphics g = e.Graphics;
                Size res = Game.Resolution;

                foreach (InteractionDot dot in dots)
                {
                    if (!dot.Focused)
                    {
                        g.DrawRectangle(new RectangleF(dot.Screen.X - 4f, dot.Screen.Y - 4f, 8f, 8f),
                            Color.FromArgb(210, 255, 255, 255));
                        continue;
                    }

                    g.DrawRectangle(new RectangleF(dot.Screen.X - 7f, dot.Screen.Y - 7f, 14f, 14f),
                        Color.FromArgb(255, 57, 130, 181));

                    for (int i = 0; i < dot.Options.Length; i++)
                    {
                        RectangleF rect = GetOptionRect(dot.Screen, dot.Options, i);
                        bool hovered = i == dot.HoveredOption;
                        g.DrawRectangle(rect, hovered
                            ? Color.FromArgb(240, 28, 65, 92)
                            : Color.FromArgb(220, 8, 18, 28));
                        g.DrawText(dot.Options[i], "Arial", 14f, new PointF(rect.X + 10f, rect.Y + 3f),
                            hovered ? Color.White : Color.FromArgb(255, 190, 210, 224));
                    }
                }

                g.DrawText("DELIB Interactions: hover a dot and click an option. Release " +
                    Config.InteractionKey + " to exit.", "Arial", 12f,
                    new PointF(res.Width / 2f - 230f, res.Height - 46f),
                    Color.FromArgb(230, 240, 248, 255));
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] render failed: " + ex);
            }
        }
    }
}
