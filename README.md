# Comforts Unknown: Performance

Download the mod on Nexus Mods: <https://www.nexusmods.com/scavprototype/mods/925>

Comforts Unknown - Performance is an optimization mod created for Casualties: Unknown. It essentially makes the game do
the same work with less waste, so there is no visual compromise. This mod can effectively and consistently double your FPS
throughout your gameplay and up to a 3x to 3.5x FPS boost if set up correctly (with Pause far-away areas on).

For slower PCs, there are optional settings (off/unchanged by default) that can further increase performance at the cost
of possible visual compromise and changed game behavior; use them with your own discretion.

This mod is still in beta! Expect bugs, and feedback is much appreciated!

## Requirements

- Casualties: Unknown on Windows (version 1.0.1, 1.0.2 or 1.1.0)
- BepInEx 5, the x64 version (5.4.23.x): <https://github.com/BepInEx/BepInEx/releases>. BepInEx 6 won't work.
- Optional: Casualties: Together for co-op (checked with 5.5.0, 5.5.4, 5.5.5 and 5.5.6)

## Installation instructions

- Open the game folder: Steam library → right-click Casualties: Unknown → Manage → Browse local files.
- Install BepInEx (skip if you already have it): Download BepInEx (see requirements for the link) → Unzip everything into
  the game folder → You should see a BepInEx folder and a file called winhttp.dll.
- Start the game once and close it: Let BepInEx set up its folders.
- Install this mod: Unzip → Copy the ComfortsUnknown.Performance folder into BepInEx\plugins.
- Start the game: You should see "Comforts Unknown: Performance [current version]" in green on the main menu.

If the overlay or the hotkeys don't do anything, set `HideManagerGameObject = true` under `[Chainloader]` in
`BepInEx\config\BepInEx.cfg`.

## Updating instructions

Just replace the ComfortsUnknown.Performance folder with the new one. Settings are kept.

## Where are the options?

Settings → Video, at the bottom (each one is marked [Perf]). The F3 and F4 hotkeys are at the bottom of
Settings → Controls. Everything is also in `BepInEx\config\comfortsunknown.performance.cfg`.

## Languages

The options, the overlay and the F4 notice follow the game's language: when the game is in Simplified Chinese (简体中文),
so is the mod. The settings file and the log stay in English.

## Main features

Here are the fixes that are on by default:

- Skip far-away lights: The mod switches off light sources that can't reach the screen.
- Skip idle buildings: The game calls every building every frame, and about 90% of them are useless, so those calls are
  skipped.
- Skip idle updates (only works solo): The game runs things every frame even when they have nothing to do, like idle jump
  pads/geysers, flames, animations and bottles you can't see, or far-away creatures the game has already paused. This mod
  skips them until they have something to do again, so nothing you see or play changes (creatures near you are never
  touched).
- Skip idle blood checks: The game checks blood drops every frame even if nothing is bleeding (including your limbs and
  other creatures). This mod skips those checks while there are no drops.
- Pause idle blood effects: Pauses blood effects that can't start bleeding yet.
- Pause far-away sounds: The mod pauses sounds that are out of reach of the player (like drop capsules' hum, the wind holes
  in gravel lands and the crystals' sounds). They come back within a few hundredths of a second of where they would have
  been (about 0.2% of the time they were paused), which you can't hear in a loop of wind or hum.
- Less throwaway data: The game creates small bits of data that it throws away right after. And the game needs to clean
  them up every so often, which introduces stutter. This mod reuses that data to reduce stutter.
- Faster inventory slots: The game rebuilds every item's description in your inventory every frame, but you can only see
  the description of items your mouse hovers over. This mod only rebuilds the descriptions of items you might actually look
  at (This is especially impactful when a big backpack with a lot of items is open). It also keeps a bag's slots when
  something goes in or out, instead of making them all again (but not next to a mod that changes those slots, like QoL
  Unknown's item stacking).
- Faster crafting list: Every recipe checks your items every time you refresh the crafting list (when you open it, after
  crafting, type in the search bar), and the game makes all 86 boxes anew, even the ones you haven't scrolled to. While the
  list is open it also checks every recipe's name, number and icon to see what your mouse is over, several times a frame.
  This mod looks through your items once, only makes the boxes you can see, and avoids the unnecessary checks.
- Skip invisible HUD changes: The game keeps adjusting invisible HUDs (like notifications or the sleep meter) even though
  they are no longer visible. This mod skips them. It also removes the empty speech texts the game leaves behind on every
  layer.
- Faster item updates: Items on the ground and in the bags do a little work every frame. This mod removes the part that
  repeats the same thing over and over again.
- Faster line of sight (only for unchipped): When unchipped, the game redraws the darkness behind walls every frame. This
  mod only redraws when you move or something happens, while also doing it more efficiently.
- Faster block changes: Only updates the changed tiles when breaking or placing blocks.
- Faster gravity crystals (new in 0.1.3): Crystals that pull or push search everything around them every frame, even
  though they only ever push things that can move. This mod skips that search while nothing that can move is close enough.
- Faster light drawing (new in 0.1.3): The game draws the lights again for each group of layers on screen, even when two
  groups get exactly the same lights. This mod draws them once and lets both groups use them.
- Faster layer loading (new in 0.1.5): When creating a new layer, all tiles in the world are reloaded 2-3 times. Each
  block in the chunk is also reloaded. This mod skips the unnecessary work to reduce loading time by about a second.
- Faster terrain generation (new in 0.1.6): When creating a new layer, the game works out the terrain one cell at a time
  on one CPU core. This mod works it out on your other cores at the same time, which reduces loading time by up to 3
  seconds. The terrain comes out exactly the same.
- Skip idle animations (new in 0.1.9): The game animates every trap that stabs and every climbing rope every frame, even
  when the trap hasn't gone off and the rope has already unrolled. This mod skips those until they move.
- Prepare cursors while loading: The game prepares your cursor the first time that cursor shows up, which causes stutters.
  This mod loads the cursors while the layer loads to avoid those stutters.
- Clean up memory at quiet moments: The game cleans up its memory whenever it needs to. This mod does it in quiet moments
  (pause menu, after a layer loads, and on the main menu) to reduce stutter.
- Faster Casualties: Together: Casualties: Together does some of its work twice; this mod does it only once and more
  efficiently, though the impact is minimal. Only for Together 5.5.0 and 5.5.4.

Here are the "trade-off" fixes that can further boost performance at the cost of possible changes to how the game looks or
works (Pause far-away areas is generally recommended to enable Careful or even Aggressive, as most drawbacks aren't really
noticeable in normal gameplay. It will switch itself off while Casualties: Together is active):

- Pause far-away areas (Off, Careful, or Aggressive): Ignore off-screen items and buildings until you are near them.
  Careful: Keeps a buffer zone around your screen so everything starts working before you see them. Aggressive: Only keeps
  the area around your screen running. (Things that can still reach you off-screen, like turrets and sound cannons, and
  machines that work off-screen, like pumps and recharging stations, still work).
- Line of sight redraw (every frame, or every 2, 3, or 4 frames; every frame by default, only for unchipped): As mentioned
  in Faster line of sight, the mod only redraws the darkness behind walls when you are moving, or something happens. Line
  of sight redraw redraws that darkness less often while you move. This can cause the dark edges to lag a little (more
  noticeable in low FPS or when you move fast).
- Blood stain limit (unlimited, 200, 100, 50, or 25; unlimited by default): Blood stains disappear after 2 minutes in the
  original game. This mod makes the oldest ones disappear early once there are too many stains (only helps when a lot of
  blood stains are present).
- Load sounds while loading: The game loads a sound the first time it gets played, causing stutters. This mod loads all
  sounds when a level loads. But it will make the first level's loading about 2 seconds slower and take up more memory
  (about 155 MB).
- Physics precision (Original, Medium, or Low): How precisely the game handles physics. Expect ragdolls, limbs, and items
  to look weird and jitter (Not recommended since the gain is small and impacts gameplay, unless your computer is really
  struggling). If another mod sets the physics too (like Performance Unknown), this one leaves it to that mod.
- Co-op movement at Casualties: Together's rate: Casualties: Together (5.5.0 and 5.5.4) sends your movement every single
  frame. This mod decreases this rate for less network traffic and less work for the host. May cause the host to see you
  move slightly less smoothly (Works best when every player turns it on, the host too).

Some overlays and tools:

- FPS counter: Show FPS, simple as that!
- Performance Overlay (F3): A detailed, customizable stats screen, kind of like Minecraft's F3. Shows your FPS, graphs of
  recent frames, how often the game cleans up memory, and which options are on.
- Toggle the performance fixes (F4): Turns all fixes and trade-offs on/off. The switch isn't saved, so your settings will be
  restored after a restart.
- Show the mod on the main menu: Shows "Comforts Unknown: Performance [current version]" on the main menu, so you know
  it's running.

## Numbers

Measured on one PC while carrying about 130 items, in two crowded places of each layer (FPS):

| Layer | Normal game | This mod | With Pause far-away areas on (Aggressive) |
| --- | --- | --- | --- |
| 1 | 90 | 319 | 353 |
| 2 | 108 | 376 | 412 |
| 3 | 102 | 307 | 347 |
| 4 | 120 | 376 | 423 |
| 5 | 81 | 207 | 237 |
| 6 | 107 | 301 | 338 |
| 7 | 83 | 198 | 225 |
| 8 | 68 | 237 | 264 |
| 9 | 135 | 348 | 426 |
| 10 | 160 | 453 | 487 |
| 11 | 123 | 426 | 455 |
| 12 | 162 | 377 | 389 |

With almost nothing in your bags the normal game is faster, so the difference is smaller then.

Memory clean-ups (small stutters): from 12-24 a minute to 0-3.

Loading a layer:

- Faster layer loading off and on: layer 2 4.2 → 3.0 s, layer 5 4.3 → 3.7 s, layer 8 6.4 → 6.0 s
- Faster terrain generation off and on (a CPU with 16 threads): layer 1 6.2 → 3.2 s, layer 4 6.4 → 3.9 s, layer 7
  7.2 → 5.1 s, layer 8 6.4 → 5.7 s

Your numbers will be different, so open the overlay (F3) and press F4 to see the difference on your own PC.

## Other performance mods

You can use this mod together with other performance mods. It mostly fixes different parts of the game, so it adds on
top of what they do:

- If another mod runs its own code in the items' or buildings' updates, Skip idle buildings and Skip idle updates leave
  those alone, so that mod keeps working (CPU Optimization only needs to see each one once, so it gets that first).
- If another mod sets the physics (like Performance Unknown), Physics precision leaves it to that mod.
- If another mod skips the line of sight now and then (Performance Unknown does every other frame), Faster line of sight
  notices, so the dark edges stay right.
- If another mod already does some of the game's work its own way, the fix for that work leaves it to that mod, so
  nothing is done twice and that mod's version is the one you see.
- If another mod changes one of the game's very short functions, this mod makes sure that change also works in the parts
  it changes itself, and the other way around. The game's runtime would skip it there (the log says which functions).

Tested in the game next to CPU Optimization, Performance Unknown, Performant Rendering, GlassM and Better Line of Sight
(one at a time). With CPU Optimization on, adding this mod took the first layer from 234 to 338 FPS and the third from
366 to 430 FPS (one PC).

If you use CPU Optimization or Performance Unknown, set `HideManagerGameObject = true` under `[Chainloader]` in
`BepInEx\config\BepInEx.cfg`. Otherwise the game deletes BepInEx's own object right after it starts: CPU Optimization
then never puts far-away things to sleep, and Performance Unknown (with ScavSetLib) takes its own changes back out, so
its options aren't in the Video tab and only its physics setting stays.

## Co-op (Casualties: Together)

Works with it. Skip idle updates and Pause far-away areas switch themselves off while Together is active (Together
does its own version of those), and so do Faster gravity crystals and a part of Faster item updates (they haven't been
tested with Together yet). Skip far-away lights and Pause far-away sounds look up where each crystal is every time, since
in co-op the host can move crystals.
Together has its own versions of a few of this mod's fixes (the liquids on screen, a container's fill level, the scrap
eater's text), and CUCoreLib, which comes with Together, draws all the liquids itself: those parts are left to them.
If a later Together version is laid out differently from the ones checked, this mod treats every run as a co-op session
until it's checked, and says so in the log.

## Uninstalling

Delete the ComfortsUnknown.Performance folder from BepInEx\plugins (and `BepInEx\config\comfortsunknown.performance.cfg`
if you want your settings gone too). Nothing is stored in your saves.
