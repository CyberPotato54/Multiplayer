# Exchange between colonies

## Drop pods

Goods that land by drop pod are allowed for the colony that owns the map: goods bought from an orbital trader, the
contents of a colony's own transport pods, and pods a friend lands on your map with "land in existing map". The
friend who sent them cannot use them on your map. Drops that the game forbids, such as cargo pods, stay forbidden
until you allow them. Pods that land on a map no colony owns, such as a quest site, leave their goods forbidden for
everyone, as before. A caravan camp belongs to the colony whose caravan made it.

### A note with a gift

When you launch pods onto a friend's map, a small window asks "Add a note to the gift?" with a text box (120 characters
at most), "Send with note", "Send without note" and "Cancel". Cancel keeps the pods on the pad. On arrival the friend's colony
gets a letter "A gift from <your colony>" with the contents and your note. The window does not open for your own map, for a
map no colony owns or for a colony that is hostile to you, and then no letter is made. The note is cleaned the same way on
every PC: line breaks become spaces, angle brackets and the tag markup of the game become look-alike characters, and the
note is cut to 120 characters. If the pods cannot land where you aimed them and take the game's default landing, the note
and the letter are dropped.

Since v0.1.2 the launch of pods and shuttles is checked on every PC. A player can launch only the pods of their own
colony, and a pod or shuttle with no faction (a quest or permit shuttle) only when their colony is on its map. A modified
client that sends another colony's pods, or a note with another colony's name, is refused or has the name replaced by its
own. Going back to 0.1.1: land your pods first. Pods in flight that carry a note use the game's default landing there.

## Quests between colonies

In the Quests tab, an open offer that your colony owns has a button under Accept: "Give to another colony". It opens a window
that lists the other colonies, each with a Give button or the reason it cannot be given. The colony you pick gets the offer
with the time it has left, and you cannot take it back. You may give a quest once, and a colony can have at most 3
handed-over offers waiting.

The game moves only offers whose parts it can move safely. Rewards that arrive by pod, timers that have not started, notes and
letters, a site that is not on the map yet and pawns that wait in the world can move. Offers with a raid, an infestation or
any other threat, a shuttle or transport ship, a colonist of yours, a royal title or throne, a quest that makes other
quests, an Anomaly part, or no reward that can move are refused, with the first part named in the reason. Accepted quests,
public quests and quests of another colony are refused too. Most offers that ask something of your own colony stay with you.

A site that is already placed stays near the colony that held the offer, and its threat was sized for that colony, so it may
be far from the colony that gets it. The window says so. The recipient accepts the offer the normal way; the other colonies
cannot.

## My pawns

When two or more players share a colony, each colonist gets a "Mine" button. A claimed colonist shows who claimed them, and
for the other players the right-click menu answers "Claimed by <name>. Take it over first.", the draft button and its hotkey
are greyed with the same reason, and a call from a mod button that sends an order is stopped with a message. The button of a
claimed colonist becomes "Take over" and asks "Take over <pawn> from <name>?" before it takes the claim; a chat line says
who claimed, released or took over. Claims never expire. A colony holds at most 60 claims, and the claim of a colonist who
dies or leaves the colony ends the next time that colony claims or takes over. The names are the players' log-in names. The claimant name is what the claiming client says: a colony mate or a modified client
can claim or take over in another player's name, so the claim list is etiquette, not a security boundary.

The claim is a courtesy between players of one colony, not a lock. The gate is interface only: it stops your own game from
sending the order, and nothing refuses an order that arrives. So a modified or altered client can still order a claimed
colonist, and so can a mod that gives orders through its own synced method. Designations, zones, bills, work priorities, area
restrictions and the orders the game gives to colonists by itself are not gated either. Any player of the colony can also
take a claim over with one click, and a claim does not follow a player who leaves under another name.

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
