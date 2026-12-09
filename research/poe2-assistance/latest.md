# POE-2-Assistance binary inspection

- Upstream commit: `239a05ef3fd5206254cc108ddab24a3db34ba195`
- Archive SHA-256: `520b34f83e79204bb6fb0d82e9d40275a4aeb2962b32317c803a903580a208a5`
- Archive size: 9,593,084 bytes
- Files extracted: 95
- DLL/EXE candidates: 9

## Upstream manifest

```text
﻿6.4
updater_true
min_updater_version=1.4





#--- LINE 9
Changelog
6.4
--- OVERLAY ---
  - added "ATLAS MIRROR" to the DASHBOARD
  - added possibility to look for HIDEOUT REWARDS
  - added PATHING TO ATLAS

6.3
--- OVERLAY ---
  - added SKILL COOLDOWNS to LUA Scripting

6.2
--- OVERLAY ---
  - adjusted HIDDEN and FORCE SHOW rules which could be wrong in some edge cases
  - added "go back top" when scolling far down a page (on all pages) (bottom right)

--- EDITOR ---
  - added a FILTER to the RESULTS
  - added OPERATORS like "AND" and "OR" for the FILTER to further cut down search results if needed

6.1
--- OVERLAY ---
  - small fix

6.0
--- OVERLAY ---
  - added support for a OVERLAY drawn Minimap
    - enable it in ZONE INFO (default off)
  - WILDWOOD visible now

--- EDITOR ---
  - fixed item stats COLORING for POE1

5.9
--- ASSISTANT ---
  - general update and hotfix + 5.8++

5.7
--- ASSISTANT ---
  - fixed game detection
  - streamlined server memory between hotfixes
  - streamlined taiwan memory match

--- OVERLAY ---
  - added support for LIVE VISUAL in POE1
  - added support for PROJECTILE visulization

--- EDITOR ---
  - added support for CUSTOM VISUALS in POE1
  - removed skill list because CUSTOM VISUALS let you target with 100% accuracy
  - moved over some tabs which are kinda obsolete with a technical details note

--- TRADEBOT ---
  - updated for the upcoming patches POE1/POE2

5.6
--- ASSISTANT ---
  - GENERAL UPDATE
  - Cloudflare Test

5.5
--- EDITOR ---
  - internal update on the patching method

--- OVERLAY ---
  - added options to "add all" and "remove all" in LIVE VISUALS (popup and table)
  - added "sound icons" to the list and table
  - added overall file/sound COUNTER to the list ans table
  - fixed an issue with SEKHEMA TRIAL room display
    - thanks a lot for the detailed feedback ANONYMOUS
  - added a "still hidden" table of not yet known rooms
  - force show "additions" moved to the top <3 - ty for the nice chat 'Cattrel'

5.4
--- EDITOR ---
  - added the option to MUTE WARCRIES
  - added the option to MUTE CHARACTER SHOUTS
  - added the option to MUTE a CUSTOM VISUALS created project (fully optional)

--- OVERLAY ---
  - added MAPS PER HOUR and similar starts to "SESSTION STATS"
  - added SEKHEMA TRIAL stats to "SESSTION STATS" in similar fashion
  - added IMPORT / EXPORT functionality to "PROJECTS" in CUSTOM VISUALS
  - added SOUNDLINKS to the effect index

5.3
--- OVERLAY ---
- "Sekhemas Trial"
  - added TRIAL TYPE/NAME
  - added REWARD
- New dashboard page LIVE VISUAL (PoE2)
    - every visual effect around you, updated live
- Ground patches, skills, monsters, weather, scenery
    - each with its state, like burning oil
- Filters, including "monster related", and a search
- Toggles: "hide gone", "hide already fully disabled"
- Copies of one effect fold into one row
    - "5 exact occurrences", colored green to red
- FILES bar on each row: files you can add
    - shows "7 left" or "added" for your project
- FILES popup: the game files that draw an effect
    - as a tree, addable files in color
- Add files one by one, all at once, or by type
- Mark a file to see it ringed in the game
    - shows folder and name, up to 6 marks
- Ring size slider, 4 to 24 px
- "Seen this watch": every file seen in this area
    - by count, with search, "added" column, hide toggle
- "Current project" dropdown above the list
- New tab CUSTOM VISUALS: your projects
    - lists of game files the editor switches off
- Create, rename, combine and delete projects
- New tab PROTECTED: files that always stay on
    - remove one, or wipe the whole list
- "protect" and "protect all" in the FILES popup
- Effect file list downloads only on your click
    - from Cloudflare, with GitHub as backup
- A newer list is offered, never forced
- No extra load with the page closed and no marks
- Dashboard tab icon
--- EDITOR ---
- New: a protect list, shared with the overlay
    - files marked "protect" there always stay on
- The overlay manages the list, the editor only reads it
- Read again before every run
- Protect wins over every list, folder entry and preset
- Works in presets, BASIC and ADVANCED toggles, Disable Marked
    - also in CUSTOM VISUALS, LOAD GGPX packs, launcher commands
- Not used by restores, the TEST tab or CSD colors
- No list = nothing protected
- A broken list stops every run before anything changes
    - plain message in the app, launcher commands end with an error
- CUSTOM VISUALS shows a green line: how many files stay on
    - or a warning while the list can't be read
- The log says how many protected files stayed on

5.2
  - moved "Sekhemas Trial" to the main navigation menu
  - added affliction marking to the overlay

5.1
  - added Trial of the Sekhemas to ZONE INFO
  - There is no overlay on the room-selection window: the client never links a map node to a room.
  - so nothing can say which node a room is. This is an inventory of what the floor contains, not a route.

  - minor bug fixs along some UI improvements

5.0
Scripting update — Player Buffs and Flask Inventory

Lua scripts can now read your own buffs, on both PoE1 and PoE2.
  -Player:HasBuff(id) — is it on me right now?
  -Player:Charges(id)` — how many power / frenzy / endurance charges
  -Player:BuffCount(id)` — for buffs that stack by repeating (leech, reservations)
  -Player:BuffTimeLeft(id)` — seconds left
  -Player:Buffs()` — print everything on you, to find the ids
  -Player:Rage` — works on both games, even though they store rage differently
  -Player:Flasks() - full flask inventory

So you can finally script things like "I'm at 3 power charges" or "my buff just fell off".
Still read-only — nothing is written to the game.

The scripting API page and the examples page are updated, with copy-paste scripts for each.

OTHER ADDITIONS
  - TormentedSpirits can now be tracked via FORCE SHOW
  - FIXED the unique item ground loot finder to find charms
  - "BEAST" can now be chosen as a filter for a rule in MONSTER WATCHER
  - <3

4.9
  - MINOR bug fixes
  
4.8
  - UPDATED for 0.5.5

4.7
  - OVERLAY
    - FIXED LUA ENGINE enemy markers for "hidden/dormant/inactive" Monsters
    - LOG List has a scrollbar now ^^
    - fixed the SAVED toast position in the Webserver
    - minor UIX fixes as well - everything pretty now <3

4.6
  - OVERLAY
    - ADDED a full Script-Engine to the Overlay
    - CODING is being done one the local webserver
    - LUA based code
    - WORKS on the OVERLAY based POEMEMORY
    - FULL DOCUMENTATION and Examples on the website
      - https://poe2-autopot.com/scripting-api.html
      - https://poe2-autopot.com/scripting-examples.html

    - This is a first "sample" so to speak
    - more additions to the MEMORY MODEL might come in the future
    - FEEDBACK NEEDED! ^^

4.5
  - EDITOR
    - ADDED 8.0x and 10.0x zoomout on the slider END

  - OVERLAY
    - ADDED a METADATA WATCHER to MONSTER WATCHER to simply track monsters by METADATA tags as well
      - Beasts would be a prime example; thanks for the feedback <3
      - THREAT INDICATOR added
    - FORCE SHOW Entities now also has the option to draw a rectangle on the screen
      - this way you can track any ENTITY directly on the Screen and not only on the Minimap
      - best example are "sunken chests" or "message in a bottle" - disappear when taken
      - those rules are identical in "action" - usability wise a distinction in places to configure
    - ATLAS NODES
      - ADDED an exclusion option per rule <3
      - adjusted the UIX options for the ruleset to be easier to navigate

4.4
  - OVERLAY
    - added UNIQUE ITEM groundloot tracker in FORCE SHOW
    - get notified when a real HEADHUNTERS drops and ignore trash Leather Belts <3


4.3
  - OVERLAY
    - fixed LEGION monsters to be hidden before activation
    - <3 ; thanks for the feedback!

  - generally some minor UI fixes and wording corrections

4.2

-- OVERLAY
Dashboard UI Update — Tabs & Cleaner Lists

Now split into tabs: Entities · Navmesh · Toast Settings — no more one endless scroll
Each entry is a single row instead of a bulky 3-line block — on/off, color, shape, size, opacity, sound alert + range, and toast!
You can now edit a rule's path directly — click it, type, done (saves instantly)
Force Hide now has Entities · Navmesh tabs too.
Force Show now has filter options by TEXT and SHAPES + slightly more ONE-LINER feeling

Settings split into General · Icon Styles · Icon Overrides tabs.
Small extras: wider name field, fixed a label typo, tidier spacing.

Everything is backwards compatible — your existing configs work exactly as before.

-- TradeBot
MAX RUNTIME in Minutes added to the UI - leading limit if on!

4.1
  - OVERLAY
    - fixed the need for re-opening the minimap each new zone

4.0

  - POE1 MEMORY UPDATE

  - OVERLAY
    - MONSTER MOD WATCHER renamed to MONSTER WATCHER
    - allows to track RARE + UNIQUE enemies without mods now as well

  - EDITOR
    - SEARCH OPTION for LOAD GGPX
      - easier now to find your desired MTX to swap to
    - added several ARMOUR SETS and PORTALS for POE1

    - Armour Sets
      - Arctic Set
      - Automaton Lightning Set
      - Automaton Necrolord Set
      - Black Set
      - Celestial Necrolord Set
      - Darkshard Set
      - Default Set
      - Demon Parasite Set
      - Direblade Set
      - Divergence Set
      - Dragon Set
      - Emperor Set
      - Eyrie Set
      - Fire Set
      - Fractured Dreamer Set
      - Gargoyle Set
      - Ghostflame Set
      - Gloom Set
      - Heartseeker Set
      - Hellfire Set
      - Nethermancer Set
      - Nightfall Set
      - Polar Set
      - Transcendence Set
      - Voidborne Set
      - Vulcan Set
      
    - Portals
      - Black Hole Portal
      - Default Portal
      - Demonking Portal
      - Demonking Arcane Portal
      - Demonking Divine Portal
      - Demonking Necrotic Portal
      - Dragon Hunter Portal
      - Shaper Portal
      - Siren Portal
      - Spirit Portal
      - Storm of Divinity Portal

3.9
  - POE1 / POE2 memory update

3.8
  - OVERLAY
    - added a search filter for the live listings in PRELOAD
    - added a 'FOLLOW' marker for a specific character name
      - COMMUNITY -> COMMUNITY / FOLLOWER
      - it marks a PLAYER (matching by name / case-insensitive)
      - draws a fully opaque colored square over the character
      - i will not provide you a follow bot!
      - this is the easiest way for you to 'follow' with a visual marker

3.7
  - OVERLAY
    - added full POE1 support <3
      - GAMEPAD support as well!
    - added per zone EXPERIENCE tracker
      - can be displayed above the experience bar in-game
    - added TOAST alert feature on FORCE SHOW
      - get a visual TOAST when your favorite beast shows up for example
    - added PRELOAD feature
      - POE + POE2 <3

  - EDITOR
    - removed remote backup
    - removed basic restore
    - official GGG restore is superior and seems to work flawlessly for everyone
    - POE1 full support added <3
    - added support for multiple personal restores (per game version / patch)

  - VIRTUAL GAMEPAD
    - removed reWASD dependency
    - the controller KEY-Presses now work fully on their own
    - BUT we need 'HidHide'
    - this is the much much easier setup!
    - and we can use proper BUTTON NAMES

    _CTRL_KEYS := { DpadUp, DpadDown, DpadLeft, DpadRight
                  , Triangle, Circle, Cross, Square
                  , ButtonA, ButtonB, ButtonX, ButtonY
                  , L1, R1, L2, R2
                  , LB, RB, LT, RT
                  , L3, R3, LS, RS
                  , Share, Back, Options, Start
                  , PS, Xbox, Guide }

    - if you cannot be bothered switching
      - the old "virtualGamepadPoe2.exe" will still work and is included in the release
      - simply go into the dependencies folder and find/rename "_virtualGamepadPoe2.exe"

    - TRADE BOT
      - added support for POE1

    - CLEANUP
      - removed everything no longer needed
```

## Archive inventory

| File | Size (bytes) |
|---|---:|
| `KeyListController.txt` | 570 |
| `THREAD_AUTOPOT.AHK` | 14,332 |
| `THREAD_CHARGED_STAFF.AHK` | 690 |
| `THREAD_CUSTOM_1.AHK` | 393 |
| `THREAD_CUSTOM_2.AHK` | 393 |
| `THREAD_CUSTOM_3.AHK` | 393 |
| `THREAD_CUSTOM_4.AHK` | 393 |
| `THREAD_DEBUG.AHK` | 958 |
| `THREAD_KEYSTATE.AHK` | 1,322 |
| `config.ini` | 778 |
| `cports.exe` | 195,280 |
| `dependencies/ViGEmBusX/ViGEmWrapper.dll` | 44,032 |
| `dependencies/ViGEmBusX/_virtualGamepadPoe2.exe` | 669,184 |
| `dependencies/ViGEmBusX/allow_virtualGamepadPoe2exe_to_start_always_as_admin` | 0 |
| `dependencies/ViGEmBusX/virtualGamepadPoe2.exe` | 686,080 |
| `dependencies/ggpxeditor/GgpXeditUI.exe` | 1,758,450 |
| `dependencies/ggpxeditor/oo2core.dll` | 645,400 |
| `dependencies/includes/_FUNCTIONS.AHK` | 5,748 |
| `dependencies/includes/_INCLUDES_GLOBAL` | 172 |
| `dependencies/includes/_INCLUDES_THREAD` | 2,119 |
| `dependencies/media/always_enemy_hp.png` | 5,392 |
| `dependencies/media/always_enemy_hp_a.png` | 5,460 |
| `dependencies/media/always_enemy_hp_acn.png` | 4,987 |
| `dependencies/media/always_enemy_hpcn.png` | 5,052 |
| `dependencies/media/close.png` | 4,222 |
| `dependencies/media/close_altered.png` | 4,217 |
| `dependencies/media/close_alteredcn.png` | 4,965 |
| `dependencies/media/closecn.png` | 5,007 |
| `dependencies/media/dashboard.png` | 4,909 |
| `dependencies/media/dashboard_a.png` | 4,929 |
| `dependencies/media/dc.png` | 4,509 |
| `dependencies/media/dc_altered.png` | 4,714 |
| `dependencies/media/dock_settings.png` | 2,240 |
| `dependencies/media/dock_settings_a.png` | 2,897 |
| `dependencies/media/exit.png` | 4,317 |
| `dependencies/media/exit.wav` | 589,898 |
| `dependencies/media/exit_altered.png` | 4,312 |
| `dependencies/media/exit_alteredcn.png` | 4,591 |
| `dependencies/media/exitcn.png` | 4,607 |
| `dependencies/media/gamepad_wnd.png` | 15,084 |
| `dependencies/media/ggpx_editor.png` | 4,238 |
| `dependencies/media/ggpx_editor_a.png` | 4,245 |
| `dependencies/media/kook.png` | 24,019 |
| `dependencies/media/kook_a.png` | 20,541 |
| `dependencies/media/minimap.png` | 1,540 |
| `dependencies/media/minimap_altered.png` | 1,572 |
| `dependencies/media/minimap_alteredcn.png` | 4,763 |
| `dependencies/media/minimapcn.png` | 4,817 |
| `dependencies/media/notify.wav` | 247,758 |
| `dependencies/media/overlay.png` | 4,632 |
| `dependencies/media/overlay_a.png` | 4,648 |
| `dependencies/media/pp.png` | 5,005 |
| `dependencies/media/pp_altered.png` | 4,858 |
| `dependencies/media/remove_delirium_fog.png` | 4,959 |
| `dependencies/media/remove_delirium_fog_a.png` | 4,965 |
| `dependencies/media/remove_delirium_fog_acn.png` | 5,234 |
| `dependencies/media/remove_delirium_fogcn.png` | 5,290 |
| `dependencies/media/restore.png` | 4,749 |
| `dependencies/media/restore_altered.png` | 4,840 |
| `dependencies/media/restore_alteredcn.png` | 5,070 |
| `dependencies/media/restorecn.png` | 5,154 |
| `dependencies/media/save.png` | 4,572 |
| `dependencies/media/save.wav` | 313,422 |
| `dependencies/media/save_altered.png` | 4,615 |
| `dependencies/media/save_alteredcn.png` | 4,560 |
| `dependencies/media/savecn.png` | 4,584 |
| `dependencies/media/tradebot.png` | 4,580 |
| `dependencies/media/tradebot_a.png` | 4,612 |
| `dependencies/media/virtualgamepad.png` | 4,791 |
| `dependencies/media/virtualgamepad_altered.png` | 4,807 |
| `dependencies/media/zoomout13.png` | 4,588 |
| `dependencies/media/zoomout13_altered.png` | 4,706 |
| `dependencies/media/zoomout13_alteredcn.png` | 4,775 |
| `dependencies/media/zoomout13cn.png` | 4,848 |
| `dependencies/media/zoomout16.png` | 4,633 |
| `dependencies/media/zoomout16_altered.png` | 4,721 |
| `dependencies/media/zoomout16_alteredcn.png` | 4,816 |
| `dependencies/media/zoomout16cn.png` | 4,872 |
| `dependencies/media/zoomout19.png` | 4,642 |
| `dependencies/media/zoomout19_altered.png` | 4,737 |
| `dependencies/media/zoomout19_alteredcn.png` | 4,809 |
| `dependencies/media/zoomout19cn.png` | 4,872 |
| `dependencies/overlay/overlayapp.exe` | 8,602,196 |
| `dependencies/tradebot/BuyBot.exe` | 1,222,637 |
| `main.exe` | 3,073,024 |
| `readme.txt` | 689 |
| `scripts/POE1_DPS_FLASKS_THREAD_CUSTOM.AHK` | 1,224 |
| `scripts/POE1_QUICKSILVER_FLASKS_THREAD_CUSTOM.AHK` | 2,194 |
| `scripts/POE2_ELEMENTAL_INVOCATION_THREAD_CUSTOM.AHK` | 561 |
| `scripts/POE2_FLICKER_CHARGED_STAFF_THREAD_CUSTOM.AHK` | 1,100 |
| `scripts/POE2_TEMPESTBELL_THREAD_CUSTOM.AHK` | 809 |
| `scripts/POE2_TEMPORALRIFT_THREAD_CUSTOM.AHK` | 1,358 |
| `scripts/POE2_UNBOUND_AVATAR_THREAD_CUSTOM.AHK` | 591 |
| `scripts/readme.txt` | 381 |
| `version` | 6 |

## .NET / managed assembly assessment

`ilspycmd` recognized **1 managed assembly candidate(s)**:
- `dependencies/ViGEmBusX/ViGEmWrapper.dll`

### Type/class listings

#### `ViGEmWrapper.dll`
```text
Class <Module>
Class ViGEmWrapper.Client
Class ViGEmWrapper.Ds4
Class ViGEmWrapper.Ds4+<>o__14
Class ViGEmWrapper.Xb360
Class ViGEmWrapper.Xb360+<>o__9
Class Costura.AssemblyLoader
Class ProcessedByFody
```

## Offset / memory-related source matches

Showing 1 matching source lines (maximum 500):

| Decompiled file | Line | Match |
|---|---:|---|
| `ViGEmWrapper.dll/ViGEmWrapper/Ds4.cs` | 19 | `private string _lastLightBarColor = "0x000000";` |

## Interpretation notes

- Successful decompilation proves only that the selected assembly is readable as managed .NET; it does not prove that its offsets are static or directly exposed.
- No match is not proof that offsets are absent: values may be generated, encrypted, compressed, native, or resolved dynamically.
- This report deliberately publishes findings and inventory, not the complete decompiled source.
