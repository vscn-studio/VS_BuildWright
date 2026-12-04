# Buildwright

Buildwright 是面向 Vintage Story 1.22–1.23-pre.1 的蓝图、投影和建造进度模组。客户端提供蓝图管理、投影和模型导出，服务端组件负责需要服务器权限的世界操作。

当前开源版本：`1.0.5`。[更新日志](CHANGELOG.md)

## 功能

- 选择区域并保存为 `.vsbp` 蓝图，保留方块、流体、方块实体、装饰和 Chisel/MicroBlock 数据。
- 蓝图库、文件浏览、备份、复制、模板、元数据和版本诊断。
- 在蓝图库选中文件后点击“编辑方块”，可在游戏视口中央的三维预览中添加、删除、替换方块或吸取材质。右键拖动旋转，中键拖动平移，滚轮缩放。使用 Ctrl+Z 撤销、Ctrl+Y 重做、Ctrl+S 保存，保存时自动备份上一版。
- Ghost 投影支持移动、自动朝向、锁定、旋转、镜像、分层、裁剪、透明度和相对玩家移动。
- Full、Missing、Wrong、Difference 投影模式，以及 Loose、Medium、Strict 匹配。
- BlockEntity 和 Chisel 差异检测、错误高亮、材料需求和建造进度 HUD。
- 投影兼容 VS Roofing 2.1.1 动态屋顶，保留原版活板门的材质、开合状态和安装方向，以及箱子的类型和完整旋转角度。
- Creative 单人模式下的确认式批量放置、补建、清除、复制、移动、旋转、镜像和填充。
- 导入和导出原生 Vintage Story JSON，并导出物品 Shape、Blockbench、Blender GLB 和 3D 打印 STL。
- Blockbench 导出保留 Chisel 几何、材质引用和 UV；非正方形凿刻面会同步处理纹理旋转与 UV 选区，避免 90 度旋转导致拉伸。
- 客户端兼容 API 和配套服务端协议，便于其他模组集成。

## 蓝图编辑器

从蓝图库或工作台打开「编辑方块」。顶部工具栏、物品栏、层与分组、保存与导出窗口都可以拖动。关闭侧窗后，可以从工具栏重新打开。

- 在物品栏按名称或资源代码搜索已加载的方块和物品。可以将物品拖到预览表面，也可以选中后用「添加」点击外表面，或用「替换」点击现有方块。物品通过原版地面储物方块保存。
- 用 Ctrl 加单击多选，或拖动框选可见表面。「拖动」沿点中的面移动选区。R 和 Shift+R 分别旋转 90° 和 −90°。选区为空时，旋转按钮调整下次放置的朝向。「调整放置位置」可修改兼容方块的角度、偏移和地面储物槽位。
- Ctrl+C 复制选区。切换到「粘贴」再点击目标面，或将指针移到目标面按 Ctrl+V。Ctrl+G 成组。父组可包含子组，隐藏、复制和删除组会包含其成员。X、Y、Z 可分别限定可见范围或隐藏单层，保存和导出仍包含完整草稿。
- 「雕刻」支持 1、2、4、8 体素笔刷，可凿除、补回、换材质、旋转和镜像。安装 QPTech 的 Chisel Tools 后，可以在工具栏选择已注册的刨子、楔子、仿形器等工具。按住 Shift 使用刨削模式可沿选中面加厚一层。兼容功能使用随包附带的 QPTech MIT 版权声明。
- 「保存 / 导出」可覆盖原文件并生成备份，也可以导出当前草稿为 VSBP、原版 JSON、Blockbench 工程（.bbmodel）、物品 Shape、Blockbench 插件 JSON、GLB 或 STL。点击红色坐标可以定位问题方块。.bbmodel 保留分组、可用网格和纹理，缺失模型会生成带名称的占位方块。
- 在蓝图库、工作台或编辑器的「保存 / 导出」窗口点击 **导出文件（轻量 3D 预览）**。上传蓝图网站时，选择 `VintagestoryData/Buildwright/Exports/<蓝图名>/` 整个文件夹，里面有完整的 `.vsbp`、蓝图信息 `preview.json`、三维网格 `preview.mesh` 和材质图集 `atlas-*.png`。图集只收录模型实际用到的纹理区域，重复纹理共用一份。

## 安装

1.22–1.23-pre.1 使用 VSImGui `1.2.7`。Release 构建会生成可用于这两个游戏版本的共用包：

- `artifacts/buildwright-1.0.5.zip`：放入客户端 `Mods` 目录。
- `artifacts/buildwrightserver-1.0.5.zip`：放入服务器 `Mods` 目录；单人游戏也需要服务端组件。

不要把两个 ZIP 解压到同一个目录，也不要同时保留同一 modid 的旧包。

## 构建

需要 .NET SDK、目标 Vintage Story 客户端安装目录，以及匹配版本的 VSImGui 源目录。以下命令中的路径可以按本机安装位置调整：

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

pwsh -NoProfile -File tests/ReleasePackageSmoke.ps1 -Version 1.0.5
```

Blockbench 插件 v0.12.4 可以直接从导出目录解析插件 JSON 使用的原版纹理。开发分支 `60e9c10` 根据 Shape 文件的目录推断无前缀的纹理属于哪个资源域，因此下面的测试将生存模式样例放在 `assets/survival/shapes/`。需要在任意目录打开带材质的工程时，可使用编辑器导出的 `.bbmodel`。

```powershell
$env:BUILDWRIGHT_BLOCKBENCH_FIXTURES = "$PWD/artifacts/blockbench-smoke/assets/survival/shapes"
dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY
node tests/BlockbenchPluginSmoke.mjs E:/vintagestory/blockbenchplugin `
  $env:BUILDWRIGHT_BLOCKBENCH_FIXTURES $env:VINTAGE_STORY
```

编译输出位于 `bin/Release/Mods/`，Release ZIP 位于 `artifacts/`。项目不会把 Vintage Story、VSImGui 或其他外部依赖复制进源代码仓库。

## 目录

- `Client/`：客户端模组、界面、投影、蓝图导出和兼容 API。
- `Core/`：蓝图格式、编辑、差异、模型、GLB、STL 和 Blockbench 导出逻辑。
- `BuildwrightServer/`：服务端模组和世界操作协议实现。
- `Shared/`：客户端与服务端共享的数据协议。
- `Api/`：供其他模组调用的兼容 API。
- `assets/`：Buildwright 自有语言资源。
- `tests/`：核心、模型、Blockbench 和发布包检查。

## 许可

Buildwright 自有源代码按照 MIT License 发布，版权归 VSCN-Studio 所有。客户端中改编自 Fieldwright 的部分保留 Jeffrey Lueken（Venah）的 MIT 版权和许可声明，详见 `LICENSE-Fieldwright.txt`、`THANKS-FIELDWRIGHT.md` 和 `ARCHITECTURE-PROVENANCE.md`。

Vintage Story、VSImGui、ImGui.NET、OpenTK、SkiaSharp、Cairo 和 protobuf-net 由各自权利人按照其许可证提供，项目不重新授权这些依赖。蓝图、玩家作品、模型几何和贴图的权利仍归各自权利人；导出格式不会自动授予第三方素材的再分发或商业使用权。

完整版权文本见 `LICENSE`、`COPYRIGHT.md`、`BuildwrightServer/COPYRIGHT.md` 和 `THIRD-PARTY-NOTICES.md`。
