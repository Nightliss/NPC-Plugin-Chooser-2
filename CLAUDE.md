# CLAUDE.md

Guidance for Claude Code (claude.ai/code) in this repository.

## What this is

NPC Plugin Chooser 2 (N.P.C.2) is a desktop utility for Skyrim mod users: pick which appearance mod supplies each NPC's face, then generate an output plugin + assets (or a SkyPatcher .ini) that applies the choices. Successor to the original NPC Plugin Chooser; imports/exports EasyNPC profiles. README.md has the end-user feature walkthrough.

## Build & run

- .NET 10, solution `NPC2.slnx`. `src/NPC2.Gui` is the Avalonia app (assembly `npc2`).
- Golden tests run only when the gitignored `TestData/EnvironmentMap.local.json` exists.
- Build, test, format: `nix develop -c dotnet build NPC2.slnx`, `nix develop -c dotnet test src/NPC2.Core.Tests` and `src/NPC2.Gui.Tests`, `nix develop -c dotnet format NPC2.slnx --verify-no-changes --exclude external`.
- Run: `nix develop -c npc2-gui-dev`, `nix develop -c npc2-cli-dev <command>` (they set the native library path). Packages: `nix build .#npc2`, `nix build .#npc2-cli`.
- `render-mugshot` needs OpenGL and X11; headless, run under `xvfb-run` with `LIBGL_ALWAYS_SOFTWARE=1 __GLX_VENDOR_LIBRARY_NAME=mesa`.
- **Nix deps lock:** one `nix/deps.json` serves both packages; after changing a package reference in the GUI, CLI, Core or `external/` projects, run `nix build .#update-deps --print-out-paths --no-link` and the printed script with `nix/deps.json` as its argument.
- **Nix footguns:** new files must be `git add`ed (the flake reads only tracked files); `InternalsVisibleTo` in `NPC2.Core` must match the CLI `AssemblyName` (`npc2-cli`); a new project reference needs its source dir added to `commonFileset` or the package's `extraFileset`.

### Decisions
- **Linux x64 only.** Windows users stay on upstream.
- **Hard fork, public, no upstream PRs.** Backend fixes are ported by hand, GUI changes redone in Avalonia. GPL-3.0; the README credits Piranha91 and the Synthesis Collective.
- **Amethyst, not MO2.** No MO2, Vortex or USVFS support. A native process sees no redirected `Plugins.txt`, so the CLI takes `-l` and the GUI takes the profile's `plugins.txt` as a setting.
- **Data folder: real paths, no launch wrapping.** Use `<profile>/.amethyst-vfs/view/Data` for a VFS profile, the game's `Data` otherwise; the mount exists only inside Amethyst-launched processes.
- **Bad source data is flagged, not rewritten.** A stored Windows path (`C:\...`) is not rooted on Linux; loading `Settings.json` reports it and the user fixes it.

### Layout rules
- `NPC2.Core` holds `Services/` and `Models/`. Toolkit-bound code stays in the app's `Services/` and reaches Core through interfaces (`IUserNotifier`, `IRunLog`, `ISettingsSaveRequester`, `IPatchRunHost`). No UI-toolkit types in Core (settings use `RgbaColor`, `PersistedWindowState`). No logic the CLI needs lives in a view model.
- `NPC2.Cli` (`npc2-cli`): the view models and the CLI both call `PatchRunService`, `ModScanService` and `ModIssueScanner`.
- All state the app writes or reads (logs, caches, FormKey allocator, `Settings.json`) goes through `AppData` (`src/NPC2.Core/Services/AppData.cs`); only shipped read-only `Resources/` use `AppContext.BaseDirectory`.
- Game paths stay `\`; convert with `GamePath.ToDiskRelative`, look up loose files with `CaseInsensitivePath`.

### External dependencies
- **Mutagen.Bethesda** (Skyrim) reads/writes plugins and resolves the load order. Versions are pinned alphas; verify API signatures against the installed package rather than guessing.
- `external/SkyRender` (git submodule, Nightliss fork; clone with `--recursive`): its GLSL shaders must be ASCII-only (non-ASCII comments fail with a misleading "unexpected $end"). It keeps its own build props and `dotnet format` excludes it.
- `external/NiflySharp` (submodule); `external/Directory.Build.targets` points the SkyRender projects at it.

## Architecture

`src/NPC2.Gui` is MVVM with ReactiveUI, Autofac and Splat; `App.axaml.cs` is the composition root (`GuiComposition`). A 3D view that cannot start GL reports to `GlViewportFailsafe`, which turns Live Tiles off.

### Central state model
`src/NPC2.Core/Models/Settings.cs` is the persisted root (`Settings.json`). `ModSetting` (one selectable "mod") is the spine of the app.
- **Reserved entries "Base Game" and "Creation Club"** are auto-generated and looked up *by display name* (the mugshot BSA adapter registers vanilla BSAs off "Base Game"; the NPC menu too). If "Base Game" is missing or not auto-generated, vanilla assets fail to resolve and vanilla NPCs drop out of the menu; `ModScanService.AddBaseAndCreationClubMods` recreates them.

### Mod-list population (`src/NPC2.Core/Services/ModScan/ModScanService.cs`)
- `LastKnownState` (`StateSnapshot.cs`) skips re-analysis on a cache hit; null it to force re-analysis.
- `ModScanService` works on `ModScanEntry`, never view models.
- `_allModSettingsInternal` is the full in-memory VM list; `_settings.ModSettings` is the persisted subset. `SaveToSettings` is guarded so an Invalid environment cannot overwrite good persisted settings.

### Environment (`src/NPC2.Core/Services/EnvironmentStateProvider.cs`)
Changing the release or game path re-resolves the environment but must **not** delete the user's mod settings (only a mods-folder change does).

### Patching (`src/NPC2.Core/Services/Patcher.cs`)
- **Override-discovery roots (`NpcRootFieldCatalog.cs`).** The walk for records an appearance mod overrides is rooted only at the NPC *fields* ticked in the per-mod Override Roots dialog (default: the appearance set). Roots, not record types: a ticked field is followed to unlimited depth through any record type. Do not root at every link: AI packages reach placed references, cells and quests, whose ancestry then gets copied in as private duplicates. The catalog drives both the dialog and the walk; `NpcRootFieldCatalogTests` asserts by reflection that every FormLink-bearing `INpcGetter` field has an entry, so a missing field fails CI. Precedence: `ModSetting.OverrideTraversalRoots` ?? `Settings.DefaultOverrideTraversalRoots` ?? catalog defaults.
- **Orphan sweep (`Patcher.PruneAndLogOrphanedDuplicates`).** Before the save, output records nothing references (no FormLink, SkyPatcher directive or generated SPID assignment) are dead. Only records **duplicated from a source** are removed (to a fixpoint); records this run authored and NPC records are only reported. Wig handling produces most of them: the merge walks the original WornArmor, so superseded children get copied and then orphaned. Do not suppress the walk instead: the same record can be reachable from another copy, and skipping it leaves a link into a donor plugin outside the load order, which Mutagen refuses to write (`Route5AntlerRemoveAllThreeSources`). Pinned by Routes 4 and 5 in `WigRouteTwoModeTests`.

### Mugshot generation (`src/NPC2.Gui/Services/CharacterViewerHost/`)
`Adapters/` bind NPC2 services behind SkyRender's interfaces so the renderer never sees Mutagen or NPC2 types. The renderer is a singleton; its factory must run on the UI thread.

## Diagnostics (read these before speculating)
Opt-in logs in the data folder. The HTML ones are self-contained and flush per row, so a crashed session still leaves a renderable file (`src/NPC2.Core/Services/Logging/`).
- `StartupLog.html` (`LogStartup` setting or file trigger): startup and mod-population trace.
- `BsaContentsDiag.html`: BSA registration and mugshot asset hit/miss. Enable with a `LogBsaDiag.txt` file in the data folder.
- `AssetProvenance.csv` and `RecordProvenance.csv`: per patch run, why each asset file / non-NPC record entered the output. Enabled by Settings > Logging (`LogAssetProvenance`, `LogRecordProvenance`); a `LogAssetProvenance.txt` / `LogRecordProvenance.txt` file force-enables them. `RecordProvenance` flushes after the orphan sweep so it describes the written plugin. In it, `Kind` `MergedAsNew` is a record the selected mod itself carries, `BridgeParent` one it does not, copied only to keep an overridden descendant reachable: that tells you whether a surprising record was edited by the mod or just walked through.
- `RenderLogs/`: per-NPC mugshot render traces. `Rejected NPCs/`: why each discarded NPC left the menu.

## Release Workflow

- **The version-bump commit must be the LAST commit before a release upload.** Later commits on top would ship silently under the bumped version. The version lives in `AppInfo.ProgramVersion` (`src/NPC2.Core/Services/AppInfo.cs`) and is mirrored into `Settings.ProgramVersion`.
- If commits are needed after a bump, treat the bump as stale and make a fresh one.
- When committing on top of a version bump, flag it to the user so they can decide whether to re-bump.
