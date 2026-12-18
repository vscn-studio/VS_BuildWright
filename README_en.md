# Buildwright

Buildwright is a blueprint, projection, and build-progress mod for Vintage Story 1.22–1.23-pre.1. The client manages blueprints, projections, and model exports; the companion server component performs world operations that require server authority.

Current open-source version: `1.0.9`. [Release notes](CHANGELOG.md)

## Features

- Capture regions as `.vsbp` blueprints, including blocks, fluids, block entities, decorations, and Chisel/MicroBlock data.
- Blueprint library and file tools with backups, copies, templates, metadata, and version diagnostics.
- Press B to open the workbench. Choose tools from the top menu, adjust them in the right panel, and use the buttons above the hotbar to lock, rotate, mirror or change layers. Hover for details and press V to toggle player control.
- Ghost projection with movement, auto-facing, locking, rotation, mirroring, layers, clipping, opacity, and player-relative movement.
- The workbench auto-place toggle matches the aimed projection cell against held, hotbar, and backpack blocks, then uses native placement.
- Full, Missing, Wrong, and Difference display modes with Loose, Medium, and Strict matching.
- BlockEntity and Chisel diff checks, wrong-cell highlighting, material requirements, and build-progress HUDs.
- Ghost meshes support VS Roofing 2.1.1 dynamic roofs, vanilla trapdoor materials, open/closed states and mounting orientations, and container types with full saved rotation angles.
- Confirmed batch placement, rebuild, clear, clone, move, rotate, mirror, and fill operations in single-player Creative mode.
- Native Vintage Story JSON import/export plus Item Shape, Blockbench, Blender GLB, and 3D-print STL exports.
- Blockbench exports preserve Chisel geometry, texture references, and UVs. Non-square chisel faces rotate the selected UV rectangle with the texture to prevent 90-degree stretching.
- A compatibility API and companion server protocol for integrations by other mods.

## Installation

A Release build produces packages for Vintage Story 1.22–1.23-pre.1:

- `artifacts/buildwright-1.0.9.zip` for the client `Mods` directory.
- Install `artifacts/buildwrightserver-1.0.9.zip` for server-assisted bulk world operations, including in single-player.

Projection auto-placement only needs the client mod. Enable the cube with a downward arrow on the bottom workbench toolbar, then right-click a projected block within reach. Each click places one block. Survival players need matching materials and permission to build at that location.

Do not extract both ZIPs into one directory, and remove older packages with the same mod id before installing an update.

## Placement hints and the ChiselTools portfolio

Lock the projection and aim at a cell within reach. The lower-right HUD shows the required block and the next step. For a carving, place the indicated base, then start carving with a chisel and an offhand hammer. Hold a chisel to see voxel differences. Ctrl+Shift+L hides placement hints along with the progress panel.

1. Aim at a locked projected carving, or look away and hold a carved block in your main hand. Press **Ctrl+Shift+K**, enter a name and click Save or press Enter. Esc cancels. If a name is taken, the dialog asks for a different name and preserves the existing file.
2. Hold a ChiselTools pantograph and load the shape by name, for example `.pf load GraniteEaves`. For names with spaces, hold a pantograph that already contains a shape and press **P** to select the entry from the portfolio.
3. Aim at the prepared carved block, select “Paste shape only” and right-click. For multiple materials, gather the required blocks and use “Paste shape and materials” when allowed by ChiselTools. Check the result against the voxel guide.

Files in the game data folder’s `chiselportfolio` directory use the entered name and contain the oriented voxel shape, material order and block codes. Decorations, container contents and door behavior are excluded. Vanilla hints and file export work without ChiselTools.

## Building

You need a .NET SDK and the target Vintage Story installation. Adjust the path below for your machine:

```powershell
$env:VINTAGE_STORY = 'D:\Vintagestory'
dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY

dotnet build -c Release --no-restore -p:VINTAGE_STORY=$env:VINTAGE_STORY

dotnet build BuildwrightServer/BuildwrightServer.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY

pwsh -NoProfile -File tests/ReleasePackageSmoke.ps1 -Version 1.0.9
```

The Vintage Story Blockbench plugin at v0.12.4 resolves vanilla textures from an exported plugin JSON file. Development revision `60e9c10` infers the domain of unprefixed textures from the Shape file's directory, so the check below places the survival fixtures in `assets/survival/shapes/`. The `.bbmodel` export embeds textures and can be opened from any directory.

```powershell
$env:BUILDWRIGHT_BLOCKBENCH_FIXTURES = "$PWD/artifacts/blockbench-smoke/assets/survival/shapes"
dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY
node tests/BlockbenchPluginSmoke.mjs E:/vintagestory/blockbenchplugin `
  $env:BUILDWRIGHT_BLOCKBENCH_FIXTURES $env:VINTAGE_STORY
```

Assemblies are written to `bin/Release/Mods/`, and Release ZIPs are written to `artifacts/`. Vintage Story and other external dependencies are not copied into this source tree.

## Layout

- `Client/`: client mod, UI, projection, blueprint export, and compatibility API.
- `Core/`: blueprint format, editing, diff, model, GLB, STL, and Blockbench export logic.
- `BuildwrightServer/`: server mod and world-operation protocol implementation.
- `Shared/`: data protocol shared by client and server.
- `Api/`: compatibility API for other mods.
- `assets/`: Buildwright-owned language resources.
- `tests/`: core, model, Blockbench, and release-package checks.

## License

Buildwright original source code is released under the MIT License, copyright VSCN-Studio. Client portions adapted from Fieldwright retain Jeffrey Lueken (Venah)'s MIT copyright and license notice; see `LICENSE-Fieldwright.txt`, `THANKS-FIELDWRIGHT.md`, and `ARCHITECTURE-PROVENANCE.md`.

Vintage Story, OpenTK, SkiaSharp, Cairo, and protobuf-net remain under their respective owners' licenses. This project does not relicense those dependencies. Blueprints, player creations, model geometry, and textures remain the property of their respective owners; exporting a format does not grant permission to redistribute or commercially use third-party assets.

See `LICENSE`, `COPYRIGHT.md`, `BuildwrightServer/COPYRIGHT.md`, and `THIRD-PARTY-NOTICES.md` for the complete notices.
