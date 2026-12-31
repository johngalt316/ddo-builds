# Dungeon viewer

3D maps built from an installed DDO client, shown by the website's **Dungeons** page.

- `public/viewer/` is the 3D view. `src/pages/Dungeons.tsx` shows it in a frame and passes it a map and a run.
- `src/utils/mapLibrary.ts` reads maps and saved runs from the visitor's `Unbalanced` folder, in the browser.
- `src/utils/uploadedRun.ts` turns a published leaderboard run into the same form.
- `exporter/` builds maps. The Unbalanced plugin runs it through [UnbalancedMaps](../unbalanced-maps/).

Detailed maps hold geometry and textures from the game. Do not commit, deploy or share them. `data/` is ignored by git.

The site uses simplified maps instead, and visitors can switch to their own detailed ones. `simplify.mjs` makes them:
fewer triangles, one plain colour per surface, and no textures, object names or story text. Developer entries are left
out. The Worker serves them from R2 under `maps/` (`worker/maps.ts`). They are derived from the game's shapes, so do not
commit them either.

A simplified map is a short JSON header followed by packed numbers, all gzipped. Most of a dungeon is copies of a few
shapes, so copies are stored side by side, where they compress to almost nothing. The viewer unpacks them (`facing` and
`planes` in `viewer.js`).

    node simplify.mjs <Maps folder> <output folder> --part 0/1
    node simplify.mjs <Maps folder> <output folder> --index levels.json

`levels.json` holds every heroic, epic and legendary level: `dotnet run -- --levels levels.json` in `exporter`.

Outdoor maps include the ground and the neighbouring blocks (`exporter/Ground.cs`). The game's ground textures are not
decoded, so the ground has plain earth and rock colours.

Explorer zones are left out unless asked for: `dotnet run -- --zones 0/1`. Each is mapped whole, without the land of
other quests beside it, which the game marks with an area name. The largest have no routes.

Parts of a quest reached by teleport are drawn to the east of the first part. They are found by name: `dread_raid_boss2`
belongs to `dread_raid`. Parts with unrelated names are missed, and so are all of them when one dungeon is built by name.
Build those with `dotnet run -- --sections 0/1`.

Chrome can remember the folder. Browsers without the File System Access API use a folder upload box, which reads the
files locally but has to be used on each visit.

## Build maps without the plugin

Needs the .NET 10 SDK and the game installed. Maps go to `Documents\Unbalanced\Maps`.

    cd exporter
    dotnet run -- --list
    dotnet run -- --find "pit"
    dotnet run -- "The Pit" [game folder] [maps folder]

## What the maps show

Routes use floors, walls and ladders from the client. Where two areas only share an opening, the route is drawn in
orange because the client does not say whether a ladder, door or jump is there. Locked doors are not known.

Creature markers show the first patrol point a creature is linked to, not its exact spawn point. The client
does not appear to store positions for spawned creatures, chests, levers or shrines.

Runs from Unbalanced 0.19 or later include where the player moved and where monsters died. Switch between **Orbit**,
**FPV** and **Free** while one plays, or press V. FPV shows where the character faced, not the game camera.
