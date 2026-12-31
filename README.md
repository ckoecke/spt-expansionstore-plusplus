# Expansion Store++

Mod for SPT 5.0.1. Adds a **Fence** tab to the built-in TarCoin shop, where you buy Fence reputation and bigger BTR trunks.

- Reputation works for your PMC and your Scav, up to a reputation of 15 (SPT's own limit).
- Three BTR trunk upgrades: 8x5, 8x8 and 8x10, whatever your Fence reputation is. You buy each once, and a bigger one includes the smaller ones. Active after your next raid or a game restart.
- A second tab, **Skills**, sells levels of Covert Movement, Strength, Endurance, Charisma and Mag Drills for your PMC, up to level 51.
- A third tab, **League**, sells the 14 rewards of the Season 1 league, which SPT has in its files but doesn't hand out, with one section per rank. Each can be bought once; items arrive by mail. What you own shows as received in the game's league screen; that needs the client part.
- A fourth tab, **Game Edition**, sells Left Behind, Prepare for Escape, Edge of Darkness and The Unheard Edition. You get what your current edition doesn't have yet, taken from SPT's own starting profiles: stash size, secure container, pockets, Cultist Circle, trader reputation, skills, raid experience, dogtags and clothing. The extra starting items arrive by mail. An edition includes the smaller ones, your progress stays, and the game asks to reconnect after the purchase.
- A secure container that is as big or bigger is kept. If the content might not fit into the new one, the new one arrives by mail.
- Doesn't change any SPT files. Remove both folders to remove the mod. Reputation, skills and game editions you bought stay, the BTR trunk goes back to its normal size.

## Install

Unzip `ExpansionStorePlusPlus-1.1.0.zip` into your SPT folder, then restart the server. You should have `SPT_Runtime/user/mods/ExpansionStorePlusPlus` (server) and `BepInEx/plugins/ExpansionStorePlusPlus` (client). The shop works without the client part.

## Prices

Edit `config.json` in the mod folder and restart the server. `offers`: `reputation` and `price` in TarCoins. `btrTrunks`: up to 3, smallest first, each with `columns` (1 to 10), `rows` (1 to 14) and `price`. Up to 5 cards in total. `skills`: `skill`, `levels` and `price`; leave the list empty to remove the Skills tab. `league`: `id` and `price` (`name` is only for reading); the cards of a rank follow the order of the list, a rank without rewards is left out, and an empty list removes the League tab. `editions`: `edition` (`LeftBehind`, `PrepareForEscape`, `EdgeOfDarkness` or `Unheard`) and `price`; an empty list removes the Game Edition tab.

## Build

`dotnet build -c Release -p:SptDir=<your SPT folder>` builds both parts and writes the ZIP to `dist`. Start the game once before, so BepInEx has created its interop files.

MIT licence.
