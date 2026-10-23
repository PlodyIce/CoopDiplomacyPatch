# CoopDiplomacyPatch

Makes the war exhaustion of [Diplomacy](https://steamcommunity.com/sharedfiles/filedetails/?id=2881380744)
work in [Bannerlord Coop](https://steamcommunity.com/sharedfiles/filedetails/?id=3770450698):
the server keeps it, and every player sees the server's values.

An unofficial companion mod. It is not made, endorsed or supported by the
Bannerlord Coop team (Bannerlord Coop LLC) or by the Diplomacy team.

## Why

Without this patch, war exhaustion does not work in Coop:

- **On a dedicated server** it fails on every campaign tick. Diplomacy adds
  its war exhaustion gauge to the map screen from a campaign tick, and a
  server has no map screen. Servers therefore run with war exhaustion
  switched off.
- **In each player's game** Diplomacy goes on counting war exhaustion on its
  own, from what that game sees, which in Coop is not every battle. When it
  reaches 100 there, Diplomacy tries to force a peace, Coop refuses it in a
  player's game, and Diplomacy tries again the next day, and the next.

## What it does

On a dedicated server:

- War exhaustion runs, without the map gauge.
- A peace or a non-aggression pact that Diplomacy offers the human player in
  single player is offered to the ruler of a kingdom ruled by a player, in
  that player's game, who accepts or declines it there, within two minutes
  of its window opening. An offer to a ruler who is not online, who does not
  answer in time, or whose window has not opened after 15 minutes is
  declined. An offer that events have overtaken, such as a peace for a war
  that has ended, is withdrawn.
  A peace that war exhaustion forces is made at once and told to the players,
  as in single player, where the player can only accept it.
- Diplomacy's corruption neither sells a fief of a player's clan nor makes a
  player's clan buy one. Diplomacy's daily decisions for clans leave players'
  clans out altogether: it leaves the human player out of them, but in Coop a
  player's hero counts as human only while it leads a party.
- Civil wars run as in single player, and every player is told of each step
  that Diplomacy tells the human player: a rebellion breaking out, a
  rebellion crushed, a secession or an abdication that has won, an
  abdication faction disbanding under a new ruler. A new rebel faction is
  told to the players of its kingdom.
- The server sends the war exhaustion of every war to all players whenever
  it changes, and to a player who joins. The same goes for Diplomacy's
  non-aggression pacts, the expansionism of kingdoms, its cooldowns and its
  rebel factions.

In a player's game, during a Coop session:

- Diplomacy runs none of its own logic that changes the campaign: no war
  exhaustion, expansionism, civil wars or new rulers for a kingdom left
  without one. It forces no peace.
- Non-aggression pacts, expansionism, cooldowns and rebel factions are the
  server's. When kingdoms form a pact, the player reads it, as in single
  player; when one ends, Diplomacy says so. Rebel kingdoms are left out of
  the diplomacy screen, as in single player, and Diplomacy's faction screen
  shows the server's factions, read only.
- Diplomacy's buttons ask the server, which carries them out for the player
  as Diplomacy does in single player: Make Peace, Declare War, Break Alliance
  and Form Pact for a kingdom's ruler, Return Fief and Grant Fief, Donate
  Gold. The server checks Diplomacy's conditions against its own state and
  tells the player why when one is not met. A peace or a pact with a kingdom
  ruled by another player is offered to its ruler.
- The patch's windows wait while the player fights: in a battle or a siege,
  a hideout, a tournament or a duel. An offer, a forced peace or a step of a
  civil war opens once the fight is over, and not behind another window. An
  offer's window has a bar for the time left to answer; when it runs out, the
  window closes itself and the offer counts as declined.
- After a step of a civil war, the banners on the map are redrawn once the
  clans' new colours have arrived.
- Messengers cannot be sent: a messenger opens a conversation with a hero,
  which a player's game cannot hold with a hero the server runs.
- The map gauge, the kingdom screen and the war report show the server's
  values, including the rows of the war report.
- When a player opens the war report, the server sends the single events of
  that war: battles, raids, sieges, captured heroes, days of war. The rows
  then have their tooltips, as in single player.
- When war exhaustion ends a war of the player's kingdom, the player sees
  what it cost: gold and influence, war reparations, tribute, fiefs given
  back.

Outside a Coop session, in single player, Diplomacy runs unchanged.

## Requirements

| | Version tested |
|---|---|
| Mount & Blade II: Bannerlord | v1.4.8 |
| Bannerlord Coop | v0.1.6 |
| Diplomacy, with Harmony, ButterLib, UIExtenderEx and Mod Configuration Menu v5 | v1.5.4 |

The server and every player need the patch, in the same version: Coop
compares the mods of a joining player with the server's.

## Installing

**Players:** subscribe on the Steam Workshop and enable CoopDiplomacyPatch
in the launcher, after Diplomacy and before Coop. Keep war exhaustion on in
Diplomacy's options (Mod Options, Diplomacy); it is on by default, and the
map gauge only exists with it.

**Servers:** load the module like the other mods, after Diplomacy and before
Coop, and switch war exhaustion on in Diplomacy's settings,
`Configs\ModSettings\Global\Diplomacy\DiplomacySettings_v1.2.json`:
`"EnableWarExhaustion": true`.

[bannerlordcoop-server-manager](https://github.com/PlodyIce/bannerlordcoop-server-manager)
runs Coop servers with Workshop mods on Linux. It switches war exhaustion off
for Diplomacy, and on again when this patch is part of the set.

## Limits

- In the tooltips of the war report, the names of parties and kingdoms are in
  the server's language; the rest of each line is in the player's.
- A player cannot form, join or lead a rebel faction, nor recruit a lord for
  one: the faction screen only shows the server's factions. A player's clan
  takes part in a civil war only as a clan of its kingdom.
- Diplomacy does not ask a player who has taken a fief whether to keep it: the
  answer would change the fief's owner in the player's game, which Coop
  refuses.
- Tested with one player at a time. Several players at once, offers between
  kingdoms ruled by players, Return Fief, Grant Fief and a civil war against a
  kingdom ruled by a player have not been tested yet.

## Console

On a server's console, with the game's cheats on:

- `coopdiplomacy.offer_peace <kingdom id> <other kingdom id>` makes the first
  kingdom offer the second peace, as Diplomacy's AI does, to try out an offer
  to a kingdom ruled by a player.
- `coopdiplomacy.start_civil_war <kingdom id> <secession|abdication>` has the
  kingdom's strongest clan that may lead such a faction rise against it at
  once, with half of the other clans. Players' clans stay out of it.
- `coopdiplomacy.end_civil_war <rebel kingdom id> <won|lost>` ends that civil
  war as Diplomacy ends one once peace is made, with the given outcome.

The ids are the kingdoms' string ids, which `coop.debug.kingdom.list` shows; a
rebel kingdom's is given when the civil war starts.

## Logs

Both sides write to `Documents\Mount and Blade II Bannerlord\Configs\ModLogs\`:
`CoopDiplomacyPatch-client.log` in a player's game,
`CoopDiplomacyPatch-server.log` on a server, with the previous run kept as
`.previous.log`. A server also writes its lines to its console.

## How it works

The module has two parts. `CoopDiplomacyPatch.dll`, the submodule the game
loads, references neither Coop nor Diplomacy. Once both are loaded it loads
`CoopDiplomacyPatch.Coop.dll`, which is built against Coop's libraries and
sends its own messages through Coop's message broker and network. Diplomacy
is reached through reflection: the classes involved are internal, and its
library is named after the game version. Kingdoms are matched by their
string ids, since Diplomacy's own keys use ids that can differ between server
and players for kingdoms made during the campaign.

## Building

Needs the .NET SDK (8 or newer), the game, and the Steam Workshop items of
Coop and Harmony, whose libraries the build compiles against without copying
them.

1. Copy `local.props.example` to `local.props` and point it at your game and
   Workshop folders.
2. `dotnet build src/CoopDiplomacyPatch.Coop -c Release`

The module is assembled in `out\CoopDiplomacyPatch`. `workshop\upload.ps1`
uploads it with TaleWorlds' Workshop uploader.

## License

MIT, see [LICENSE](LICENSE). The patch contains no code of Coop or Diplomacy
and ships none of their files.

Diplomacy is made by the Diplomacy Team and licensed CC BY-NC-SA 4.0.
Bannerlord Coop is made by the Bannerlord Coop team.
