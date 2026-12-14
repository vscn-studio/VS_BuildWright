# Buildwright

Buildwright is a blueprint, projection, and build-progress mod for Vintage Story 1.22–1.23-pre.1. The client manages blueprints, projections, and model exports; the companion server component performs world operations that require server authority.

Current open-source version: `1.0.6`. [Release notes](CHANGELOG.md)

## Features

- Capture regions as `.vsbp` blueprints, including blocks, fluids, block entities, decorations, and Chisel/MicroBlock data.
- Blueprint library and file tools with backups, copies, templates, metadata, and version diagnostics.
- Select a blueprint in the library and click **Edit blocks** to add, remove, replace or sample blocks in a centered 3D view. Right-drag to orbit, middle-drag to pan and scroll to zoom. Ctrl+Z undoes, Ctrl+Y redoes and Ctrl+S saves with a backup of the previous file.
- Ghost projection with movement, auto-facing, locking, rotation, mirroring, layers, clipping, opacity, and player-relative movement.
- Full, Missing, Wrong, and Difference display modes with Loose, Medium, and Strict matching.
- BlockEntity and Chisel diff checks, wrong-cell highlighting, material requirements, and build-progress HUDs.
- Ghost meshes support VS Roofing 2.1.1 dynamic roofs, vanilla trapdoor materials, open/closed states and mounting orientations, and container types with full saved rotation angles.
- Confirmed batch placement, rebuild, clear, clone, move, rotate, mirror, and fill operations in single-player Creative mode.
- Native Vintage Story JSON import/export plus Item Shape, Blockbench, Blender GLB, and 3D-print STL exports.
- Blockbench exports preserve Chisel geometry, texture references, and UVs. Non-square chisel faces rotate the selected UV rectangle with the texture to prevent 90-degree stretching.
- A compatibility API and companion server protocol for integrations by other mods.

## Blueprint editor

Open **Edit blocks** in the library or workbench. Drag the tool palette, inventory, layers and groups, or save/export window by its title bar. The palette reopens the other windows.

- Search installed blocks and items by name or asset code. Drag an inventory entry onto the preview or select it and click a face with Add or Replace. Items are stored in native ground storage.
- Ctrl-click toggles membership in the selection. Drag in Select or Box select to pick visible surfaces. Move drags the selection along the picked face. R and Shift+R rotate by 90° in either direction. With an empty selection, rotation changes the next placement. Adjust placement exposes supported angles, offsets and ground-storage slots.
- Ctrl+C copies a selection. Click a destination face in Paste mode or point at it and press Ctrl+V. Ctrl+G groups the selection. Group actions include descendants. Set X/Y/Z ranges or hide individual layers to expose interior faces. Saves and exports include the whole draft.
- Choose Chisel for 1, 2, 4 or 8 voxel brushes, carving, adding, painting, rotation and mirroring. Installing QPTech’s Chisel Tools enables registered tools such as planers, wedges and pantographs. Hold Shift with a planer to extend the targeted surface. The client includes the QPTech MIT notice.
- Save / Export writes a backup when saving over the original. Export the current draft as VSBP, native JSON, a Blockbench project (.bbmodel), Vintage Story Shape, Blockbench plugin JSON, GLB or STL. Click a red coordinate to locate an issue. The Blockbench project contains groups, available mesh geometry and textures, with named placeholders for missing models.
- Click **Export files (lightweight 3D preview)** in the library, workbench or editor's Save / Export window. For a blueprint site upload, select the entire `VintagestoryData/Buildwright/Exports/<blueprint name>/` folder. It contains the complete `.vsbp`, blueprint information in `preview.json`, the 3D mesh in `preview.mesh` and texture atlases in `atlas-*.png`. The atlases pack each used texture rectangle once.

## Installation

Vintage Story 1.22–1.23-pre.1 uses VSImGui `1.2.7`. A Release build produces packages shared by both game versions:

- `artifacts/buildwright-1.0.6.zip` for the client `Mods` directory.
- `artifacts/buildwrightserver-1.0.6.zip` for the server `Mods` directory. The server package is also required in single-player.

Do not extract both ZIPs into one directory, and remove older packages with the same mod id before installing an update.

## Building

You need a .NET SDK, the target Vintage Story installation, and a matching VSImGui directory. Adjust the paths below for your machine:

```powershell
$env:VINTAGE_STORY = 'D:\Vintagestory'
$env:IMGUI_DIRECTORY = 'E:\vintagestory\vsimgui_1.2.7'

dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY

dotnet build -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY `
  -p:ImGuiDirectory=$env:IMGUI_DIRECTORY

dotnet build BuildwrightServer/BuildwrightServer.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY

pwsh -NoProfile -File tests/ReleasePackageSmoke.ps1 -Version 1.0.6
```

The Vintage Story Blockbench plugin at v0.12.4 resolves vanilla textures from an exported plugin JSON file. Development revision `60e9c10` infers the domain of unprefixed textures from the Shape file's directory, so the check below places the survival fixtures in `assets/survival/shapes/`. The editor's `.bbmodel` export embeds textures and can be opened from any directory.

```powershell
$env:BUILDWRIGHT_BLOCKBENCH_FIXTURES = "$PWD/artifacts/blockbench-smoke/assets/survival/shapes"
dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY
node tests/BlockbenchPluginSmoke.mjs E:/vintagestory/blockbenchplugin `
  $env:BUILDWRIGHT_BLOCKBENCH_FIXTURES $env:VINTAGE_STORY
```

Assemblies are written to `bin/Release/Mods/`, and Release ZIPs are written to `artifacts/`. Vintage Story, VSImGui, and other external dependencies are not copied into this source tree.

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

Vintage Story, VSImGui, ImGui.NET, OpenTK, SkiaSharp, Cairo, and protobuf-net remain under their respective owners' licenses. This project does not relicense those dependencies. Blueprints, player creations, model geometry, and textures remain the property of their respective owners; exporting a format does not grant permission to redistribute or commercially use third-party assets.

See `LICENSE`, `COPYRIGHT.md`, `BuildwrightServer/COPYRIGHT.md`, and `THIRD-PARTY-NOTICES.md` for the complete notices.
