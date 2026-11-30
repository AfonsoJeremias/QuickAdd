# Quick Add (Fullscreen)

Playnite extension to add games and manage files **without leaving Fullscreen mode**, using only a controller.

Playnite menu (Back/View button) -> Extensions -> Quick Add -> "Add a game or app..."

## Controls

Navigate with the D-pad or the left stick (hold up/down to scroll fast). Switch mode with **left / right** (D-pad, left stick or keyboard). The current mode is highlighted at the top and the button prompts at the bottom change with it.

| Button | What it does |
|---|---|
| A | Open the folder / act on the highlighted item |
| B | Go back (closes the browser at the top level) |
| X | Mark / unmark the highlighted item (New folder in CREATE mode) |
| Y | Places and drives |
| Start | Confirm the action of the current mode |
| Select | Options of the current mode |
| LB / RB | Jump a page up / down |
| left / right | Switch mode |

| Mode | A | X | Start |
|---|---|---|---|
| **ADD** | open folder / add the highlighted file (plus the marked ones) | mark file | add the marked files |
| **MOVE** | open folder | mark file or folder | move the marked items into the folder you are in |
| **COPY** | open folder | mark file or folder | copy the marked items into the folder you are in |
| **RENAME** | open folder | mark file or folder | rename the marked items (or the highlighted one) on disk |
| **CREATE** | open folder | new folder | new file |
| **DELETE** | open folder | mark file or folder | delete the marked items (or the highlighted one) |

Keyboard: arrows, Enter, Esc/Backspace, Space (mark / new folder), Y, F2 (options), Ctrl+Enter (Start), Tab (next mode).

## Places (Y)
Desktop, Documents, Downloads, **AppData** (of the user that is logged in), Start menu, the **Recycle Bin** of every drive that has one, and your drives.

The Recycle Bin shows the items with their **original names** (and where they came from and when they were deleted), not Windows' internal `$R...` names. Moving or copying something out of it gives it its original name back, so MOVE works as a "restore to this folder".

## ADD
* Mark several games with **X** (even in different folders) and press **Start** to add them all at once.
* Works with `.exe`, `.lnk` (shortcuts are resolved), `.bat` and `.cmd`.
* An executable that is already in your library can't be added again: it is flagged *already in library* and refused with a warning.
* Optionally asks for each game's name, one after the other (Cancel skips that game).
* The game's icon is extracted automatically.
* The new games are selected in your library afterwards, so they are easy to find.

> **About metadata:** Quick Add **only adds the games** (name, install folder, launch action and icon). It does not download metadata.
> To get covers, descriptions, genres and so on, **update your Playnite library** (or use Playnite's own *Download metadata*):
> Playnite then applies your own metadata settings and sources.

## MOVE and COPY
* List **every kind of file**, and folders too.
* Mark items with **X**, open the destination folder and press **Start**.
* Run in the background with a progress bar and a notification when they finish. You can close the browser meanwhile; the bar is back when you reopen it. Several jobs are queued, and the list refreshes when a job ends.
* MOVE on the same drive is instant. Between drives (and always for COPY) the data is copied with progress; with MOVE the original is deleted only after everything was copied.
* If the name already exists at the destination: skip it, or keep both (adds a number). Each mode has its own setting.
* MOVE updates the paths of library games that pointed to what you moved (optional).

## RENAME
* Renames the **real files and folders on disk**, not just a name in Playnite.
* **Start** renames the marked items, or the highlighted one if nothing is marked. Names are typed with Playnite's on-screen keyboard (Cancel skips that item).
* Checks for invalid and duplicate names, keeps the file extension (optional) and updates library paths (optional).

## CREATE
* Creates **folders and empty files** inside the folder you are browsing: **X** = new folder, **Start** = new file.
* The name is typed with Playnite's on-screen keyboard, with a suggestion that is already free ("New folder", "New folder (2)", "New file.txt"...). Cancel does nothing.
* An existing name is never overwritten, and invalid names are refused.
* Right after creating a folder you go into it (optional); a new file is highlighted in the list.

## DELETE
* **Start** deletes the marked items, or the highlighted one if nothing is marked.
* **Recycle Bin by default**; switch to **permanent** deletion in the options. The top of the screen always shows which one is active.
* It **asks before deleting** (option) and says whether it is going to the Recycle Bin or is permanent.
* **Protected:** drive roots, the Windows folder (and everything in it), Program Files, ProgramData, your user profile, AppData, Desktop and Documents themselves can't be deleted.
* Things that are already in the Recycle Bin can only be deleted permanently.
* Runs in the background with a progress bar and a notification with the result.

## Options (Select)
Each mode has its own list:

| Mode | Options |
|---|---|
| ADD | ask each name, select the new games |
| MOVE | name conflict policy (skip / keep both), update library paths |
| COPY | name conflict policy (skip / keep both) |
| RENAME | keep file extension, update library paths |
| CREATE | suggested folder name, suggested file name, go into a new folder after creating it |
| DELETE | delete to (Recycle Bin / permanently), ask before deleting |
| All | sort by name / date / size, order, show hidden files, open in the last folder, reset all |

Options are saved in `settings.json` in the extension's data folder.

## Notes
* While Playnite's on-screen keyboard or a Playnite dialog is open, the extension ignores the controller, so typing never moves its menu.
* **Desktop mode** falls back to standard Windows dialogs (Explorer-style folder picker, multi-select file picker). The other modes are Fullscreen only.
* Requires a Playnite version with API 6.12 or newer.

### Known limitations
* **Recycle Bin:** if Windows can't send an item to the Recycle Bin (it is too big for the bin, or the drive has no bin), Windows shows its own warning on the desktop instead of deleting it silently. Answer it with the keyboard or mouse; answering No keeps the item.
* **Library paths:** Move and Rename fix absolute paths and install folders. If you move only a subfolder inside a game's install folder, actions that are relative to it can still break. Deleting a game's folder does not remove the game from your library.
* If Playnite is closed in the middle of a copy between drives, the originals are untouched, but a partial copy may remain at the destination.

## Build and release
Actions tab -> **Build and release** -> **Run workflow** -> type the version (for example `1.2.0`).
It builds the extension, names the file `QuickAdd_<version>.pext` and creates a release named `<version>` (tag `v<version>`) with that file attached.
Pushes and pull requests only run a compile check (version `0.0.0`) and don't create releases.

Keep `icon.png` in the repository root: it is copied next to the DLL and packed into the `.pext`.
Keep `installer.yaml` in the repository root, and add a new entry to it for each release (same version, same `.pext` name).

## Credits
The idea of a controller-first file browser was inspired by [Kippix](https://github.com/Kipping0/Kippix) by Kipping0.
No Kippix code was copied. Not affiliated with Kippix or Playnite.

## AI disclosure
Written with AI assistance (Claude, by Anthropic). Provided as is.
