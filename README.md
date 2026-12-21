# Buildwright

Buildwright 是面向 Vintage Story 1.22–1.23-pre.1 的蓝图、投影和建造进度模组。客户端提供蓝图管理、投影和模型导出，服务端组件负责需要服务器权限的世界操作。

当前开源版本：`1.0.11`。[更新日志](CHANGELOG.md)

## 功能

- 选择区域并保存为 `.vsbp` 蓝图，保留方块、流体、方块实体、装饰和 Chisel/MicroBlock 数据。
- 蓝图库、文件浏览、备份、复制、模板、元数据和版本诊断。
- 按 B 打开工作台。顶部图标切换功能，右栏显示工具和清单，快捷栏上方可锁定、旋转、镜像和分层。悬停查看说明，按 V 切换玩家控制。
- Ghost 投影支持移动、自动朝向、锁定、旋转、镜像、分层、裁剪、透明度和相对玩家移动。
- 工作台底部自动放置按钮可按准星投影匹配手持物品、快捷栏和背包中的方块，并通过游戏原生流程放置。
- Full、Missing、Wrong、Difference 投影模式，以及 Loose、Medium、Strict 匹配。
- BlockEntity 和 Chisel 差异检测、错误高亮、材料需求和建造进度 HUD。
- 投影兼容 VS Roofing 2.1.1 动态屋顶，保留原版活板门的材质、开合状态和安装方向，以及箱子的类型和完整旋转角度。
- Creative 单人模式下的确认式批量放置、补建、清除、复制、移动、旋转、镜像和填充。
- 导入和导出原生 Vintage Story JSON，并导出物品 Shape、Blockbench、Blender GLB 和 3D 打印 STL。
- Blockbench 导出保留 Chisel 几何、材质引用和 UV；非正方形凿刻面会同步处理纹理旋转与 UV 选区，避免 90 度旋转导致拉伸。
- 客户端兼容 API 和配套服务端协议，便于其他模组集成。

## 安装

Release 构建会生成可用于 Vintage Story 1.22–1.23-pre.1 的共用包：

- `artifacts/buildwright-1.0.11.zip`：放入客户端 `Mods` 目录。
- `artifacts/buildwrightserver-1.0.11.zip` 用于需要服务端支持的批量世界操作，单人游戏使用这些操作时也需要安装。

投影自动放置只需客户端模组。开启工作台底栏的向下箭头方块按钮后，对准可触及的投影方块右键，每次放置一格。生存模式可用，仍需有对应材料和当地建造权限。

不要把两个 ZIP 解压到同一个目录，也不要同时保留同一 modid 的旧包。

## 登录社区与上传蓝图

每次打开工作台后，首次进入 **社区蓝图**、登录或上传时，都会显示联网请求和版权声明。点击 **同意并继续** 后，许可持续到工作台关闭。点击 **取消** 或按 **Esc** 可留在原界面，继续使用本地功能。打开社区网页时由 Vintage Story 自带的链接确认提示处理。

1. 按 **B** 打开工作台，点击顶部的 **登录**。输入 [蓝图社区](https://vintagestory.top/schematics) 的用户名或邮箱和社区密码。启用两步验证的账号还需填写验证器动态码。
2. 打开 **蓝图库**，点选已保存的蓝图，在右栏点击 **上传到蓝图社区**。也可以从这里登录，登录后会回到待发布的蓝图。
3. 核对账号、文件名、蓝图名称、作者和简介，点击 **确认公开发布**。上传成功后，点击 **网页详情** 查看作品。

发布内容包括完整的 `.vsbp`（含方块实体数据）、预览清单、3D 网格和纹理图集。请确认有权公开这些内容。发布窗口中的修改只用于上传副本。若连接中断，请先在社区查看发布结果，避免重复上传。社区蓝图详情中的“下载蓝图”会把完整 `.vsbp` 保存到本地蓝图库，下载前可以修改本地名称。

登录信息通过 HTTPS 发送到 `vintagestory.top`，Buildwright 不保存密码。点击顶部用户名可退出登录，离开世界也会清除本地会话。使用第三方登录的玩家可导出轻量 3D 预览文件夹，再通过社区网页分享。

如果社区启用了 DiscourseConnect 或关闭了本地密码登录，弹窗会显示“打开社区登录页”。这属于站点认证策略，无法用游戏内用户名和密码绕过。请在网页完成单点登录，再按照社区网页的分享流程上传。

## 关闭投影与取消选区

按 **B** 打开工作台，在底栏或“投影工具”页点击 **关闭投影**，也可以输入 `.bw close`。固定和跟随准星的投影都可以直接关闭，选区、蓝图文件和世界方块会保留。如果正在预览移动选区，先点“取消移动预览”，再关闭蓝图投影。

| 操作 | 结果 |
| --- | --- |
| 顶部 × 或 B | 关闭工作台，保留投影和选区 |
| Ctrl+Shift+P | 在固定位置和跟随准星之间切换 |
| 取消选区或 `.bw clear` | 取消选区标记和移动预览，保留蓝图投影和世界方块 |
| Ctrl+Shift+X 或 `.bw cancel` | 同时关闭投影并取消选区 |
| 区域操作 → 删除区内方块 | 确认后删除选区内的世界方块和流体 |

## 放置提示与 ChiselTools 作品集

锁定投影后，对准触及范围内的投影格，右下角会显示方块名称和放置方法。雕刻格会提示先放哪种底材。手动雕刻时主手拿凿子，副手拿锤子，可以查看体素差异图。按 Ctrl+Shift+L 可随进度面板隐藏放置提示。

### 弓形架一键雕刻

在启用 ChiselTools 的世界中，先按提示放好底材，手持弓形架，对准该方块按一次 **Ctrl+Shift+J**。保持瞄准，等底材转为雕刻方块后会自动粘贴投影形状。也可以对同底材的普通雕刻方块使用。每次只处理一格。

此操作会替换弓形架中复制的形状并切换到对应的粘贴模式，无需保存作品。生存模式下，请将缺少的其他材质按投影中的方块种类和朝向备在快捷栏或背包中。预检只识别对应的实物方块，实际消耗和权限由 ChiselTools 和服务器决定。中途移开准星或换工具会停止后续粘贴，已经转换的底材会保留。

### 命名并保存作品

1. 对准已锁定的雕刻投影，或移开准星并手持雕刻方块。按 **Ctrl+Shift+K** 打开命名窗口，输入雕刻方块名称，点击“保存”或按回车确认。按 Esc 取消。同名作品会保留，窗口会提示你换个名称。
2. 手持 ChiselTools 弓形架，用作品名载入，例如 `.pf load 花岗岩屋檐`。名称中有空格时，请使用已有形状的弓形架，按 **P** 在作品集中选择同名作品。
3. 对准已开始雕刻的底材，选择“仅粘贴形状”并右键。多材质作品可按模组规则备齐材料，选择“粘贴形状和材料”。粘贴后用差异图核对。

作品保存在游戏数据目录的 `chiselportfolio` 下，文件名与作品名一致。作品包含当前朝向的体素形状、材质顺序和方块代码。装饰、容器内容和门的交互状态不随作品导出。未安装 ChiselTools 时仍可查看原版引导并导出文件。

## 构建

需要 .NET SDK 和目标 Vintage Story 客户端安装目录。以下命令中的路径可以按本机安装位置调整：

```powershell
$env:VINTAGE_STORY = 'D:\Vintagestory'
dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY

dotnet build -c Release --no-restore -p:VINTAGE_STORY=$env:VINTAGE_STORY

dotnet build BuildwrightServer/BuildwrightServer.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY

pwsh -NoProfile -File tests/ReleasePackageSmoke.ps1 -Version 1.0.11
```

Blockbench 插件 v0.12.4 可以直接从导出目录解析插件 JSON 使用的原版纹理。开发分支 `60e9c10` 根据 Shape 文件的目录推断无前缀的纹理属于哪个资源域，因此下面的测试将生存模式样例放在 `assets/survival/shapes/`。需要在任意目录打开带材质的工程时，可使用编辑器导出的 `.bbmodel`。

```powershell
$env:BUILDWRIGHT_BLOCKBENCH_FIXTURES = "$PWD/artifacts/blockbench-smoke/assets/survival/shapes"
dotnet run --project tests/Buildwright.CoreSmoke.csproj -c Release --no-restore `
  -p:VINTAGE_STORY=$env:VINTAGE_STORY
node tests/BlockbenchPluginSmoke.mjs E:/vintagestory/blockbenchplugin `
  $env:BUILDWRIGHT_BLOCKBENCH_FIXTURES $env:VINTAGE_STORY
```

编译输出位于 `bin/Release/Mods/`，Release ZIP 位于 `artifacts/`。项目不会把 Vintage Story 或其他外部依赖复制进源代码仓库。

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

Vintage Story、OpenTK、SkiaSharp、Cairo 和 protobuf-net 由各自权利人按照其许可证提供，项目不重新授权这些依赖。蓝图、玩家作品、模型几何和贴图的权利仍归各自权利人；导出格式不会自动授予第三方素材的再分发或商业使用权。

完整版权文本见 `LICENSE`、`COPYRIGHT.md`、`BuildwrightServer/COPYRIGHT.md` 和 `THIRD-PARTY-NOTICES.md`。
