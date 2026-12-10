# DELIB_Interactions

A FiveM-style "third eye" interaction system (ox_target / qtarget) brought to the
LSPDFR community as a RAGE Plugin Hook plugin.

Hold the interaction key (default **Left Alt**): the mouse cursor is freed, camera
look is suppressed, and every interactable ped and vehicle nearby gets an on-screen
hand icon. Hover a hand to expand its context menu and click an option to run it.

## v0.1 features

- Hold-to-interact mode with a free mouse cursor and hand icons over entities
- Context menu per entity with hover highlighting
- Default ped interactions: **Arrest** (cuff in place), **Search** (pat down),
  **Grab** / **Release** (hold a ped against the player)
- Default vehicle interactions: **Toggle Trunk**, **Toggle Hood**
- Public `InteractionApi` so other plugins can register their own options
- Configurable key and scan range via `DELIB_Interactions.ini`

## Self menu (Left Shift + Left Alt)

Hold **Left Shift + Left Alt** for the SELF menu: same third-eye look, anchored on you. Release Alt to close.
Top level: **K9** and **Equipment**. K9: Stay/Follow, Load/Exit Vehicle, Sniff nearest, Sniff what I'm looking at (no weapon aim; highlight then Enter),
Send / Attack (bite K9: slow-mo picker, click a person), Recall, and Track (greyed "coming soon"). Equipment: Refill Duty
Loadout. The K9 entry is shown only when a K9 is equipped. While it is open,
sprint, attack, aim, look and the weapon wheel are suppressed, and the world menu does not open.
Change the modifier with `SelfMenuModifier=LShiftKey` under `[General]` (`None` turns the self menu off).
## Requirements

- RAGE Plugin Hook
- LSPDFR
- .NET Framework 4.8 runtime

## Configuration

`plugins\LSPDFR\DELIB_Interactions.ini` (created on first load):

```ini
[General]
InteractionKey=LMenu          ; System.Windows.Forms.Keys name, LMenu = Left Alt
Range=10                      ; entity scan/display range in meters (2-30)
InteractionDistanceFeet=5     ; max distance to interact, in feet (2-50)
DisableReplayRecording=false  ; true = suppress GTA Action Replay/clip recording entirely
```

Entities inside `Range` but beyond `InteractionDistanceFeet` show a small faded
hand and cannot be clicked until the player moves closer.

## API for plugin developers

Reference `DELIB_Interactions.dll` and register options at load time:

```csharp
using DELIB_Interactions;

// Appears on every living ped
Guid id = InteractionApi.RegisterPedInteraction(
    "Search Ped",
    ped => ped.IsAlive,
    ped => Game.DisplayNotification("Searching " + ped.Handle));

// Appears on every vehicle
InteractionApi.RegisterVehicleInteraction(
    "K9 Drug Search",
    null,
    vehicle => { /* ... */ });

// Later
InteractionApi.Unregister(id);
```

Callbacks run on their own `GameFiber`, so long-running logic is safe.

## RPH console commands

- `DELIB_Interactions_Status` - prints the configured key and range

## Build

```powershell
dotnet build -c Release
```

The build stages the DLL at:

```text
Install\plugins\LSPDFR\DELIB_Interactions.dll
```

Icon textures are staged alongside it and must be installed to:

```text
plugins\LSPDFR\DELIB_Interactions\hand.png
plugins\LSPDFR\DELIB_Interactions\hand_active.png
plugins\LSPDFR\DELIB_Interactions\hand_far.png
```


## Radial menu and trunk gear (DLMT-39 / DLMT-40)
- Hold Left Alt and hover a hand: options now sit in a navy/gold radial around the hand (same spot and size as the old panel). The hovered slice turns gold. More than 8 options are paged with a "More" slice. The cursor is drawn on top of the menu.
- Trunk: stand at the back of a police vehicle, hold Left Alt, hover the car's hand, click "Trunk Gear". The trunk opens and the radial switches to: Equip/Stow Rifle, Field Test, Take/Return/Pick Up Spikes, Set/Pick Up Cones, Light/Put Out Flares, Close Trunk, Back.
- Spike strip: take it from the trunk, then LShift + Left Alt > "Deploy Spike Strip" lays it in front of you across the way you face. Pick it up from the same menu.
- Field Test tests any suspected narcotics located: a Left Alt Search / Search Vehicle, or Policing Redefined's own ped pat-down and vehicle search (hooked through PR's EventsAPI / SearchItemsAPI flags). Finds stay listed 45 min and while the find spot, or the person / car it came from, is within 40 m of you (FieldTestMinutes / FieldTestRangeMeters / FieldTestWatchPR in [Trunk]). Results are published on DELIB_Interactions.FieldTestApi and sent to any loaded AddCharge/SuggestCharge(Ped, string) hook.
- [Trunk] in DELIB_Interactions.ini: Enabled, RifleOnlyFromTrunk (default true: the duty loadout skips the rifle), RifleWeapon, RifleAmmo, SpikeStripModel, FlareBurnSeconds, FieldTestFalseNegativePercent.
- No new keybinds.
- SELF menu (LShift + Left Alt) uses the same navy/gold radial, centred where the old self panel's hand icon was; headers become the title above the ring; pages of 7 + More; disabled options are greyed. Root adds "Bodycam: Start Recording" / "Bodycam: Stop Recording" when DELIB_Bodycam is loaded and running (reflection on DELIB_Bodycam.Api, same lookup as the K9 tablet).
