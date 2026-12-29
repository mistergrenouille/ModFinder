# POE-2-Assistance binary inspection

- Upstream commit: \`5c44626488d4392da1fe10db362b904b209a09a0\`
- Archive SHA-256: \`5d781c0d8189545d1cb3e9aa0b06614fe38a54aa5c8cad50addef5d83581d435\`
- Archive size: 10,362,594 bytes
- Extracted files: 95
- EXE/DLL candidates: 9

## Upstream manifest

\`\`\`text
﻿8.7
updater_true
min_updater_version=1.4





#--- LINE 9
Changelog
8.7
  - on-screen zone time: a small box in the game with the time in your current zone (ZONE INFO, off by default)
  - on-screen kill counter: your kills in the zone by rarity, normal / magic / rare / unique (ZONE INFO)
  - XP tracker, zone time and kill counter snap together into one bar when more than one is on
  - zone history now shows the time and the kills of each visit
  - atlas: Ancient Modifiers and all other map modifiers can be found with the search
  - atlas nodes: pick an Ancient Modifier from a list to mark its maps, or just mark any of them (PoE2)
  - atlas search also looks at the modifier descriptions, for example "ultimatum" (PoE2)
  - atlas mirror: search hits show how many maps you have to run to get there, nearest first (PoE2)
  - atlas mirror: new button to sort the lists by nearest or farthest first (PoE2)
  - atlas mirror: "targets" can also show the normal recruitment outposts, off by default (PoE2)
  - atlas mirror: wider side panel (PoE2)
  - lua scripting: new World.Corpses, find and mark dead enemies near you (PoE2)
  - fixed: atlas mirror sometimes showed too few maps to run, or no number, when a closed map was in the way (PoE2)
  - fixed: "Monstrous Treasure" shows its own text and icon again (PoE2)
  
  - ATLAS (PoE2): map modifiers are now found on every loaded map, also on locked maps and maps off the screen
  - ATLAS (PoE2): search for "ancient modifier" to find all maps with an Ancient Modifier
  - ATLAS (PoE2): search looks at what a modifier does. example: "ultimatum" finds maps with Trialmaster's Trainee
  - ATLAS NODES: new list with all 48 Ancient Modifiers, pick one to mark the maps that have it
  - ATLAS MIRROR: search hits now show how many maps you have to run to get there, nearest first
  - ATLAS MIRROR: new button to switch the lists between nearest first and farthest first
  - ATLAS MIRROR: targets has a new "Normal" button for Recruitment Outposts with normal troops (off by default)
  - ATLAS MIRROR: the list on the right is wider
  - ZONE INFO: new on-screen zone time, shows how long you are in the current zone (off by default)
  - ZONE INFO: new on-screen kill counter for normal, magic, rare and unique enemies (off by default)
  - ZONE INFO: XP tracker, zone time and kill counter snap together into one bar when more than one is on
  - ZONE INFO: the zone history now shows the time and the kills for each zone
  - The kill counter counts every enemy that dies near you, also kills by your minions and party members
  - Fixed: the Atlas modifier "Monstrous Treasure" showed the wrong description
  - Fixed: "maps to run" was missing or too low for some maps behind a closed map
  
  - ATLAS NODES: a rule has a "in targets" switch
    -> adds a button for that rule to the targets list in the ATLAS MIRROR

8.6
  - PATCH FIX

8.5
  --- ATLAS MIRROR ---
  
  - NEW: a white frame shows the part of the Atlas you see in the game right now. It moves and zooms with you.
  - NEW: "follow" moves the mirror along when you move the Atlas in the game. Your zoom in the mirror stays the same.
  - NEW: switches for both under mirror settings > my view. Both are on by default.
  - NEW: The Last Bastion has its own big icon and name.
  - NEW: Ruins of Kingsmarch has its own big icon and name.
  - NEW: castles have a castle icon and their name.
  - NEW: Frozen Lake and The Sanguar Sanctuary have a bat icon and their name.
  - NEW: Recruitment Outposts are a small shield with crossed swords.
  - NEW: a gold edge on the shield = Veteran troop.
  - NEW: a gold edge with a glow and a star = Elite troop.
  - NEW: all new icons are explained in the legend below the map.
  - CHANGED: the mirror is now turned to -45°, the real angle of the Atlas in the game.
  - CHANGED: Recruitment Outposts no longer show their name when you zoom in. Hover one to see its troop.
  - CHANGED: an outpost you already used is a plain dot.
  
  Good to know:
  - The frame is wider at the top because the game shows the Atlas tilted.
  - Zoomed far out, some castle names are hidden so they do not cover each other.

  - NEW: a "targets" tab: Elite and Veteran outposts, castles and Citadels you have not done yet.
  - NEW: each target shows how many maps you must run to get there. Click it to jump to it on the mirror.
  - NEW: four switches choose what the list shows.
  - CHANGED: the tab "hideout rewards" is now called "hideouts".

8.4
  - added the option to ZONE INFO to display only the part your are in
  - added a SUMMARY listing to the RUNE STONES
    - already done STONES are removed automatically
  - added TROOP SEARCH and MARKING to ATLAS NODES / ATLAS MIRROR

8.3
  - RUNE STONES has now a SUMMARY popup; off by default
  - added the option to ZONE INFO to display only the part your are in

8.2
  - LUA ENGINE speed UPDATE
  - WORLD DATA speed UPDATE
  - JITTER and STUTTER should be gone now; if it ever was a thing to begin with prior ^^

8.1
  - RUNE STONE combinations are now possible to set and mark

8.0
  - potential BUG FIX

7.9 IN DEVELOPMENT
  - added the possiblity to mute character sounds like the high pitch sound from BLOODSTALKER
  - added generally new MONSTER SPELL EFFECTS to the LIVE VISUAL like the FLAME CIRCLE WALL
  - RUNE STONES can now be browsed through with arrows < > on the popup
  - current POPUP MARKED RUNE STONE is marked on the OVERLAY

7.8
  - THE SQUIRE shows now in LUA 'WORLD.FRIENDS'

7.7 IN DEVELOPMENT

  - ZONE INFO -
    - LIVE PLAYER POSITION
    - REAL TIME point of interest and NAVMESH markers 'LIVE'
    - FULL VIEW on the browser render

  - FORCE SHOW -
    - RUNE STONES contents when nearby <3

7.6
  - added GLORY detection per skill for the LUA ENGINE
  - <3 <3 <3

7.5
  - BUG FIX ^^

7.4
  - OVERLAY
    - added RUNE STONES to FORCE SHOW
    - setup the minimum amount to get ALERTED or DRAW them differently

  - LUA ENGINE
    - added WORLD.FRIENDS so friendly UNITS can be taken into scripting

  - ATLAS MIRROR
    - the current MIRROR is saved for the character
    - you can discard it when issues occur

7.3
  - OVERLAY RANGE increase
  - OVERLAY remembers now seen things

7.2
  - fixed the Atlas mouse-over and the lines between maps after today's game patch
  - added HOTKEY for ATLAS OVERLAY toggle

7.1
  - fixed CONTROLLER with ATLAS and TRIAL overlay

7.0
  - some OVERLAY adjustments
  - 5 FOLLOWER
  - NAVMESH spam FIXED

6.9
  - VULKAN supported
  - A LOT MORE ^^

6.8
--- OVERLAY ---
  - FIXED skill cooldowns; correct keys are shown now

--- EDITOR ---
  - fixed NULL ATLAS FOG; removal of the ATLAS FOG works again like before
    - added a tiny TINT to the FOG for 'style points'
  - fixed a crash in ACT 5 with zoomout

  ---> ALL CLIENT work with DX12

6.7
--- OVERLAY ---
  - UPDATED for 1.0 <3

6.6
--- GENERAL ---
  - fixed MINIMAP REVEAL and ZOOMOUT for file checks on STAND ALONE CLIENT
  - 99.99% sure ^^

6.5
--- OVERLAY ---
  - a lot!

--- EDITOR ---
  - adjusted ZOOMOUT and MINIMAP REVEAL to work for 1.0 release
  - 99% sure it works - GOOD LUCK
  - you can apply it 'before you queue up' !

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
  - so nothing can say which node a room is. This is an
\`\`\`

## Binary inventory

| File | Size (bytes) | SHA-256 | PE type | Machine |
|---|---:|---|---|---|
| \`cports.exe\` | 195,280 | \`a82c70fe52f0142b\` | PE32+ | x64 |
| \`dependencies/ViGEmBusX/ViGEmWrapper.dll\` | 44,032 | \`9828b5e6c7a5c8e3\` | PE32 | x86 |
| \`dependencies/ViGEmBusX/_virtualGamepadPoe2.exe\` | 669,184 | \`9f18e298b1b8d140\` | PE32+ | x64 |
| \`dependencies/ViGEmBusX/virtualGamepadPoe2.exe\` | 686,592 | \`06fcbc1eac9fb3b7\` | PE32+ | x64 |
| \`dependencies/ggpxeditor/GgpXeditUI.exe\` | 2,578,162 | \`c5389360032fa336\` | PE32+ | x64 |
| \`dependencies/ggpxeditor/oo2core.dll\` | 645,400 | \`4758c7901cbd68df\` | PE32+ | x64 |
| \`dependencies/overlay/overlayapp.exe\` | 9,938,004 | \`870b7af48e4eaef9\` | PE32+ | x64 |
| \`dependencies/tradebot/BuyBot.exe\` | 1,222,637 | \`be91fd6c40d094c1\` | PE32+ | x64 |
| \`main.exe\` | 3,073,024 | \`59831545bd63146b\` | PE32+ | x64 |

## Managed .NET assemblies

### \`dependencies/ViGEmBusX/ViGEmWrapper.dll\`
\`\`\`text
Class <Module>
Class ViGEmWrapper.Client
Class ViGEmWrapper.Ds4
Class ViGEmWrapper.Ds4+<>o__14
Class ViGEmWrapper.Xb360
Class ViGEmWrapper.Xb360+<>o__9
Class Costura.AssemblyLoader
Class ProcessedByFody
\`\`\`

## Native PE inspection

### \`cports.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0x1FE50\`
- Sections: 5, imported DLLs: 10, extracted strings: 1419

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 128,599 | 129,024 | 6.31 |
| \`.rdata\` | 23,450 | 23,552 | 5.35 |
| \`.data\` | 16,824 | 2,560 | 1.20 |
| \`.pdata\` | 4,284 | 4,608 | 4.98 |
| \`.rsrc\` | 22,412 | 22,528 | 4.77 |

**Imports of interest**

- \`KERNEL32.dll!DeviceIoControl\`
- \`KERNEL32.dll!ReadProcessMemory\`
- \`KERNEL32.dll!LoadLibraryExA\`
- \`KERNEL32.dll!OpenProcess\`
- \`KERNEL32.dll!GetProcAddress\`
- \`KERNEL32.dll!LoadLibraryA\`

**Memory / PoE / offset-related strings**

- \`ResolveAddresses\`
- \`DisplayPortInAddress\`
- \`%Process_ID.5% %Process_Name.20% %Protocol.5% %Local_Address.25% %Remote_Address.35% %User_Name.40%\`
- \`Exception %8.8X at address %16.16I64X in module %s\`
- \`NtOpenProcess\`
- \`OpenProcessToken\`
- \`RtlIpv6AddressToStringA\`
- \`Module32First\`
- \`Module32Next\`
- \`GetModuleBaseNameA\`
- \`EnumProcessModules\`
- \`GetModuleFileNameExA\`
- \`GetModuleInformation\`
- \`OpenProcess\`
- \`GetProcAddress\`
- \`GetModuleHandleA\`
- \`SetFilePointer\`
- \`GetModuleFileNameA\`
- \`GetCurrentProcessId\`
- \`ReadProcessMemory\`
- \`GetWindowThreadProcessId\`
- \`      <assemblyIdentity type="Win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0" processorArchitecture="amd64" publicKeyToken="6595b64144ccf1df" language="*"></assemblyIdentity>\`
- \`\Device\PhysicalMemory\`
- \`Copy Remote &IP Address\`
- \`Display Items Without Remote Address\`
- \`Hide Items With Loopback Address\`
- \`Display Port In The address\`
- \`Resolve IP Addresses\`
- \`Selected Remote Addresses\`
- \`Selected Remote Addresses\`
- \`Copy Remote &IP Address\`
- \`Local Address\`
- \`Remote Address\`
- \`Module Filename\`
### \`dependencies/ViGEmBusX/ViGEmWrapper.dll\`
- Type: PE32, machine: x86, image base: \`0x400000\`
- Entry point RVA: \`0xC26E\`
- Sections: 3, imported DLLs: 1, extracted strings: 386

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 41,588 | 41,984 | 7.77 |
| \`.rsrc\` | 1,024 | 1,024 | 2.90 |
| \`.reloc\` | 12 | 512 | 0.08 |

**Imports of interest**

- No obvious process-memory API imports found in the PE import table.

**Memory / PoE / offset-related strings**

- \`<Module>\`
- \`MemoryStream\`
- \`0x000000\`
- **Packing/compression clue:** at least one section has entropy above 7.2 bits/byte. This is only a heuristic, not proof of packing.
### \`dependencies/ViGEmBusX/_virtualGamepadPoe2.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0x16B392\`
- Sections: 3, imported DLLs: 14, extracted strings: 1983

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.MPRESS1\` | 1,482,752 | 442,368 | 8.00 |
| \`.MPRESS2\` | 3,724 | 4,096 | 5.71 |
| \`.rsrc\` | 222,068 | 222,208 | 3.32 |

**Imports of interest**

- \`KERNEL32!GetProcAddress\`

**Memory / PoE / offset-related strings**

- \`GetModuleHandleA\`
- \`GetProcAddress\`
- \`GetModuleBaseNameW\`
- \`<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0" xmlns:v3="urn:schemas-microsoft-com:asm.v3"><assemblyIdentity version="1.1.00.00" name="AutoHotkey" type="win32" /><dependency><dependentAssembly><assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0" processorArchitecture="*" publicKeyToken=\`
- **Packing/compression clue:** at least one section has entropy above 7.2 bits/byte. This is only a heuristic, not proof of packing.
### \`dependencies/ViGEmBusX/virtualGamepadPoe2.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0x16F1E0\`
- Sections: 3, imported DLLs: 14, extracted strings: 2071

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`UPX0\` | 1,040,384 | 0 | 0.00 |
| \`UPX1\` | 462,848 | 462,336 | 8.00 |
| \`.rsrc\` | 225,280 | 223,232 | 3.33 |

**Imports of interest**

- \`KERNEL32.DLL!LoadLibraryA\`
- \`KERNEL32.DLL!GetProcAddress\`
- \`KERNEL32.DLL!VirtualProtect\`

**Memory / PoE / offset-related strings**

- \`<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0" xmlns:v3="urn:schemas-microsoft-com:asm.v3"><assemblyIdentity version="1.1.00.00" name="AutoHotkey" type="win32" /><dependency><dependentAssembly><assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0" processorArchitecture="*" publicKeyToken=\`
- \`GetProcAddress\`
- \`GetModuleBaseNameW\`
- **Packing/compression clue:** at least one section has entropy above 7.2 bits/byte. This is only a heuristic, not proof of packing.
### \`dependencies/ggpxeditor/GgpXeditUI.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0x11AD0\`
- Sections: 6, imported DLLs: 12, extracted strings: 30067

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 90,780 | 91,136 | 6.35 |
| \`.rdata\` | 48,414 | 48,640 | 4.84 |
| \`.data\` | 6,200 | 2,560 | 2.40 |
| \`.pdata\` | 5,148 | 5,632 | 4.85 |
| \`.reloc\` | 824 | 1,024 | 4.81 |
| \`.rsrc\` | 1,460 | 1,536 | 4.22 |

**Imports of interest**

- \`KERNEL32.dll!LoadLibraryExW\`
- \`KERNEL32.dll!LoadLibraryA\`
- \`KERNEL32.dll!GetProcAddress\`

**Memory / PoE / offset-related strings**

- \`address family not supported\`
- \`address in use\`
- \`address not available\`
- \`bad address\`
- \`destination address required\`
- \`no such device or address\`
- \`not enough memory\`
- \``vbase destructor'\`
- \``vector deleting destructor'\`
- \``default constructor closure'\`
- \``scalar deleting destructor'\`
- \``vector constructor iterator'\`
- \``vector destructor iterator'\`
- \``vector vbase constructor iterator'\`
- \``eh vector constructor iterator'\`
- \``eh vector destructor iterator'\`
- \``eh vector vbase constructor iterator'\`
- \``copy constructor closure'\`
- \``local vftable constructor closure'\`
- \``managed vector constructor iterator'\`
- \``managed vector destructor iterator'\`
- \``eh vector copy constructor iterator'\`
- \``eh vector vbase copy constructor iterator'\`
- \``dynamic atexit destructor for '\`
- \``vector copy constructor iterator'\`
- \``vector vbase copy constructor iterator'\`
- \``managed vector copy constructor iterator'\`
- \`GetProcAddress\`
- \`GetModuleHandleW\`
- \`GetModuleHandleExW\`
- \`GetModuleFileNameW\`
- \`EncodePointer\`
- \`DecodePointer\`
- \`GetCurrentProcessId\`
- \`  <assemblyIdentity version="1.0.0.0" name="MyApplication.app"/>\`
- \`<Module>\`
- \`<Module>{BDF8E982-A44A-4A61-BB17-616A7CA12316}\`
- \`<Module>{0efd77a9-1e83-4e43-a049-a16db51ccc13}\`
- \`aoBbG9hMr05xflFRtqc\`
- \`OngcYOmmM2AoBaltxBV\`
- \`vP3nntCgwoUMAOblrf1\`
- \`InitializeComponent\`
- \`Deconstruct\`
- \`System.Windows.Markup.IComponentConnector.Connect\`
- \`IComponentConnector\`
- \`System.ComponentModel\`
- \`FrameworkPropertyMetadata\`
- \`FrameworkPropertyMetadataOptions\`
- \`get_LauncherProcessId\`
- \`LauncherProcessId\`
- \`System.ComponentModel.TypeConverter\`
- \`PtrToStructure\`
- \`StructureToPtr\`
- \`ReadOnlyMemory`1\`
- \`S0HC88ip2eAoBvJgngj\`
- \`TextPointer\`
- \`MemoryStream\`
- \`get_MetadataToken\`
- \`get_Module\`
- \`Module\`
- \`GetDelegateForFunctionPointer\`
- \`GetProcAddress\`
- \`get_ManifestModule\`
- \`get_ModuleVersionId\`
- \`Pointer\`
- \`ProcessModule\`
- \`get_ModuleHandle\`
- \`ModuleHandle\`
- \`GetModules\`
- \`get_Modules\`
- \`ProcessModuleCollection\`
- \`get_BaseAddress\`
- \`GetFunctionPointerForDelegate\`
- \`get_ModuleName\`
- \`zqADuuAoBDxEKFPX1JX\`
- \`lpAddress\`
- \`dwProcessId\`
- \`lpBaseAddress\`
- \`offset\`
- \`GetRuntimeTypeHandleFromMetadataToken\`
- \`GetRuntimeFieldHandleFromMetadataToken\`
- \`PropertyMetadata\`
- \`LoadComponent\`
- \`OverrideMetadata\`
- \`get_MainModule\`
- \`Component\`
- \`System.ComponentModel.Primitives\`
- \`UnmanagedFunctionPointerAttribute\`
- \`  <assemblyIdentity version="1.0.0.0" name="MyApplication.app"/>\`
- \`      "System.Reflection.Metadata.MetadataUpdater.IsSupported": false,\`
- \`MemoryEnumerable`1\`
- \`PointerMemoryManager`1\`
- \`ReadOnlyMemory`1\`
- \`<memory>5__3\`
- \`<Module>\`
- \`<memory>P\`
- \`ReadAtOffsetAsync\`
- \`WriteAtOffsetAsync\`
- \`<Offset>k__BackingField\`
- \`<EndOffset>k__BackingField\`
- \`GetOffsetAndEnd\`
- \`MemoryHandle\`
- \`AssemblyMetadataAttribute\`
- \`get_HasComponentSize\`
- \`GetOffsetAndLength\`
- \`MemoryMarshal\`
- \`System.ComponentModel\`
- \`MemoryStream\`
- \`IsAddressLessThan\`
- \`ConstructorInfo\`
- \`AsPointer\`
- \`pointer\`
- \`constructor\`
- \`MemoryExtensions\`
- \`Deconstruct\`
- \`get_Offset\`
- \`set_Offset\`
- \`get_EndOffset\`
- \`set_EndOffset\`
- \`ByteOffset\`
- \`SeekCheckOffset\`
- \`ReadAtOffset\`
- \`WriteAtOffset\`
- \`GetOffset\`
- \`offset\`
- \`System.Memory\`
- \`AsMemory\`
- \`GetMemory\`
- \`AsReadOnlyMemory\`
- \`memory\`
- \`RefStructs\`
- \`Offset\`
- \`Offset\`
- \`ReadOnlyMemory`1\`
- \`<Module>\`
- \`metadata\`
- \`OodleLZDecoder_MemorySizeNeeded\`
- \`<Offset>k__BackingField\`
- \`AssemblyMetadataAttribute\`
- \`decoderMemorySize\`
- \`GetOffsetAndLength\`
- \`MemoryMarshal\`
- \`System.ComponentModel\`
- \`MemoryStream\`
- \`IsAddressLessThan\`
- \`AsPointer\`
- \`MemoryExtensions\`
- \`get_Offset\`
- \`set_Offset\`
- \`AddByteOffset\`
- \`offset\`
- \`System.Memory\`
- \`preAllocatedMemory\`
- \`decoderMemory\`
- \`NLibrary for bundles in Content.ggpk of game PathOfExile (Rewrite of LibBundle)\`
- \`preAllocatedMemory\`
- \`<Module>\`
- \`AssemblyMetadataAttribute\`
- \`get_BaseAddress\`
- \`set_BaseAddress\`
- (truncated; 2556 additional matching strings omitted)
### \`dependencies/ggpxeditor/oo2core.dll\`
- Type: PE32+, machine: x64, image base: \`0x180000000\`
- Entry point RVA: \`0x825B4\`
- Sections: 5, imported DLLs: 4, extracted strings: 3701

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 534,759 | 535,040 | 6.46 |
| \`.rdata\` | 91,322 | 91,648 | 5.58 |
| \`.data\` | 2,808 | 1,024 | 4.11 |
| \`.pdata\` | 8,640 | 8,704 | 5.79 |
| \`.reloc\` | 320 | 512 | 3.61 |

**Imports of interest**

- No obvious process-memory API imports found in the PE import table.

**Memory / PoE / offset-related strings**

- \`OODLE ERROR : corruption : offsets_count == offsets_count_2\`
- \`oo2::vector_storage_a<struct oo2::newlz_encoder_parse>::needmakefit\`
- \`OODLE ERROR : corruption : (UINTa)neg_offset >= (UINTa) (window_base - to_ptr)\`
- \`OODLE ERROR : corruption : offsets_ptr == offsets_end\`
- \`OODLE ERROR : newLZ_get_offsets_excesses failed\`
- \`oo2::vector_storage_a<struct oo2::newlzhc_encoder_parse>::needmakefit\`
- \`OODLE ERROR : corruption : (SINTa)off24 <= max_offset\`
- \`OODLE ERROR : corruption : (escape_offset_ptr < escape_offset_end)\`
- \`oo2::vector_storage_a<struct oo2::newlzf_encoder_parse>::needmakefit\`
- \`OODLE ERROR : corruption : ((SINTa)off24 <= max_offset)\`
- \` identity\`
- \`oo2::vector_storage_a<struct oo2::indexed_interval>::needmakefit\`
- \`oo2::vector_storage_a<struct oo2::entropyset>::needmakefit\`
- \`oo2::vector_storage_a<struct oo2::entropyset_codelens_U16_256>::needmakefit\`
- \`v:\devel\projects\oodle2\core\newlz_offsets.cpp\`
- \`OODLE ERROR : offsets_alt_comp_len1 failed!\`
- \`OODLE ERROR : offsets_alt_comp_len2 failed!\`
- \`oo2::LRMScanner_Init\`
- \`oo2::vector_storage<struct oo2::LRMEntry>::makefit1\`
- \`oo2::vector_storage<struct oo2::LRM *>::makefit1\`
- \`oo2::vector_storage_a<struct oo2::lazy_merge_candidate>::needmakefit\`
- \`Oodle wants to allocate memory but memory allocations are disabled!\`
- \`OODLE ERROR : OodleLZDecoder_MemorySizeNeeded: legacy compressors not supported!\`
- \`or write-combined memory! This is extremely slow. See "How do I\`
- \`decompress to graphics memory quickly?" in the Oodle FAQ.\`
- \`OODLE ERROR : Heterogenous compressor file with insufficient decoder memory size!\`
- \`OODLE ERROR : LZ corruption : wholematch offset too large!\`
- \`OODLE ERROR : OodleLZ_Decompress: asked for threaded decode but decoderMemory < OodleLZ_ThreadPhased_BlockDecoderMemorySizeNeeded\`
- \`OODLE ERROR : OodleLZ_Decompress : decoder memory given, but too small!\`
- \`OODLE ERROR : dictionary offset must be a multiple of OODLELZ_BLOCK_LEN\`
- \`OODLE ERROR : OodleKraken_Decode_Headerless : decoder memory given, but too small!\`
- \`OODLE ERROR : OodleKraken_Decode_Headerless : decoder memory allocation failed!\`
- \`OODLE ERROR : LZ corruption : LZB offset out of bounds\`
- \`oo2::vector_storage<struct oo2::UnpackedMatchPair>::makefit1\`
- \`OodleLZDecoder_MemorySizeNeeded\`
- \`OodleLZ_GetSeekTableMemorySizeNeeded\`
- \`OodleLZ_ThreadPhased_BlockDecoderMemorySizeNeeded\`
- \`GetCurrentProcessId\`
### \`dependencies/overlay/overlayapp.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0x11AD0\`
- Sections: 6, imported DLLs: 12, extracted strings: 102811

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 90,780 | 91,136 | 6.35 |
| \`.rdata\` | 48,414 | 48,640 | 4.84 |
| \`.data\` | 6,200 | 2,560 | 2.40 |
| \`.pdata\` | 5,148 | 5,632 | 4.85 |
| \`.reloc\` | 824 | 1,024 | 4.81 |
| \`.rsrc\` | 1,508 | 1,536 | 4.26 |

**Imports of interest**

- \`KERNEL32.dll!LoadLibraryExW\`
- \`KERNEL32.dll!LoadLibraryA\`
- \`KERNEL32.dll!GetProcAddress\`

**Memory / PoE / offset-related strings**

- \`address family not supported\`
- \`address in use\`
- \`address not available\`
- \`bad address\`
- \`destination address required\`
- \`no such device or address\`
- \`not enough memory\`
- \``vbase destructor'\`
- \``vector deleting destructor'\`
- \``default constructor closure'\`
- \``scalar deleting destructor'\`
- \``vector constructor iterator'\`
- \``vector destructor iterator'\`
- \``vector vbase constructor iterator'\`
- \``eh vector constructor iterator'\`
- \``eh vector destructor iterator'\`
- \``eh vector vbase constructor iterator'\`
- \``copy constructor closure'\`
- \``local vftable constructor closure'\`
- \``managed vector constructor iterator'\`
- \``managed vector destructor iterator'\`
- \``eh vector copy constructor iterator'\`
- \``eh vector vbase copy constructor iterator'\`
- \``dynamic atexit destructor for '\`
- \``vector copy constructor iterator'\`
- \``vector vbase copy constructor iterator'\`
- \``managed vector copy constructor iterator'\`
- \`GetProcAddress\`
- \`GetModuleHandleW\`
- \`GetModuleHandleExW\`
- \`GetModuleFileNameW\`
- \`EncodePointer\`
- \`DecodePointer\`
- \`GetCurrentProcessId\`
- \`  <assemblyIdentity version="1.0.0.0" name="MyApplication.app"/>\`
- \`<Module>\`
- \`AtlasIconCache\`
- \`EntityDrawRules\`
- \`AtlasRoutePoint\`
- \`AtlasRouteFrame\`
- \`AtlasMark\`
- \`AtlasIconFiles\`
- \`AtlasLiveSnapshot\`
- \`AtlasLiveNode\`
- \`AtlasMirror\`
- \`AtlasMirrorView\`
- \`AtlasTargetRule\`
- \`AtlasRouteView\`
- \`AtlasMirrorNode\`
- \`AtlasMirrorStore\`
- \`AtlasMirrorFile\`
- \`AtlasMirrorFileNode\`
- \`AtlasViewFrame\`
- \`AtlasViewAnswer\`
- \`EntityFilters\`
- \`LandmarkPattern\`
- \`LandmarkPatterns\`
- \`PoeMemory\`
- \`AtlasNodePattern\`
- \`AtlasSettings\`
- \`<Module>{6590A36C-80EC-46B1-B73A-95589496D984}\`
- \`<Module>{d6281f2b-13f8-4ec2-b054-c120a754d36a}\`
- \`pnRydyLBk0XcdfCEiUgI\`
- \`get_entityCount\`
- \`get_remoteOffsetsSynced\`
- \`entityCount\`
- \`remoteOffsetsSynced\`
- \`<entityCount>j__TPar\`
- \`<remoteOffsetsSynced>j__TPar\`
- \`get_metadata\`
- \`metadata\`
- \`<metadata>j__TPar\`
- \`get_patterns\`
- \`patterns\`
- \`<patterns>j__TPar\`
- \`get_hiddenTableOffsetX\`
- \`get_hiddenTableOffsetY\`
- \`get_trialLabelOffsetX\`
- \`get_trialLabelOffsetY\`
- \`get_markOffsetX\`
- \`get_markOffsetY\`
- \`hiddenTableOffsetX\`
- \`hiddenTableOffsetY\`
- \`trialLabelOffsetX\`
- \`trialLabelOffsetY\`
- \`markOffsetX\`
- \`markOffsetY\`
- \`<hiddenTableOffsetX>j__TPar\`
- \`<hiddenTableOffsetY>j__TPar\`
- \`<trialLabelOffsetX>j__TPar\`
- \`<trialLabelOffsetY>j__TPar\`
- \`<markOffsetX>j__TPar\`
- \`<markOffsetY>j__TPar\`
- \`get_xpHudOffsetX\`
- \`get_xpHudOffsetY\`
- \`get_zoneTimeHudOffsetX\`
- \`get_zoneTimeHudOffsetY\`
- \`get_killHudOffsetX\`
- \`get_killHudOffsetY\`
- \`get_groundUniqueOffsetX\`
- \`get_groundUniqueOffsetY\`
- \`xpHudOffsetX\`
- \`xpHudOffsetY\`
- \`zoneTimeHudOffsetX\`
- \`zoneTimeHudOffsetY\`
- \`killHudOffsetX\`
- \`killHudOffsetY\`
- \`groundUniqueOffsetX\`
- \`groundUniqueOffsetY\`
- \`<xpHudOffsetX>j__TPar\`
- \`<xpHudOffsetY>j__TPar\`
- \`<zoneTimeHudOffsetX>j__TPar\`
- \`<zoneTimeHudOffsetY>j__TPar\`
- \`<killHudOffsetX>j__TPar\`
- \`<killHudOffsetY>j__TPar\`
- \`<groundUniqueOffsetX>j__TPar\`
- \`<groundUniqueOffsetY>j__TPar\`
- \`get_offsetX\`
- \`get_offsetY\`
- \`offsetX\`
- \`offsetY\`
- \`<offsetX>j__TPar\`
- \`<offsetY>j__TPar\`
- \`get_atlasNodePatterns\`
- \`get_drawOffsetX\`
- \`get_drawOffsetY\`
- \`get_atlasContentIcons\`
- \`get_atlasContentIconSize\`
- \`get_atlasContentIconsAlways\`
- \`atlasNodePatterns\`
- \`drawOffsetX\`
- \`drawOffsetY\`
- \`atlasContentIcons\`
- \`atlasContentIconSize\`
- \`atlasContentIconsAlways\`
- \`<atlasNodePatterns>j__TPar\`
- \`<drawOffsetX>j__TPar\`
- \`<drawOffsetY>j__TPar\`
- \`<atlasContentIcons>j__TPar\`
- \`<atlasContentIconSize>j__TPar\`
- \`<atlasContentIconsAlways>j__TPar\`
- \`get_memoryMb\`
- \`memoryMb\`
- \`<memoryMb>j__TPar\`
- \`MemoryReader\`
- \`Pattern\`
- \`AobPatterns\`
- \`AobScanner\`
- \`ScanForResolvedAddresses\`
- \`GameStatesPattern\`
- \`FileRootPattern2\`
- \`FileRootPattern\`
- \`AreaChangeCounterPattern\`
- \`AreaChangeCounterPattern2\`
- \`Deconstruct\`
- \`EntityDot\`
- \`EntityCategory\`
- \`GetFunctionPointerForDelegate\`
- \`OffsetX\`
- \`OffsetY\`
- (truncated; 7339 additional matching strings omitted)
### \`dependencies/tradebot/BuyBot.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0x11AD0\`
- Sections: 6, imported DLLs: 12, extracted strings: 11286

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 90,780 | 91,136 | 6.35 |
| \`.rdata\` | 48,414 | 48,640 | 4.84 |
| \`.data\` | 6,200 | 2,560 | 2.39 |
| \`.pdata\` | 5,148 | 5,632 | 4.85 |
| \`.reloc\` | 824 | 1,024 | 4.81 |
| \`.rsrc\` | 1,420 | 1,536 | 4.11 |

**Imports of interest**

- \`KERNEL32.dll!LoadLibraryExW\`
- \`KERNEL32.dll!LoadLibraryA\`
- \`KERNEL32.dll!GetProcAddress\`

**Memory / PoE / offset-related strings**

- \`address family not supported\`
- \`address in use\`
- \`address not available\`
- \`bad address\`
- \`destination address required\`
- \`no such device or address\`
- \`not enough memory\`
- \``vbase destructor'\`
- \``vector deleting destructor'\`
- \``default constructor closure'\`
- \``scalar deleting destructor'\`
- \``vector constructor iterator'\`
- \``vector destructor iterator'\`
- \``vector vbase constructor iterator'\`
- \``eh vector constructor iterator'\`
- \``eh vector destructor iterator'\`
- \``eh vector vbase constructor iterator'\`
- \``copy constructor closure'\`
- \``local vftable constructor closure'\`
- \``managed vector constructor iterator'\`
- \``managed vector destructor iterator'\`
- \``eh vector copy constructor iterator'\`
- \``eh vector vbase copy constructor iterator'\`
- \``dynamic atexit destructor for '\`
- \``vector copy constructor iterator'\`
- \``vector vbase copy constructor iterator'\`
- \``managed vector copy constructor iterator'\`
- \`GetProcAddress\`
- \`GetModuleHandleW\`
- \`GetModuleHandleExW\`
- \`GetModuleFileNameW\`
- \`EncodePointer\`
- \`DecodePointer\`
- \`GetCurrentProcessId\`
- \`  <assemblyIdentity version="1.0.0.0" name="MyApplication.app"/>\`
- \`<Module>\`
- \`<GoToHideoutAsync>d__63\`
- \`<Module>{B17827A3-AA43-44E3-A9CE-96A0A62ACFFD}\`
- \`<Module>{b2264141-ddca-42fd-ad5e-5937ba3b3c28}\`
- \`InitializeComponent\`
- \`get_BackToHideout\`
- \`set_BackToHideout\`
- \`BackToHideout\`
- \`get_OffsetX\`
- \`set_OffsetX\`
- \`get_OffsetY\`
- \`set_OffsetY\`
- \`OffsetX\`
- \`OffsetY\`
- \`s0Xf45KLEV\`
- \`BackToHideoutToggle\`
- \`System.Windows.Markup.IComponentConnector.Connect\`
- \`IComponentConnector\`
- \`GetWindowThreadProcessId\`
- \`MemoryStream\`
- \`get_MetadataToken\`
- \`get_Module\`
- \`Module\`
- \`GetDelegateForFunctionPointer\`
- \`GetProcAddress\`
- \`get_ManifestModule\`
- \`get_ModuleVersionId\`
- \`Pointer\`
- \`ProcessModule\`
- \`get_ModuleHandle\`
- \`ModuleHandle\`
- \`GetModules\`
- \`get_Modules\`
- \`ProcessModuleCollection\`
- \`get_BaseAddress\`
- \`GetFunctionPointerForDelegate\`
- \`get_ModuleName\`
- \`lpAddress\`
- \`dwProcessId\`
- \`lpBaseAddress\`
- \`offset\`
- \`GetRuntimeTypeHandleFromMetadataToken\`
- \`GetRuntimeFieldHandleFromMetadataToken\`
- \`Nv00x8BCkK\`
- \`LoadComponent\`
- \`get_MainModule\`
- \`System.ComponentModel\`
- \`UnmanagedFunctionPointerAttribute\`
- \`backToHideout\`
- \`+BuyBot.Orchestrator+<GoToHideoutAsync>d__63\`
- \`  <assemblyIdentity version="1.0.0.0" name="MyApplication.app"/>\`
- \`      "System.Reflection.Metadata.MetadataUpdater.IsSupported": false,\`
- \`<GdipGetPenDashOffset>g____PInvoke\|241_0\`
- \`<GdipPrivateAddMemoryFont>g____PInvoke\|191_0\`
- \`<GdipSetPenDashOffset>g____PInvoke\|242_0\`
- \`<OffsetViewportOrgEx>g____PInvoke\|53_0\`
- \`<GdipSetPixelOffsetMode>g____PInvoke\|266_0\`
- \`<GdipIsMatrixIdentity>g____PInvoke\|296_0\`
- \`<GdipGetPixelOffsetMode>g____PInvoke\|267_0\`
- \`PNGSignature1\`
- \`PNGSignature2\`
- \`<Module>\`
- \`s_memoryBMP\`
- \`STG_E_INVALIDPOINTER\`
- \`PHYSICALOFFSETX\`
- \`get_OffsetX\`
- \`offsetX\`
- \`PHYSICALOFFSETY\`
- \`get_OffsetY\`
- \`offsetY\`
- \`<TransformOffset>k__BackingField\`
- \`get_PixelOffsetMode\`
- \`set_PixelOffsetMode\`
- \`GdipGetPixelOffsetMode\`
- \`GdipSetPixelOffsetMode\`
- \`pixelOffsetMode\`
- \`get_Module\`
- \`dSignature\`
- \`HasPngSignature\`
- \`PtrToStructure\`
- \`GetFunctionPointerForDelegate\`
- \`AssemblyMetadataAttribute\`
- \`__offsetX_native\`
- \`__offsetY_native\`
- \`__pixelOffsetMode_native\`
- \`__memorydash_native\`
- \`__firstTabOffset_native\`
- \`__dwOffset_native\`
- \`__offset_native\`
- \`__dashoffset_native\`
- \`__memory_native\`
- \`lStructSize\`
- \`WmfOffsetViewportOrg\`
- \`WmfOffsetWindowOrg\`
- \`memorydash\`
- \`WmfDibCreatePatternBrush\`
- \`WmfCreatePatternBrush\`
- \`MemoryMarshal\`
- \`System.ComponentModel\`
- \`MemoryStream\`
- \`EmfOffsetClipRgn\`
- \`WmfOffsetCilpRgn\`
- \`System.ComponentModel.Design.Serialization\`
- \`OutOfMemoryException\`
- \`SigPattern\`
- \`get_DashPattern\`
- \`set_DashPattern\`
- \`EnsureValidDashPattern\`
- \`get_InvalidDashPattern\`
- \`ConstructorInfo\`
- \`OffsetClip\`
- \`get_MemoryBmp\`
- \`System.Drawing.DefaultComponent.bmp\`
- \`pointerToBuffer\`
- \`ValueTypePointer\`
- \`GetDelegateForFunctionPointer\`
- \`ToPointer\`
- \`System.ComponentModel.TypeConverter\`
- \`GetConstructor\`
- \`_createdByDefaultConstructor\`
- \`StructureToPtr\`
- \`System.ComponentModel.Primitives\`
- \`get_SignatureMasks\`
- \`set_SignatureMasks\`
- \`_signatureMasks\`
- (truncated; 57 additional matching strings omitted)
### \`main.exe\`
- Type: PE32+, machine: x64, image base: \`0x140000000\`
- Entry point RVA: \`0xC86C4\`
- Sections: 5, imported DLLs: 16, extracted strings: 14118

**Sections and entropy**

| Section | Virtual size | Raw size | Shannon entropy (bits) |
|---|---:|---:|---:|
| \`.text\` | 946,040 | 946,176 | 6.53 |
| \`.rdata\` | 259,764 | 260,096 | 5.09 |
| \`.data\` | 46,052 | 16,384 | 3.34 |
| \`.pdata\` | 30,996 | 31,232 | 6.04 |
| \`.rsrc\` | 1,817,916 | 1,818,112 | 7.99 |

**Imports of interest**

- \`KERNEL32.dll!LoadLibraryA\`
- \`KERNEL32.dll!WriteProcessMemory\`
- \`KERNEL32.dll!ReadProcessMemory\`
- \`KERNEL32.dll!OpenProcess\`
- \`KERNEL32.dll!DeviceIoControl\`
- \`KERNEL32.dll!CreateToolhelp32Snapshot\`
- \`KERNEL32.dll!Process32FirstW\`
- \`KERNEL32.dll!Process32NextW\`
- \`KERNEL32.dll!LoadLibraryExW\`
- \`KERNEL32.dll!GetProcAddress\`
- \`KERNEL32.dll!LoadLibraryW\`
- \`KERNEL32.dll!VirtualProtect\`
- \`ADVAPI32.dll!OpenProcessToken\`

**Memory / PoE / offset-related strings**

- \``vbase destructor'\`
- \``vector deleting destructor'\`
- \``default constructor closure'\`
- \``scalar deleting destructor'\`
- \``vector constructor iterator'\`
- \``vector destructor iterator'\`
- \``vector vbase constructor iterator'\`
- \``eh vector constructor iterator'\`
- \``eh vector destructor iterator'\`
- \``eh vector vbase constructor iterator'\`
- \``copy constructor closure'\`
- \``local vftable constructor closure'\`
- \``managed vector constructor iterator'\`
- \``managed vector destructor iterator'\`
- \``eh vector copy constructor iterator'\`
- \``eh vector vbase copy constructor iterator'\`
- \``dynamic atexit destructor for '\`
- \``vector copy constructor iterator'\`
- \``vector vbase copy constructor iterator'\`
- \``managed vector copy constructor iterator'\`
- \`Failed to allocate memory\`
- \`Can get memory only of a memory-mapped zip\`
- \`Not enough space allocated for memory zip\`
- \`\ at end of pattern\`
- \`\c at end of pattern\`
- \`reference to non-existent subpattern\`
- \`erroffset passed as NULL\`
- \`failed to get memory\`
- \`syntax error in subpattern name (missing terminator)\`
- \`two named subpatterns have the same name\`
- \`subpattern name is too long (maximum 32 characters)\`
- \`too many named subpatterns (maximum 10000)\`
- \`repeated subpattern is too long\`
- \`internal error: previously-checked referenced subpattern not found\`
- \`subpattern name expected\`
- \`different names for subpatterns of the same number are not allowed\`
- \`disallowed Unicode code point (>= 0xd800 && <= 0xdfff)\`
- \`AutoHotkey.MemoryModule.temp.manifest\`
- \`GetProcessId\`
- \`failed to get memory\`
- \`GetModuleBaseNameW\`
- \`GetModuleFileNameExW\`
- \`GetModuleHandleA\`
- \`GetModuleFileNameA\`
- \`GetProcAddress\`
- \`GetModuleHandleW\`
- \`SetFilePointerEx\`
- \`SetFilePointer\`
- \`FlushInstructionCache\`
- \`GetModuleFileNameW\`
- \`WriteProcessMemory\`
- \`ReadProcessMemory\`
- \`GetCurrentProcessId\`
- \`OpenProcess\`
- \`GetWindowThreadProcessId\`
- \`CreatePatternBrush\`
- \`OpenProcessToken\`
- \`EncodePointer\`
- \`GetModuleHandleExW\`
- \`.?AVMetaObject@@\`
- \`.?AVEnumerator@Struct@@\`
- \`.?AVStruct@@\`
- \`<assemblyIdentity\`
- \`<assemblyIdentity\`
- \`ERROR : Unable to initialize critical section in CAtlBaseModule\`
- \`Invalid memory read/write.\`
- \` {address: 0x%IX}\`
- \`Out of memory.\`
- \`Struct\`
- \`GlobalStruct\`
- \`IPAddress1\`
- \`IPAddress2\`
- \`IPAddress3\`
- \`IPAddress4\`
- \`MemoryModule\`
- \`ModuleHandle\`
- \`ScriptStruct\`
- \`MemoryLoadLibrary\`
- \`MemoryCallEntryPoint\`
- \`MemoryGetProcAddress\`
- \`MemoryFreeLibrary\`
- \`MemoryFindResource\`
- \`MemorySizeOfResource\`
- \`MemoryLoadResource\`
- \`MemoryLoadString\`
- \`ZipRawMemory\`
- \`UnZipRawMemory\`
- \`GetAddress\`
- \`Out of memory.  The current thread will exit.\`
- \`Invalid Control Type or Component Type\`
- \`Mixer Doesn't Support This Component Type\`
- \`Mixer Doesn't Have That Many of That Component Type\`
- \`Component Doesn't Support This Control Type\`
- \`Compile error %d at offset %d: %hs\`
- \`lMemory limit reached (see #MaxMem in the help file).\`
- \`i)^(union\|struct)?\s*(\{\|\})\s*\K\`
- \`struct\`
- \`Invalid structure definition.\`
- \`Bit field must not be a pointer\`
- \`Struct.Enumerator\`
- \` PTR SHORT INT INT8 INT16 INT32 INT64 CHAR ACCESS_MASK PVOID VOID HALF_PTR BOOL LONG LONG32 LONGLONG LONG64 USN INT_PTR LONG_PTR POINTER_64 POINTER_SIGNED SIGNED SSIZE_T WPARAM __int64 \`
- \`GetPointer\`
- \`IsPointer\`
- \`Offset\`
- \` INT64 UINT64 DOUBLE __int64 LONGLONG LONG64 USN DWORDLONG DWORD64 ULONGLONG ULONG64 PTR UPTR PINT8 PINT16 PINT32 INT_PTR LONG_PTR POINTER_64 POINTER_SIGNED SSIZE_T WPARAM PBOOL PBOOLEAN PBYTE PCHAR PCSTR PCTSTR PCWSTR PDWORD PDWORDLONG PDWORD_PTR PDWORD32 PDWORD64 PFLOAT PHALF_PTR DWORD_PTR HACCEL HANDLE HBITMAP HBRUSH HCOLORSPACE HCONV HCONVLIST \`
- \`Could not commit memory for DllImport.\`
- **Packing/compression clue:** at least one section has entropy above 7.2 bits/byte. This is only a heuristic, not proof of packing.

## Interpretation and limits

- PE headers, import tables, section entropy and strings are static indicators; no executable was launched.
- A missing memory API import does not rule out memory access: calls can be dynamically resolved, wrapped, delegated to a driver, or hidden in another module.
- High section entropy can indicate compression, encryption or simply dense binary data; it is not conclusive evidence of packing.
- Static string matches are leads, not confirmed offsets. Any candidate offset must be validated against the game and cross-checked with GH2.
- This report publishes concise findings, not the complete decompiled source.
