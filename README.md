# PoETool

An overlay for Path of Exile 2. It shows how rare your mods are, price checks items, puts prices on ritual and
expedition rewards, and keeps your loot filter up to date with the market.

Free, Windows only, English game client. It's in beta, so expect a few rough edges.

## Install

Download [PoETool.zip](https://github.com/KenSnyderCode/PoETool/releases/latest/download/PoETool.zip), extract it anywhere
and run "Run me - PoETool".

Windows will probably warn you about it, since it's new and I haven't paid for a signing certificate. Click "More info",
then "Run anyway". All the code is here if you want to look first, or build it yourself.

To get rid of it, uninstall it like any other app.

## What it does

### Hold Alt: how rare is this mod?

Hold Alt over an item and each mod shows the chance of rolling that tier or better. Works on weapons, armour, jewellery,
belts, jewels, flasks and charms. The weights are community estimates from poe2db and Craft of Exile, not official numbers.
A `*` means I had to borrow the weight from another item type.

### Ctrl+D: price check

Pick the mods you care about, change the numbers if you want, hit Search. Currency and uniques show their poe.ninja price
right away. You can also turn on one-click travel to the seller's hideout in the settings.
Totals let you search for what matters instead of one exact mod: all resistances, all attributes, added damage to attacks or
damage as extra, whatever type it is. "Buyout price" limits what sellers ask, in any of the trade site's currencies.

Drag the panel by the item's name to move it. Click its pin to keep it open, so you can check another item and compare them.
Hover an underlined word to see what it means.

### Alt+M: currency prices

What every currency is worth and how it moved over the last 7 days. There's also a button for it next to the currency exchange.
Use the search box to add or remove things. Pin it to keep it open while you play.

### Ctrl+B: open it in Craft of Exile

Sends the item under your mouse to the Craft of Exile emulator in your browser.

### Ritual and expedition prices

Prices show up on the ritual rewards and in the runeshape book. There's a slider for what counts as worth highlighting.
If you see an orange question mark, hover the item: some omens look the same when you can't afford them, and one might be
worth 7 div while the other is worth nothing. It also keeps a list of what you deferred.

### Loot filters

"Get live filters" adds seven filters, from Soft to Uber Plus Strict. They're NeverSink's filters, but drops move up and down
with current prices. Your own filters don't get touched. When prices change, type `/reloaditemfilter` in chat or relog to load
the new prices.

"Configure filter" in the settings lets you give each tier of drops your own sound. Bases that could be a Mageblood or a
Headhunter can look and sound like the best drops.

### Stash search

Click the search box in your stash or a shop and you get a list of common searches to click instead of writing regex.
The waystone tab gets buttons for rarity, pack size, corrupted and so on.

### Experimental: timeless jewels

Turn on "Experimental features" in the settings, then press Alt+J, or price check a timeless jewel and click "What it changes
on your tree". Pick your jewel socket to see what each notable turns into, or pick what you want and get the best numbers for
that socket. It's worked out on your PC; the trade site is only asked when you click to search it. It may still have mistakes,
so check it in the game before you spend a lot.

You can change the hotkeys and turn most of this off in the settings (double-click the tray icon).

## Privacy

PoETool doesn't collect anything about you. It downloads a price file from GitHub about once a day, and GitHub shows me how many
times that file was downloaded, not by whom. That's how I know roughly how many people use it.

## Who made this

Me, with a lot of help from AI. I have a QA background and this is a hobby project. If something's broken or you want a
feature, [open an issue](https://github.com/KenSnyderCode/PoETool/issues).

If you want to build it or see how it works, read [DEVELOPMENT.md](DEVELOPMENT.md).

## Thanks

- [u/frontlineninja](https://www.reddit.com/user/frontlineninja/) for the ritual and expedition price ideas
- [u/SaleDue15](https://www.reddit.com/user/SaleDue15/) for the idea of a movable price check
- [NeverSink](https://github.com/NeverSinkDev/NeverSink-Filter-for-PoE2) for the loot filters
- [poe2db](https://poe2db.tw) and [Craft of Exile](https://www.craftofexile.com) for the mod weights
- [poe.ninja](https://poe.ninja) for the prices
- [Exiled Exchange 2](https://github.com/Kvan7/Exiled-Exchange-2) for the price check data
- [Path of Building](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) for the passive tree and how timeless jewels work
- [RePoE](https://github.com/repoe-fork/repoe-fork) for the keyword explanations

NeverSink's filters and the data from Exiled Exchange 2 and Path of Building are MIT licensed; the licences are in `data`. The fonts are Mate and Mate SC (SIL Open Font License).

This product isn't affiliated with or endorsed by Grinding Gear Games in any way.
