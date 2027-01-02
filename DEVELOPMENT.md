# Development notes

Needs the .NET 10 SDK in `%LOCALAPPDATA%\Microsoft\dotnet`. The program is one file. Started from anywhere, it copies
itself to `%LOCALAPPDATA%\PoETool`, adds a Start menu entry and an entry in Windows' installed apps, and starts.
Starting a newer one replaces it. Make the zip with `tools\make_zip.cmd`. Set `POETOOL_TEST` to a word to try an
installation beside the real one.

- Build and run: `run.cmd` (closes a running copy first)
- Tray icon: double-click for settings, right-click to quit or open the debug folder. With "Keep screenshots"
  ticked, that folder holds full game screenshots of the last 20 reads
- Names for the price check after a patch: `python tools/build_trade.py`. Tests without the game or the trade site,
  see `PriceTest.cs`: `--trade`, `--sums`, `--spot`, `--panel`, `--live`, `--price`, `--limits`, `--travel`, `--stash`, `--ritual`, `--runes`, `--market`, `--timeless`, `--sounds`, `--scale`, `--hotkey`
- The passive tree for timeless jewels after a patch: `python tools/build_timeless.py 1_0`, with the newest version of Path of
  Building's tree, then `--timeless` to compare with its tables
- Explanations of underlined words after a patch: `python tools/build_keywords.py`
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
- New version: raise `<Version>` in `PoETool.csproj`, add a few short lines to `CHANGELOG.md` (the settings window shows them), run `tools\make_zip.cmd`, and publish `bin\PoETool.zip` as a GitHub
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
timeless jewels: `Timeless.cs` works out what they do, `TimelessView.cs` shows it, `JewelSearch.cs` looks for the best ones on the trade site;
they are behind the switch in `Experimental`, which is grey when `Any` is false,
the stash search: `StashSearch.cs` makes the regular expressions, `StashSpot.cs` sees whether the stash is open and on which tab, `StashViews.cs` draws the
buttons and the list, `StashHelper.cs` shows them and fills in the search box,
`DarkWindow.cs` the look of both windows, `Startup.cs` starting with Windows.

## How the filters are sorted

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
- "Hide uniques & lineage under" (off at first) is for people who don't want to list cheap things one by one. A base
  stays when any unique it can be is worth the amount. Uniques with special features, such as a corrupted
  enchantment or extra sockets, still show, because their price can be very different. Stackable things are not affected
- Lineage gems worth an exalted or less are hidden in Very Strict and up, where cheap currency is hidden too.
  With the setting above on, every filter hides those worth less than that
- Items with few trades stay where NeverSink put them. Uncut gems and waystones are not touched
- Normal bases that are worth a lot are highlighted, by item level. Nobody publishes their prices, so this is a list,
  `data/bases.json`, kept by hand; the daily price update sends it to everyone. It started as NeverSink's own list of
  2026-12-17, which his standard filters no longer have
- Prices are poe.ninja's. A GitHub Action in KenSnyderCode/PoETool runs `tools/build_prices.py` once a day and every
  copy of PoETool fetches the result; `data/prices.json` is what it starts with

A file with one of the filters' names that PoETool did not make is left alone. The game drops a filter completely over one
bad line, so every filter is checked before it is written.

## Searches the trade site finds too complex

Without a login the site refuses searches with too many conditions, and on 2026-12-29 that limit got much lower. A refused
search is sent again without the ones the offers answer themselves (mirrored, sanctified, corrupted, rarity and so on), at
most twice for a click, and those are checked on the offers instead. The size that worked is kept for an hour.

Who turns it on can use their login for those instead (off at first, offered when a search is refused). The search is then
sent from a page of the site in PoETool's own browser window, which has the login; PoETool only gets the answer. Small
searches still go without it. `--travel` tests this on pages of our own.

## Searching waystones by modifiers

A waystone's text does not say how many modifiers it has, so the search goes by its revives, one less for each modifier. From
six on there are none left, so 6 also finds waystones with more, and 7 or 8 finds the corrupted ones with six or more.

## Updates

Once a day, and on "Check for updates", it looks on GitHub for a newer release. Nothing is downloaded until the player clicks
Update. The download is checked against the release's checksum.
