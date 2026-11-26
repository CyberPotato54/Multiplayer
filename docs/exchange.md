# Exchange between colonies

## Drop pods

Goods that land by drop pod are allowed for the colony that owns the map: goods bought from an orbital trader, the
contents of a colony's own transport pods, and pods a friend lands on your map with "land in existing map". The
friend who sent them cannot use them on your map. Drops that the game forbids, such as cargo pods, stay forbidden
until you allow them. Pods that land on a map no colony owns, such as a quest site, leave their goods forbidden for
everyone, as before. A caravan camp belongs to the colony whose caravan made it.

## Stock view

The stock view shows what another colony has. It is read only and changes nothing in the game.

Open the chat window, then "Factions". In a multifaction game the window has a section "Exchange" with one "Stock"
button for each other colony. A player who has not joined a colony sees "Join a colony to see the stock of other
colonies." and no button. Hostile colonies have no button.

The window lists, for each settlement of that colony that has a map:

- The items on its trade beacons, grouped by kind, material and quality, with the count and the range of hit points.
  Beacons without power are listed too, and a line under the goods says how many have no power, for example "1 of 2
  trade beacons has no power." Minified items carry " (minified)". Forbidden items are not listed; they appear on one
  line, "kept (forbidden)", with the number of things.
- The stockpile counts of the colony, the things on the cells of its stockpiles and shelves that the game's own readout
  at the top of the screen counts.

The view works while the other colony's players are offline. It reads each colony's own map data. When the game cannot
read the beacons at that moment, the window keeps the previous list and shows "updating".

Each colony has its own window, and the button of a colony opens or closes that window. The map can still be moved while
a window is open. The window refreshes about once a second.

The window counts the stockpiles each time it refreshes, so the counts show while that colony's map is paused, after a
join point and after you join. The count can differ from the top bar of that colony's players by up to 204 ticks of its
map, because the game refreshes its own readout only that often.

The window closes at every join point, because the game reloads then. Open it again from the button. What makes a join
point depends on the kind of server:

- On a standalone server, a player joining makes no join point. Any save asks for one, and so does a player going to
  the world map in a multifaction async game. The server grants at most one request every two minutes, and a world map
  request only five minutes after the last join point.
- In a hosted game, a player joining makes one by default, and so does a desync. An autosave makes one only when the
  Autosave setting is on. Going to the world map makes none.

The view sends nothing to the server and changes no command, save or setting.
