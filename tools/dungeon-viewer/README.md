# Dungeon viewer

A local 3D map built from an installed DDO client. Open `index.html` in a browser; no server is needed.

`data/` holds geometry and textures from the game. It is ignored by git: do not commit, deploy or share it.

Create the map data (needs the .NET 10 SDK and the game installed):

    cd exporter
    dotnet run -- --find "pit"
    dotnet run -- "The Pit"

`--find` lists quests whose name contains the text. The second form exports one quest and adds it to the page's
dungeon menu. Add a game folder as a second argument if it is not in the default location. The first run reads every
dungeon block to index arrival points; later runs reuse that index until the game updates.

Routes use floors, walls and ladders from the client. Where two areas only share an opening, the route is drawn in
orange because the client does not say whether a ladder, door or jump is there. Locked doors are not known.

Creature markers show the first patrol point a creature is linked to, not its exact spawn point. The client
does not appear to store positions for spawned creatures, chests, levers or shrines.

## Replay a run

Runs saved by Unbalanced 0.19 or later include where you moved and where monsters died. Choose **Open saved run** and
pick a ZIP from `%LOCALAPPDATA%\DdoMeter\Completions`, or drop it on the page. Turn on Auto Save completions in the
plugin first. The file is read in the browser and is not sent anywhere. Export the dungeon first if it is not in the menu.
Switch between **Orbit**, **FPV** and **Free** while it plays, or press V. FPV shows where the character faced, not the game camera.
Outdoor quests span several blocks, and only the exported block is shown.
