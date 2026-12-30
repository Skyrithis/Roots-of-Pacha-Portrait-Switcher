# Portrait Switcher for Roots of Pacha

A BepInEx 5 plugin that switches NPC dialogue portraits between style folders with a hotkey, right in the game.
No game files are edited or replaced.

The code was written with the help of the AI assistant Claude (by Anthropic) and tested in the game by the author.

## Usage

1. Put `PortraitSwitcher.dll` into `Roots of Pacha\BepInEx\plugins\`.
2. Start the game once. The mod creates `BepInEx\PortraitSwitcher\Original` and `BepInEx\PortraitSwitcher\Styles`.
3. Add a folder per style inside `Styles` and put PNG files into it:
   - a whole sprite sheet named like the original atlas, e.g. `Jag_Portraits.png` (same size and layout as the original), or
   - a single portrait named like the sprite, e.g. `Jag-D_0_Normal.png`.
4. In game press **F7** (next style) or **F6** (previous style).

Hotkeys can be changed in `BepInEx\config\com.skyrithis.portraitswitcher.cfg`.
Set `PreviousStyle` to `None` to use a single hotkey.

A new portrait appears the next time the character speaks.

## How it works

A Harmony prefix patch on `PortraitElement.UpdateForData(Sprite, ...)` swaps the sprite the game is about to show for a sprite built from your PNG. The sprite keeps the original pivot and pixels per unit.

## Build

1. Open `PortraitSwitcher.csproj` and set `GameDir` to your Roots of Pacha folder.
2. Run `dotnet build -c Release`.
3. The result is `bin\Release\net472\PortraitSwitcher.dll`.

Requires BepInEx 5 (tested with 5.4.23.6).

## License

MIT. This repository contains no game assets.
