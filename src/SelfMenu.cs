using System;
using System.Collections.Generic;
using System.Drawing;
using Rage;
using Rage.Native;
using DELIB_Interactions.Core;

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
            internal bool More;
            internal string Page;   // open this page when clicked
            internal Action Run;    // or run this (on the action fiber)
            internal bool DismissMenu; // close self/world menus first (look-at sniff needs the camera)
        }

        private sealed class SelfSnapshot
        {
            internal PointF Anchor;
            internal string[] Labels;
            internal bool[] Enabled;
            internal int Hovered = -1;
            internal string Title;
        }

        private const string PageRoot = "root";
        private const string PageK9 = "k9";
        private const string PageEquipment = "equipment";

        private static bool _selfActive;
        private static string _selfPage = PageRoot;
        private static List<SelfItem> _selfItems = new List<SelfItem>();
        private static int _selfRadialPage;
        private static uint _selfBuiltAt;
        private static SelfSnapshot _selfSnap;
        private static bool _selfWasMouseDown;
        private static bool _selfWasRightDown;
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
            _selfRadialPage = 0;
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
                _selfRadialPage = 0;
                _selfBuiltAt = 0;
                // Swallow any button already held when the menu opens.
                _selfWasMouseDown = true;
                _selfWasRightDown = true;
            }
            SuppressSelfControls();

            if (_selfBuiltAt == 0 || Game.GameTime - _selfBuiltAt > 250)
            {
                _selfItems = BuildSelfItems(player);
                _selfBuiltAt = Game.GameTime;
                if (_selfBuiltAt == 0) _selfBuiltAt = 1;
            }


            // Radial layout: headers become the title above the ring; everything else is a slice.
            var all = new List<SelfItem>();
            string title = null;
            foreach (SelfItem it in _selfItems)
            {
                if (it == null) continue;
                if (it.Header) { if (title == null) title = it.Label; continue; }
                all.Add(it);
            }

            // Pages of 7 + "More" when there are more than 8 options (same rule as the world radial).
            var visible = new List<SelfItem>();
            string pageInfo = null;
            if (all.Count <= MaxSlices) visible.AddRange(all);
            else
            {
                int per = MaxSlices - 1;
                int pages = (all.Count + per - 1) / per;
                int page = ((_selfRadialPage % pages) + pages) % pages;
                visible.AddRange(all.GetRange(page * per, Math.Min(per, all.Count - page * per)));
                visible.Add(new SelfItem { Label = "More", More = true });
                pageInfo = (page + 1) + "/" + pages;
            }
            if (pageInfo != null) title = (title != null ? title + "  " : "") + pageInfo;

            int n = visible.Count;
            var labels = new string[n];
            var enabled = new bool[n];
            for (int i = 0; i < n; i++)
            {
                labels[i] = visible[i].Label;
                enabled[i] = visible[i].Enabled;
            }

            PointF anchor = SelfAnchor(player, Game.Resolution);
            anchor = KeepRadialOnScreen(anchor, Game.Resolution);
            Size res = Game.Resolution;

            MouseState mouse = Game.GetMouseState();
            float cursorX = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * res.Width;
            float cursorY = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * res.Height;
            var cursor = new PointF(cursorX, cursorY);
            _cursor = cursor;

            int hovered = RadialHit(anchor, n, cursor);

            bool clicked = mouse.IsLeftButtonDown && !_selfWasMouseDown;
            _selfWasMouseDown = mouse.IsLeftButtonDown;
            if (clicked && hovered >= 0)
            {
                SelfItem item = visible[hovered];
                if (item.More)
                {
                    _selfRadialPage++;
                }
                else if (!item.Enabled)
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
                    _selfRadialPage = 0;
                    _selfBuiltAt = 0; // rebuild next frame
                }
                else if (item.Run != null)
                {
                    if (item.DismissMenu) DismissForOutsideAction();
                    RunSelfAction(item);
                }
            }
            // Right-click steps back one page (Backup > Patrol > Local > codes, K9, Equipment). Root: nothing.
            bool rightClicked = mouse.IsRightButtonDown && !_selfWasRightDown;
            _selfWasRightDown = mouse.IsRightButtonDown;
            if (rightClicked && !clicked && _selfActive)
            {
                string up = SelfParentPage(_selfPage);
                if (up != null)
                {
                    _selfPage = up;
                    _selfRadialPage = 0;
                    _selfBuiltAt = 0;
                }
            }

            var snap = new SelfSnapshot { Anchor = anchor, Labels = labels, Enabled = enabled, Hovered = hovered, Title = title };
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
                    default:
                        if (BackupMenu.IsBackupPage(_selfPage)) BuildBackupPage(items);
                        else BuildRootPage(items);
                        break;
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
            // Bodycam: only when DELIB_Bodycam is loaded; label follows its recording state.
            bool bodycamRecording;
            if (BodycamBridge.Available(out bodycamRecording))
                items.Add(new SelfItem
                {
                    Label = bodycamRecording ? "Bodycam: Stop Recording" : "Bodycam: Start Recording",
                    Run = BodycamBridge.Toggle // reads the live state itself, not the label's state
                });
            // K9 only when a partner is actually out. Missing DELIB_K9 or a failed API call hides it.
            if (K9Bridge.IsPartnerEquipped())
                items.Add(new SelfItem { Label = "K9  >", Page = PageK9 });
            // Trunk gear (DLMT-40): a spike strip taken from the trunk is laid from here, where you stand.
            if (TrunkMenu.CarryingSpikeStrip)
                items.Add(new SelfItem { Label = "Deploy Spike Strip", Run = TrunkMenu.DeploySpikeStrip });
            if (TrunkMenu.SpikeStripNear(6f))
                items.Add(new SelfItem { Label = "Pick Up Spike Strip", Run = TrunkMenu.PickUpSpikeStrip });
            // Backup (Policing Redefined): hidden when PR isn't loaded.
            if (PRBridge.IsLoaded())
                items.Add(new SelfItem { Label = "Backup  >", Page = BackupMenu.RootId });
            items.Add(new SelfItem { Label = "Equipment  >", Page = PageEquipment });
        }

        /// <summary>Page one step up, or null on the root.</summary>
        private static string SelfParentPage(string page)
        {
            if (page == null || page == PageRoot) return null;
            if (BackupMenu.IsBackupPage(page)) return BackupMenu.Parent(page) ?? PageRoot;
            return PageRoot;
        }

        /// <summary>
        /// Backup tree (src/Core/BackupMenu.cs): unit groups -> unit -> Code 1/2/3 where PR offers codes;
        /// single-response units (Tow, Coroner, Transport, ...) send on click.
        /// </summary>
        private static void BuildBackupPage(List<SelfItem> items)
        {
            BackupNode page = BackupMenu.Find(_selfPage);
            if (page == null || !PRBridge.IsLoaded()) { _selfPage = PageRoot; BuildRootPage(items); return; }
            foreach (BackupNode child in page.Children)
            {
                BackupNode node = child;
                if (BackupMenu.Dispatches(node))
                    items.Add(new SelfItem { Label = node.Label, DismissMenu = true, Run = delegate { SendBackup(node); } });
                else
                    items.Add(new SelfItem { Label = node.Label + "  >", Page = node.Id });
            }
            items.Add(new SelfItem { Label = "<  Back", Page = BackupMenu.Parent(page.Id) ?? PageRoot });
        }

        private static void SendBackup(BackupNode node)
        {
            if (!PRBridge.DispatchBackup(node.Unit, node.Code))
                Game.DisplayNotification("~y~DELIB Interactions~w~: Policing Redefined couldn't send that unit (see RPH log).");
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

        /// <summary>Keep the whole ring (plus its title and hovered-label strip) on screen.</summary>
        private static PointF KeepRadialOnScreen(PointF c, Size res)
        {
            float side = RadialOuter + 16f;
            float vert = RadialOuter + 44f;
            if (c.X > res.Width - side) c.X = res.Width - side;
            if (c.X < side) c.X = side;
            if (c.Y > res.Height - vert) c.Y = res.Height - vert;
            if (c.Y < vert) c.Y = vert;
            return c;
        }

        private static void RenderSelf(GraphicsEventArgs e)
        {
            SelfSnapshot snap;
            lock (Sync) { snap = _selfSnap; }
            if (snap == null) return;

            try
            {
                Rage.Graphics g = e.Graphics;
                Size res = Game.Resolution;

                // Same MDT navy radial as the Left Alt menu, centred on the self-menu anchor (the player).
                DrawRadial(g, snap.Anchor, snap.Labels, snap.Enabled, snap.Hovered, snap.Title);

                HudStyle.DrawHint(g, res, "SELF MENU   Click a slice   |   Right-click back   |   Release " + Config.InteractionKey + " to close");

                DrawCursorOverlay(g, _cursor); // last: above the menu (DLMT-39 cursor fix)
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
