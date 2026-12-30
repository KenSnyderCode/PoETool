# PoETool

A small helper for Path of Exile 2 on Windows: it shows how rare each modifier on an item is, checks
what an item sells for, and gives you loot filters that follow market prices.

## Get it

1. Download **[PoETool.zip](https://github.com/KenSnyderCode/PoETool/releases/latest/download/PoETool.zip)**
2. Extract it wherever you want
3. Double-click **Run me - PoETool** and click **Get started**

Windows may say it does not know the program, because it is new and not signed. Click **More info**, then
**Run anyway**. To remove it, use Windows' list of installed apps.

## What it does

Hold Alt over an item in Path of Exile 2 and see how rare each modifier roll is, next to the
game's own tier labels. English client.

Works on all weapons, armour, shields, foci, quivers, jewellery, belts, jewels, flasks and charms.
Not on waystones, tablets, relics and Time-Lost jewels, because nobody publishes weights for them.
Uniques show nothing: their modifiers are not rolled.

The number is the chance that a random prefix (or suffix) on that item, at its item level, is that
modifier at that tier **or better**. All PoE2 weights are community estimates. They come from poe2db,
or from Craft of Exile where poe2db has none. `*` in front means neither knows this modifier on this
item, so the weight is borrowed from another kind of item. `n/a` means no weight is known.

Moving dots mean a line is still being read; `?` means every approach failed on it. The numbers stay
until you release Alt.

**Ctrl+B** over an item opens it in Craft of Exile's emulator, in your browser. It works with Alt held
too, and only while the game is in front. Change the keys in the window that opens at the start; later,
double-click the tray icon or start PoETool again to get it back.

**Ctrl+D** over an item checks its price, in a window over the game. Pick the modifiers that matter, click a number at the
right to type another (`150`, `150-170` for a range, `<170` for at most, nothing for any), and click Search
to see what others ask for similar items on the official trade site. For an unidentified unique, pick which one it could
be from the pictures. Point at an offer to see the whole item beside the list, with its tiers; "Go to seller"
opens that seller's offer on the trade site, where "Travel to Hideout" is one click away. With "One-click Go to hideout"
on in the settings (off at first) the button takes you there directly, see below. A fractured modifier
has a switch for whether it must be fractured on the others too, and unrevealed desecrated modifiers can be searched by how many there are. Tablets are compared by their uses left and modifiers, waystones by tier; tick a waystone's bonuses to
search for those as well. Keys to the trials go by area level. Currency and other stackable things show their poe.ninja price at once,
and uniques and tablets show it above the search, with how much it went up or down this week. It searches the trade site only when
you click, keeps to the trade site's limits, and buys nothing. Like other price checkers it uses the addresses behind the
trade site, which GGG does not officially offer to tools; turn the hotkey off if you would rather not.

**One-click "Go to hideout".** Travelling takes your login on the trade site, so for this PoETool has a browser window
of its own (Microsoft Edge WebView2, part of Windows 11). You sign in once, on Path of Exile's own page. The browser
keeps the login in `%LOCALAPPDATA%\PoETool\browser` on your PC. PoETool does not read it, copy it or send it anywhere.
"Sign out" in the settings deletes that folder, and so does uninstalling. For each click it opens the seller's offer
in that window, out of sight, and presses the site's own "Travel to Hideout" button once. When that does not work,
because the item is sold or you are signed out, it shows you the page. GGG does not officially offer this to tools, and it happens with
your account, so use it at your own risk; without it, "Go to seller" leaves the last click to you.

**Search in the stash and in shops.** Click in the game's own search box, at your stash, a vendor or another player's shop, and a list opens beside it with what people often look
for: movement speed, life, resistances, rarity of items found and more, item level, corrupted or not, and waystones. A
click turns one on, and items have to match everything that is on. Click a number to type another, or turn the mouse wheel on
it. The list fills in the search box with regular expressions; clearing that box turns them off, and a click elsewhere closes the list.
The stash tab for waystones also has five buttons under it, for item rarity, pack size, monster rarity, effectiveness
and modifiers. A waystone's text does not say how many modifiers it has, so that one goes by its revives, one less for
each modifier. From six on there are none left, so 6 also finds waystones with more, and 7 or 8 finds the corrupted ones
with six or more: the game's search has no way to tell those apart. All of it can be turned off in the settings.

**Prices at a ritual.** Open the favours of a ritual and every item with a known market price shows it, with a bright frame
around the ones from the price you set with the slider under the window. It knows the items by their pictures and uses the
daily price list, so nothing is sent to the game or asked from the trade site. Prices are for one item, also on a stack, and
an amber frame with a question mark means it can also be a cheaper item: many omens are the same picture in another colour, and
the game shows what you can't afford in grey. Hover it to see its name; the price is the most it can be. Rare items show nothing.

**What you deferred.** Beside the ritual is a list of the favours you put off for later, with their prices; the ones that are back
in this ritual are gold. Items with the game's sign for deferred ones get on it by themselves. When something worth a price leaves
the window, it asks whether you deferred it: click it to keep it on the list. Click any other to take it off. The list is only in
`deferred.json` next to the program.

**Prices on runeshape combinations.** The rewards in an expedition's book of runeshape combinations get the same: the price
of the whole reward is written on its line, after the runes, or on a scrap of paper beside it. It gets bolder with its worth: dark from 10 exalted,
purple from a quarter of a divine, gold from a whole one. A `+` means it is worth at least that, as when the game does not
say which level a gem has. "No price" means nobody publishes one, as for skills. The prices go away while you scroll and come
back when the list holds still.

**Live loot filters.** "Get live filters" in the window adds seven filters to the game's folder, `PoETool 0 Soft`
to `PoETool 6 Uber Plus Strict`. They are NeverSink's standard filters (the ones FilterBlade starts from) with drops
moved between their own tiers by market prices; colours and sounds stay. Nobody's own filters are read, changed
or deleted, and a file with one of these names that PoETool did not make is left alone. Select one in the game's
options. The game keeps the filter in memory, so the files can change at any time while playing; it reads them again
when going through character select, or with `/reloaditemfilter` in chat (tried in the game on 2026-12-27).
The game drops a filter completely over one bad line, so every filter is checked before it is written.

- The standard filters come with the program (`data/filters`, MIT licence). Once a day it checks NeverSink's GitHub
  for a newer release and gets that
- The best sound and colours start higher in stricter filters: at 0.1 divine in Soft, then 0.2, 0.3, 0.5, 0.75, and 1 in Uber
  Strict and Uber Plus Strict. The next two looks follow. A Divine Orb always gets the best
- An Exalted Orb always shows, in the lowest tier. Things worth less go to the filter's cheap tier, which the
  strict versions hide and the soft ones show
- What a new league drops looks and sounds like any other currency of the same worth, instead of NeverSink's blue
- A stack counts for what all of it is worth, so ten cheap things can get the sound of one dear one, and show where one
  of them is hidden
- A unique's base can hide several uniques. If all are valuable it gets the top tiers; if only some are (Heavy
  Belt can be Headhunter), it gets FilterBlade's calmer "might be good" sound and blue star
- "Hide uniques worth less than" (off at first) is for people who don't want to list cheap uniques one by one. A base
  stays when any unique it can be is worth the amount. Uniques with special features, such as a corrupted
  enchantment or extra sockets, still show, because their price can be very different. Stackable things are not affected
- Lineage gems worth an exalted or less are hidden in Very Strict and up, where cheap currency is hidden too
- Items with few trades stay where NeverSink put them. Uncut gems and waystones are not touched
- Normal bases that are worth a lot are highlighted, by item level. Nobody publishes their prices, so this is a list,
  `data/bases.json`, kept by hand; the daily price update sends it to everyone. It started as NeverSink's own list of
  2026-12-17, which his standard filters no longer have
- Prices are poe.ninja's. A GitHub Action in KenSnyderCode/PoETool runs `tools/build_prices.py` once a day and every
  copy of PoETool fetches the result; `data/prices.json` is what it starts with

It takes one picture of the screen per Alt press and does all its attempts on that picture. To see whether the stash, a shop, a ritual or the book of
runeshapes is open it looks at a few small parts of the screen a few times a second. It sends the game only two things: its own copy
keys, Ctrl+C, once per press of the hotkey (and once more with Alt if the text came without the modifiers' details), which
puts the item's text on the clipboard and in the link to Craft of Exile; and, for a click on a search for the stash, the
keys that fill in the search box (Ctrl+F, Ctrl+A, Ctrl+V, Enter). It does not read the game's memory.

**Updates.** Once a day, and when you click **Check for updates**, it looks on GitHub for a newer version. When there is one, the window and the tray menu have an
**Update** button. Nothing is downloaded until you click it, and you can stay on the version you have. The download
is checked against the release's checksum, then takes the place of the old version and keeps your settings.

## For developers

Needs the .NET 10 SDK in `%LOCALAPPDATA%\Microsoft\dotnet`. The program is one file. Started from anywhere, it copies
itself to `%LOCALAPPDATA%\PoETool`, adds a Start menu entry and an entry in Windows' installed apps, and starts.
Starting a newer one replaces it. Make the zip with `tools\make_zip.cmd`. Set `POETOOL_TEST` to a word to try an
installation beside the real one.

- Build and run: `run.cmd` (closes a running copy first)
- Tray icon: double-click for settings, right-click to quit or open the debug folder. With "Keep screenshots"
  ticked, that folder holds full game screenshots of the last 20 reads
- Names for the price check after a patch: `python tools/build_trade.py`. Tests without the game or the trade site,
  see `PriceTest.cs`: `--trade`, `--spot`, `--panel`, `--live`, `--limits`, `--travel`, `--stash`, `--ritual`, `--runes`, `--hotkey`
- Pictures for the prices at a ritual, after a new league: `python tools/build_pictures.py folder` (needs Pillow)
- Refresh weights after a patch: `python tools/build_weights.py`, then `run.cmd`
- Test on a picture: `PoETool.exe --image in.png out.png`
- Check a folder of pictures: `PoETool.exe --image folder out`
- Refresh prices by hand: `python tools/build_prices.py`
- Make a filter and list what moved: `PoETool.exe --filter in.filter out.filter [10]`, then check it with
  `python tests/check_filter.py in.filter out.filter [10]` (the number hides uniques worth less than that)
- Picture of the settings window: `PoETool.exe --window out.png`; of the introduction: `--intro out.png first`
- See when the game picks up a changed filter: `python tests/swap_test.py`
- See the dots animation as pictures: `PoETool.exe --frames in.png folder`
- See the Craft of Exile link for a copied item: `PoETool.exe --craft item.txt link.txt`
- See what the update check finds, without installing it: `PoETool.exe --update out.txt`. A copy built with `run.cmd`
  never offers updates
- New version: raise `<Version>` in `PoETool.csproj`, run `tools\make_zip.cmd`, and publish `bin\PoETool.zip` as a GitHub
  release with the tag `v` and that number. That is what offers it to everyone
- Check copied item texts: `PoETool.exe --items folder report.txt`
- Check every tier is recognised: `PoETool.exe --selftest report.txt`

Code: `Program.cs` Alt loop and tray, `Tooltip.cs` finds the item and its rows, `ItemKind.cs`
which weights an item uses, `ScreenText.cs` text
recognition and clean-up, `Weights.cs` matching and chances, `Overlay.cs` drawing,
`Hotkey.cs` and `CraftOfExile.cs` the Craft of Exile hotkey,
`LootFilter.cs` sorts the filter by price, `FilterUpdater.cs` keeps it up to date,
`Settings.cs` and `SettingsWindow.cs` the options, `IntroWindow.cs` the introduction, `Installation.cs` setting itself up,
`Updater.cs` newer versions,
the price check: `PriceCheck.cs` from hotkey to window, `TradeItem.cs` and `TradeData.cs` read the copied item,
`FilterMaker.cs` and `TradeFilters.cs` what to search for, `TooltipSpot.cs` finds the lines on the screen,
`TradeSite.cs` searches, `PriceView.cs` draws, `OfferCard.cs` shows a whole offer, `GoodsView.cs` has the prices of currency, `PanelView.cs` what both
look like, `PricePanel.cs` is the window, `TradeBrowser.cs` travels to hideouts,
the stash search: `StashSearch.cs` makes the regular expressions, `StashSpot.cs` sees whether the stash is open and on which tab, `StashViews.cs` draws the
buttons and the list, `StashHelper.cs` shows them and fills in the search box,
`DarkWindow.cs` the look of both windows, `Startup.cs` starting with Windows.

## Thanks

- Modifier weights: [poe2db](https://poe2db.tw) and [Craft of Exile](https://www.craftofexile.com)
- Loot filters: [NeverSink](https://github.com/NeverSinkDev/NeverSink-Filter-for-PoE2), MIT licence in `data/filters`
- Prices: [poe.ninja](https://poe.ninja), in Exalted Orbs, in `data/prices.json`
- Names and rules of the price check: [Exiled Exchange 2](https://github.com/Kvan7/Exiled-Exchange-2), MIT licence in `data/trade-LICENSE.txt`
- Font: Mate SC, SIL Open Font License in `assets`

PoETool is free and not for sale. This product isn't affiliated with or endorsed by Grinding Gear Games in any way.
