using System;
using System.Collections.Generic;
using System.Drawing;
using Rage;
using Rage.Native;

namespace DELIB_Interactions
{
    /// <summary>
    /// SELF menu: Left Alt + the SelfMenuModifier (default Left Shift). Same third-eye look as the
    /// world menu, but anchored on the player. Root: K9 (only if a dog is equipped) and Equipment.
    /// </summary>
    internal static partial class InteractionEngine
    {
        private sealed class SelfItem
        {
            internal string Label;
            internal bool Enabled = true;
            internal bool Header;
            internal string Page;   // open this page when clicked
            internal Action Run;    // or run this (on the action fiber)
            internal bool DismissMenu; // close self/world menus first (look-at sniff needs the camera)
        }

        private sealed class SelfSnapshot
        {
            internal PointF Anchor;
            internal string[] Labels;
            internal bool[] Enabled;
            internal bool[] Header;
            internal int Hovered = -1;
        }

        private const string PageRoot = "root";
        private const string PageK9 = "k9";
        private const string PageEquipment = "equipment";

        private static bool _selfActive;
        private static string _selfPage = PageRoot;
        private static List<SelfItem> _selfItems = new List<SelfItem>();
        private static uint _selfBuiltAt;
        private static SelfSnapshot _selfSnap;
        private static bool _selfWasMouseDown;
        private static uint _selfLastHint;

        private static bool _holdUntilKeysUp;

        private static int CountSelectableSelfItems()
        {
            int n = 0;
            List<SelfItem> items = _selfItems;
            if (items == null) return 0;
            foreach (SelfItem item in items)
                if (item != null && !item.Header) n++;
            return n;
        }

        private static void SelfClose()
        {
            _selfActive = false;
            _selfPage = PageRoot;
            _selfItems = new List<SelfItem>();
            lock (Sync) { _selfSnap = null; }
        }

        /// <summary>Close both menus and ignore LAlt until the keys are released, so a look-at picker can use the camera.</summary>
        internal static void DismissForOutsideAction()
        {
            SelfClose();
            _active = false;
            _focusedEntity = null;
            lock (Sync) { _snapshot = new List<InteractionDot>(); }
            _holdUntilKeysUp = true;
            _holdUntilKeysUpSince = Game.GameTime;
        }

        private static void SelfFrame(Ped player)
        {
            if (!_selfActive)
            {
                _selfActive = true;
                _selfPage = PageRoot;
                _selfBuiltAt = 0;
                // Swallow any button already held when the menu opens.
                _selfWasMouseDown = true;
            }
            SuppressSelfControls();

            if (_selfBuiltAt == 0 || Game.GameTime - _selfBuiltAt > 250)
            {
                _selfItems = BuildSelfItems(player);
                _selfBuiltAt = Game.GameTime;
                if (_selfBuiltAt == 0) _selfBuiltAt = 1;
            }

            Size res = Game.Resolution;
            PointF anchor = SelfAnchor(player, res);

            var labels = new string[_selfItems.Count];
            var enabled = new bool[_selfItems.Count];
            var header = new bool[_selfItems.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = _selfItems[i].Label;
                enabled[i] = _selfItems[i].Enabled && !_selfItems[i].Header;
                header[i] = _selfItems[i].Header;
            }

            float width = PanelWidth(labels);
            float height = labels.Length * RowHeight + 16f;
            // Keep the whole panel on screen.
            if (anchor.X + PanelOffsetX + width + 20f > res.Width) anchor.X = res.Width - PanelOffsetX - width - 20f;
            if (anchor.X < 40f) anchor.X = 40f;
            if (anchor.Y + height + 70f > res.Height) anchor.Y = res.Height - height - 70f;
            if (anchor.Y < 50f) anchor.Y = 50f;

            MouseState mouse = Game.GetMouseState();
            float cursorX = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * res.Width;
            float cursorY = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * res.Height;
            var cursor = new PointF(cursorX, cursorY);
            _cursor = cursor;

            int hovered = -1;
            for (int i = 0; i < labels.Length; i++)
            {
                if (header[i]) continue;
                if (GetOptionRect(anchor, labels, i).Contains(cursor)) { hovered = i; break; }
            }

            bool clicked = mouse.IsLeftButtonDown && !_selfWasMouseDown;
            _selfWasMouseDown = mouse.IsLeftButtonDown;
            if (clicked && hovered >= 0)
            {
                SelfItem item = _selfItems[hovered];
                if (!item.Enabled)
                {
                    if (Game.GameTime - _selfLastHint > 1500)
                    {
                        _selfLastHint = Game.GameTime;
                        Game.DisplaySubtitle("~y~" + item.Label, 1500);
                    }
                }
                else if (item.Page != null)
                {
                    _selfPage = item.Page;
                    _selfBuiltAt = 0; // rebuild next frame
                }
                else if (item.Run != null)
                {
                    if (item.DismissMenu) DismissForOutsideAction();
                    RunSelfAction(item);
                }
            }

            var snap = new SelfSnapshot { Anchor = anchor, Labels = labels, Enabled = enabled, Header = header, Hovered = hovered };
            lock (Sync) { _selfSnap = snap; }
        }

        private static void RunSelfAction(SelfItem item)
        {
            if (_actionFiber != null && _actionFiber.IsAlive)
            {
                if (Game.GameTime - _lastBusyNotice > 1500)
                {
                    _lastBusyNotice = Game.GameTime;
                    Game.DisplaySubtitle("~y~Finishing the current action...", 1200);
                }
                return;
            }
            Action run = item.Run;
            string label = item.Label;
            _actionFiber = GameFiber.StartNew(delegate
            {
                try { run(); }
                catch (System.Threading.ThreadAbortException) { }
                catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] self option '" + label + "' failed: " + ex); }
            }, "DELIB_Interactions self action");
        }

        /// <summary>Left Shift is sprint: keep it (and attack, aim, look, weapon wheel) disabled while the self menu is open.</summary>
        private static void SuppressSelfControls()
        {
            try
            {
                NativeFunction.CallByHash<int>(SetMouseCursorActiveThisFrameHash);
                // Same set as the world menu, plus INPUT_SPRINT (21).
                int[] controls = { 1, 2, 14, 15, 16, 17, 19, 21, 24, 25, 140, 141, 142, 257, 288, 289, 337 };
                for (int i = 0; i < controls.Length; i++)
                    NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, controls[i], true);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] self control suppression failed: " + ex);
            }
        }

        private static PointF SelfAnchor(Ped player, Size res)
        {
            try
            {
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
                PointF screen;
                if (WorldToScreen(player.Position + new Vector3(0f, 0f, 0.4f), camPos, right, forward, up, tanX, tanY, res, out screen))
                    return screen;
            }
            catch { }
            // First person / camera on top of the player: park the menu right of centre.
            return new PointF(res.Width * 0.58f, res.Height * 0.40f);
        }

        // ------------------------------------------------------------------ pages

        private static List<SelfItem> BuildSelfItems(Ped player)
        {
            var items = new List<SelfItem>();
            try
            {
                switch (_selfPage)
                {
                    case PageK9: BuildK9Page(items); break;
                    case PageEquipment: BuildEquipmentPage(items); break;
                    default: BuildRootPage(items); break;
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] self menu build failed: " + ex);
                items.Clear();
                items.Add(new SelfItem { Label = "SELF", Header = true });
                items.Add(new SelfItem { Label = "Menu error (see log)", Enabled = false });
            }
            return items;
        }

        private static void BuildRootPage(List<SelfItem> items)
        {
            items.Add(new SelfItem { Label = "SELF", Header = true });
            // K9 only when a partner is actually out. Missing DELIB_K9 or a failed API call hides it.
            if (K9Bridge.IsPartnerEquipped())
                items.Add(new SelfItem { Label = "K9  >", Page = PageK9 });
            // Trunk gear (DLMT-40): a spike strip taken from the trunk is laid from here, where you stand.
            if (TrunkMenu.CarryingSpikeStrip)
                items.Add(new SelfItem { Label = "Deploy Spike Strip", Run = TrunkMenu.DeploySpikeStrip });
            if (TrunkMenu.SpikeStripNear(6f))
                items.Add(new SelfItem { Label = "Pick Up Spike Strip", Run = TrunkMenu.PickUpSpikeStrip });
            items.Add(new SelfItem { Label = "Equipment  >", Page = PageEquipment });
        }

        private static void BuildK9Page(List<SelfItem> items)
        {
            if (!K9Bridge.IsPartnerEquipped()) { _selfPage = PageRoot; BuildRootPage(items); return; }

            Ped dog = K9Bridge.GetPartner();
            bool deployed = dog != null;
            bool inVehicle = deployed && K9Bridge.IsInVehicle();
            bool staying = deployed && K9Bridge.IsStaying();
            bool v3 = K9Bridge.HasV3;
            int caps = K9Bridge.Capabilities();

            items.Add(new SelfItem { Label = deployed ? "SELF > K9" : "SELF > K9 (none deployed)", Header = true });

            items.Add(new SelfItem
            {
                Label = staying ? "Follow" : "Stay",
                Enabled = deployed,
                Run = delegate { DefaultInteractions.K9Toggle(); }
            });

            if (inVehicle)
            {
                items.Add(new SelfItem { Label = "Exit Vehicle", Run = delegate { DefaultInteractions.K9Exit(); } });
            }
            else
            {
                Vehicle target = deployed ? K9Bridge.NearestLoadVehicle() : null;
                bool can = deployed && target != null && K9Bridge.CanLoadInto(target);
                items.Add(new SelfItem
                {
                    Label = can || !deployed ? "Load into Vehicle" : "Load into Vehicle (no police unit near)",
                    // Selectable whenever the dog is out: with no police/emergency vehicle near, the click
                    // just shows a notification (K9Load) instead of doing nothing silently.
                    Enabled = deployed,
                    Run = delegate
                    {
                        DefaultInteractions.K9Load(DefaultInteractions.PoliceLoadVehicleForK9());
                    }
                });
            }

            // Sniff is drug-dog only: hide the rows entirely for a bite K9 (do not grey them out).
            if (K9Bridge.IsDrugPartner())
            {
                bool canSniffNow = !inVehicle && v3;
                string sniffNote = !v3 ? " (update K9)" : (inVehicle ? " (in vehicle)" : "");
                items.Add(new SelfItem
                {
                    Label = "Sniff nearest" + sniffNote,
                    Enabled = canSniffNow,
                    Run = delegate { if (K9Bridge.SniffNearest(Math.Max(Config.Range, 8f)) == null) Game.DisplayNotification(DefaultInteractions.K9MissingText); }
                });
                bool canLook = canSniffNow && K9Bridge.HasLookSniff;
                items.Add(new SelfItem
                {
                    Label = (v3 && !K9Bridge.HasLookSniff) ? "Sniff what I'm looking at (update K9)" : ("Sniff what I'm looking at" + sniffNote),
                    Enabled = canLook,
                    DismissMenu = true,
                    Run = delegate { if (K9Bridge.BeginLookSniff() == null) Game.DisplayNotification(DefaultInteractions.K9MissingText); }
                });
            }

            // Not built yet: always listed, greyed until DELIB_K9 reports the capability.
            bool trackOk = deployed && (caps & K9Bridge.CapTrack) != 0;
            bool sendOk = deployed && (caps & K9Bridge.CapSend) != 0;
            bool recallOk = deployed && (caps & K9Bridge.CapRecall) != 0;
            items.Add(new SelfItem
            {
                Label = (caps & K9Bridge.CapTrack) != 0 ? "Track" : "Track (coming soon)",
                Enabled = trackOk,
                Run = delegate { K9Bridge.Track(null); }
            });
            // Send is for the bite dog only: hidden for the Labrador (like sniff is hidden for the bite dog).
            if (!K9Bridge.IsDrugPartner())
            {
                items.Add(new SelfItem
                {
                    Label = (caps & K9Bridge.CapSend) != 0
                        ? (inVehicle ? "Send / Attack (in vehicle)" : "Send / Attack")
                        : "Send / Attack (coming soon)",
                    Enabled = sendOk && !inVehicle,
                    DismissMenu = true, // the picker needs the camera and the cursor
                    Run = delegate { if (K9Bridge.Send(null) == null) Game.DisplayNotification(DefaultInteractions.K9MissingText); }
                });
            }
            items.Add(new SelfItem
            {
                Label = (caps & K9Bridge.CapRecall) != 0 ? "Recall" : "Recall (coming soon)",
                Enabled = recallOk,
                Run = delegate { K9Bridge.Recall(); }
            });

            items.Add(new SelfItem { Label = "<  Back", Page = PageRoot });
        }

        private static void BuildEquipmentPage(List<SelfItem> items)
        {
            items.Add(new SelfItem { Label = "SELF > Equipment", Header = true });
            items.Add(new SelfItem
            {
                Label = Config.LoadoutEnabled ? "Refill Duty Loadout" : "Refill Duty Loadout (off in INI)",
                Enabled = Config.LoadoutEnabled,
                Run = delegate
                {
                    Game.DisplaySubtitle("~b~Refilling duty loadout...", 1500);
                    Loadout.GiveNowFromConsole();
                }
            });
            // Room for more: add SelfItem rows here (armor, radio, vest, etc.).
            items.Add(new SelfItem { Label = "<  Back", Page = PageRoot });
        }

        // ------------------------------------------------------------------ drawing

        private static void RenderSelf(GraphicsEventArgs e)
        {
            SelfSnapshot snap;
            lock (Sync) { snap = _selfSnap; }
            if (snap == null) return;

            try
            {
                Rage.Graphics g = e.Graphics;
                Size res = Game.Resolution;
                PointF a = snap.Anchor;

                Texture icon = _handIconActive != null ? _handIconActive : _handIcon;
                if (icon != null)
                    g.DrawTexture(icon, new RectangleF(a.X - 19f, a.Y - 19f, 38f, 38f));
                else
                    g.DrawRectangle(new RectangleF(a.X - 7f, a.Y - 7f, 14f, 14f), Color.FromArgb(255, 57, 130, 181));

                g.DrawRectangle(new RectangleF(a.X + 12f, a.Y - 1f, PanelOffsetX - 10f, 2f), Color.FromArgb(200, 57, 130, 181));

                float width = PanelWidth(snap.Labels);
                g.DrawRectangle(new RectangleF(a.X + PanelOffsetX - 6f, a.Y - 12f,
                    width + 12f, snap.Labels.Length * RowHeight + 16f), Color.FromArgb(200, 4, 10, 16));

                for (int i = 0; i < snap.Labels.Length; i++)
                {
                    RectangleF rect = GetOptionRect(a, snap.Labels, i);
                    if (snap.Header[i])
                    {
                        g.DrawRectangle(rect, Color.FromArgb(235, 6, 14, 22));
                        g.DrawRectangle(new RectangleF(rect.X, rect.Y, 3f, rect.Height), Color.FromArgb(255, 200, 170, 60));
                        g.DrawText(snap.Labels[i], "Arial", 13f, new PointF(rect.X + 12f, rect.Y + 4f), Color.FromArgb(255, 235, 215, 140));
                        continue;
                    }

                    bool enabled = snap.Enabled[i];
                    bool hovered = enabled && i == snap.Hovered;
                    g.DrawRectangle(rect, hovered ? Color.FromArgb(245, 28, 65, 92)
                        : (enabled ? Color.FromArgb(235, 10, 22, 34) : Color.FromArgb(220, 16, 18, 20)));
                    g.DrawRectangle(new RectangleF(rect.X, rect.Y, 3f, rect.Height), hovered ? Color.FromArgb(255, 130, 195, 240)
                        : (enabled ? Color.FromArgb(255, 57, 130, 181) : Color.FromArgb(255, 70, 74, 78)));
                    g.DrawText(snap.Labels[i], "Arial", 14f, new PointF(rect.X + 12f, rect.Y + 3f),
                        hovered ? Color.White : (enabled ? Color.FromArgb(255, 190, 210, 224) : Color.FromArgb(255, 110, 116, 122)));
                }

                float hintWidth = 600f;
                var hintRect = new RectangleF(res.Width / 2f - hintWidth / 2f, res.Height - 54f, hintWidth, 26f);
                g.DrawRectangle(hintRect, Color.FromArgb(170, 4, 10, 16));
                g.DrawText("DELIB Interactions SELF  -  click an option  -  release " + Config.InteractionKey + " to close",
                    "Arial", 12f, new PointF(hintRect.X + 14f, hintRect.Y + 5f), Color.FromArgb(235, 200, 220, 235));

                DrawCursorOverlay(g, _cursor); // last: above the panel (DLMT-39 cursor fix)
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] self render failed: " + ex);
            }
        }
    }

    /// <summary>Small equipment helpers used by the self menu.</summary>
    internal static class SelfEquipment
    {
        private static readonly string[] FlashlightComponents =
        {
            "COMPONENT_AT_PI_FLSH", "COMPONENT_AT_PI_FLSH_02", "COMPONENT_AT_PI_FLSH_03", "COMPONENT_AT_AR_FLSH"
        };

        /// <summary>Attach or remove the flashlight component on the weapon in hand.</summary>
        internal static void ToggleFlashlight()
        {
            Ped player = Game.LocalPlayer.Character;
            if (player == null || !player.Exists()) return;

            WeaponDescriptor current = player.Inventory.EquippedWeapon;
            if (current == null || (uint)current.Hash == 0xA2719263u) // WEAPON_UNARMED
            {
                Game.DisplayNotification("~y~DELIB Interactions~w~: no weapon in hand.");
                return;
            }
            uint weapon = (uint)current.Hash;

            // Pass 1: a flashlight is on it -> take it off (and keep the duty loadout from re-adding it).
            foreach (string name in FlashlightComponents)
            {
                uint comp = Game.GetHashKey(name);
                if (NativeFunction.Natives.HAS_PED_GOT_WEAPON_COMPONENT<bool>(player, weapon, comp))
                {
                    NativeFunction.Natives.REMOVE_WEAPON_COMPONENT_FROM_PED(player, weapon, comp);
                    Loadout.UserRemovedComponents.Add(comp);
                    Game.DisplayNotification("~b~DELIB Interactions~w~: flashlight attachment removed.");
                    return;
                }
            }

            // Pass 2: try to attach; the game ignores components the weapon can't take.
            foreach (string name in FlashlightComponents)
            {
                uint comp = Game.GetHashKey(name);
                NativeFunction.Natives.GIVE_WEAPON_COMPONENT_TO_PED(player, weapon, comp);
                if (NativeFunction.Natives.HAS_PED_GOT_WEAPON_COMPONENT<bool>(player, weapon, comp))
                {
                    Loadout.UserRemovedComponents.Remove(comp);
                    Game.DisplayNotification("~b~DELIB Interactions~w~: flashlight attachment added.");
                    return;
                }
            }
            Game.DisplayNotification("~y~DELIB Interactions~w~: this weapon has no flashlight attachment.");
        }
    }
}