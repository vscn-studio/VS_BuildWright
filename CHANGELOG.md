# 更新日志 / Changelog

本文记录 1.0.5 至 1.0.11 的版本更新。日期采用各版本号首次提交时的北京时间（UTC+08:00）。

## 1.0.11 — 2026-12-21

**中文**
- 改进自动放置上下楼梯的兼容性。悬空目标不再伪造原版放置所需的支撑选区。
- 对楼梯、台阶、栅栏、柱体、门、活板门、雪层和带自定义放置行为的方块增加兼容保护，要求使用真实支撑面。
- `free` 和 `snow` 视为同一基础材料，栅栏连接状态也按环境生成。Loose 和 Medium 比对不会因季节积雪或栅栏连接状态产生错误差异，Strict 仍可检查完整方块代码。
- 改进方向变体匹配，增加放置后的实际方块诊断日志，并补充自动放置和季节覆盖回归测试。
- 顶部菜单将赞助入口更新为 Ko-fi。社区页面新增登录、退出登录、单点登录跳转和蓝图公开上传流程。
- 首次访问社区或上传蓝图时显示联网范围和版权责任说明。上传会生成完整 `.vsbp`、预览清单、3D 网格和纹理图集，并增加文件、预览哈希、依赖模组和发布结果校验。
- 改进社区预览导出和上传失败提示，离开世界时清除本地会话，不保存密码，并补充社区功能的回归测试和发布包检查。
- 社区蓝图详情新增下载按钮，可将完整 `.vsbp` 文件保存到本地蓝图库，并在保存前自定义本地名称。下载内容会经过大小、ZIP 结构和蓝图入口校验，并对下载失败、同名文件和无效内容显示明确提示。
- 增加社区下载接口、蓝图校验和本地保存的回归测试。

**English**
- Improved auto-placement compatibility for upside-down stairs. Synthetic selections are no longer passed to native placement when a support face is missing.
- Added compatibility guards for stairs, slabs, fences, pillars, doors, trapdoors, snow layers and blocks with custom placement behaviors. These blocks now require a real support face.
- `free` and `snow` are treated as the same base material, and fence connection states are generated from the environment. Loose and Medium matching no longer report seasonal snow or fence topology as material differences. Strict mode still checks the full block code.
- Improved directional variant matching, added post-placement block diagnostics and expanded auto-placement and seasonal-cover regression tests.
- Replaced the sponsor link with Ko-fi. Added community sign-in, sign-out, single-sign-on handoff and public blueprint upload from the workbench.
- Added a first-use notice covering network access and copyright responsibility. Uploads include the complete `.vsbp`, preview manifest, 3D mesh and texture atlases, with file, preview hash, dependency and publication-result checks.
- Improved community preview export and upload error handling, clear the local session when leaving a world, never save passwords, and added community regression and release-package checks.
- Added a download button to community blueprint details. Players can save the complete `.vsbp` to the local blueprint library with a custom local name. Downloads are checked for size, ZIP structure and the required blueprint entry, with clear errors for failed, duplicate or invalid files.
- Added regression coverage for the community download endpoint, package validation and local saving.

## 1.0.10 — 2026-12-20

**中文**
- 锁定投影并放好底材后，手持 ChiselTools 弓形架对准底材，按一次 Ctrl+Shift+J 并保持瞄准，即可雕刻当前方块。此操作会替换弓形架中复制的形状，无需保存作品。Ctrl+Shift+K 仍可为雕刻命名并保存到作品集。
- 右下角显示一键雕刻快捷键。生存模式下，雕刻多材质方块前会检查快捷栏和背包，提示缺少的材质。底材转换期间移开准星或更换工具会停止后续粘贴。
- 在工作台底栏或“投影工具”页点击“关闭投影”，也可以输入 `.bw close`。固定和跟随准星的投影都可以关闭，选区和世界方块会保留。移动预览可以单独取消。
- 按钮和确认提示明确区分取消选区、删除蓝图文件和删除世界方块。窄屏下的侧栏为底部按钮留出空间。

**English**
- Lock the projection and place the base block. Aim a ChiselTools pantograph at the base, press Ctrl+Shift+J once and keep aiming to carve that block. This replaces the copied shape on the tool without saving a file. Ctrl+Shift+K still lets you name a carving and save it to the portfolio.
- The lower-right HUD shows the carving shortcut. In survival, Buildwright checks your hotbar and backpack for missing materials before carving a multi-material block. Looking away or switching tools during conversion stops the pending paste.
- Use “Close projection” on the bottom toolbar or projection panel, or enter `.bw close`. Closing a locked or floating projection preserves your selection and world blocks. You can cancel a move preview separately.
- Button labels and confirmations distinguish deselecting a region, deleting a blueprint file and removing world blocks. On narrow screens, the side panel leaves room for the bottom toolbar.

## 1.0.9 — 2026-12-18

**中文**
- 锁定投影后，右下角会提示准星所指方块需要的材料和放置步骤。雕刻引导会显示底材、工具、弓形架操作和体素差异。
- 按 Ctrl+Shift+K 为准星下的雕刻投影或手持雕刻方块命名，确认后保存到 ChiselTools 作品集。导出时保留投影的旋转、镜像和材质顺序，已有同名作品不会被覆盖。

**English**
- The lower-right HUD shows materials and placement steps for the targeted cell of a locked projection. Carving hints include the base block, tools, pantograph instructions and voxel differences.
- Press Ctrl+Shift+K to name the projected or held carving, then confirm to save it to the ChiselTools portfolio. Exports preserve projected rotation, mirroring and material order. Existing files are protected from overwrites.

## 1.0.8 — 2026-12-17

**中文**
- 工作台底栏新增自动放置开关。开启后，右键点击投影方块会依次从手持物品、快捷栏和背包中匹配材料，再按游戏原生流程放置。空手时会将匹配的物品切换到当前快捷栏槽位。该功能在客户端运行，通过按钮开关，没有单独的放置快捷键。

**English**
- The workbench toolbar now has an auto-placement toggle. When enabled, right-click a projected block to place it using the game’s native controls. Buildwright checks your hand, hotbar and backpack in that order. If your hand is empty, it moves a matching item into the active hotbar slot. This client-side feature uses the toolbar button and has no separate placement hotkey.

## 1.0.7 — 2026-12-15

**中文**
- 蓝图库支持滚动浏览自动旋转的 3D 卡片。在选区预览下方输入名称即可保存蓝图，右侧文件栏支持重命名。
- 点击顶部地球图标打开社区，按蓝图名称或作者搜索。选中卡片后，网格和右侧详情一起居中。修复贴图上下颠倒导致的材质错位。游戏内只读取公开预览，完整详情可在网站查看。
- 使用原版凿子或 QP Chisel Tools 时，可通过 16×16 正视图查看雕刻差异。绿框标出当前笔刷，白框建议下一步操作，黄框提醒可能误凿。准星扫过凹槽时，建议位置保持稳定。
- 右下角的差异图例随材料清单一起显示，根据对比模式和筛选条件解释缺失、多余、朝向及雕刻等标记。
- 底部快捷栏上移，为原版警告留出空间。简化聊天提示，新增爱发电入口。

**English**
- Scroll through rotating 3D cards in the blueprint library. Enter a name below the selection preview to save a blueprint, or rename a file in the right panel.
- Open the community browser with the globe icon and search by title or author. Selecting a card centers the grid and details together. Fixed upside-down textures in previews. The game loads public previews only. Full details open on the website.
- A 16×16 face view shows carving differences for vanilla chisels and QP Chisel Tools. Green marks the current brush, white suggests the next stroke and yellow warns of an accidental cut. The suggested position stays stable as you aim across recesses.
- The lower-right legend appears with the material checklist and explains missing blocks, extras, orientation and carving differences for the selected comparison mode and filters.
- Raised the bottom shortcuts to leave room for game warnings, shortened chat messages and added an AFDIAN link.

## 1.0.6 — 2026-12-14

**中文**
- 工作台改用游戏原版控件，将操作集中在顶部图标菜单、快捷按钮和右侧操作栏。按钮增加悬停说明，优化图标和输入文字样式。
- 按 B 打开工作台，按 V 在玩家视角控制和窗口操作之间切换。右侧操作栏自动避让小地图和坐标显示。
- 左侧材料清单采用原版背景、进度条和滚动条，优化物品图标并移除蓝图名称。列表末尾显示缺少的模组 ID，便于查找并安装依赖。
- 新采集的 `.vsbp` 蓝图会记录可用的依赖模组版本。缺少依赖时可显示如 `chiseltools@1.17.9` 的信息。旧蓝图或未记录版本的依赖显示模组 ID。
- 调整右下角木棍模式提示的位置、文字大小和背景样式。
- 客户端和服务端图标采用游戏中 3×3×3 选区的样式，分别标注 CLIENT 和 SERVER。
- 移除 VSImGui 依赖和游戏内蓝图方块编辑器。蓝图预览、导入、导出和投影功能继续保留。

**English**
- The workbench uses native game controls with a top icon menu, shortcut buttons and a right-hand panel. Buttons now have tooltips, and icons and input text are easier to read.
- Press B to open the workbench and V to switch between camera control and window interaction. The right-hand panel avoids the minimap and coordinates.
- The material checklist uses native backgrounds, progress bars and scrollbars, with updated item icons. The panel no longer shows the blueprint name. Missing mod IDs appear at the end of the list to help players find dependencies.
- Newly captured `.vsbp` blueprints record dependency versions when available. Missing dependencies can appear as `chiseltools@1.17.9`. Older blueprints and dependencies without a recorded version show the mod ID.
- Adjusted the position, text size and background of the lower-right stick mode hints.
- The client and server icons use the in-game 3×3×3 selection design, labeled CLIENT and SERVER respectively.
- Removed the VSImGui dependency and the in-game blueprint block editor. Blueprint previews, import, export and projection remain available.

## 1.0.5 — 2026-12-04

**中文**
- 在蓝图库、工作台或编辑器中点击“导出文件（轻量 3D 预览）”，即可生成网站能直接读取的文件夹，内含完整蓝图 `.vsbp`、蓝图信息 `preview.json`、三维网格 `preview.mesh` 和材质图片 `atlas-*.png`。图集只收录模型用到的纹理区域，保留透明度，重复区域只存一份。
- 在游戏内点击“编辑方块”打开居中的 3D 视图。从可搜索的物品栏拖入物品，用横向工具栏添加、替换、删除或旋转方块，调整放置位置，并撤销或重做修改。
- 蓝图编辑器支持多选、框选、复制粘贴和嵌套分组。可按 X、Y、Z 轴隐藏单层或限定可见范围，方便编辑内部结构。保存和导出都包含隐藏层。
- 使用原版凿子可在蓝图中凿除、补回体素或更换材质。安装 QPTech 的 Chisel Tools 后，还可使用刨子、楔子和仿形器。安装包附有 QPTech 的 MIT 版权声明。
- 在“保存 / 导出”窗口中，可以备份原文件、点击红色坐标定位问题方块，或将当前草稿导出为可编辑的 Blockbench 工程（`.bbmodel`）。工程保留分组、可用网格和纹理，缺失模型以命名占位方块表示。

**English**
- Choose “Export files (lightweight 3D preview)” in the library, workbench or editor to generate a folder the blueprint site can read directly. It includes the complete `.vsbp` blueprint, metadata in `preview.json`, geometry in `preview.mesh` and texture images in `atlas-*.png`. The atlases store each used texture region once and preserve transparency.
- Open “Edit blocks” for a centered 3D view. Drag items from the searchable inventory and use the horizontal toolbar to add, replace, delete or rotate blocks, adjust placement, and undo or redo edits.
- The editor supports multiple selection, box selection, copy and paste, and nested groups. Hide individual layers or limit the visible range along the X, Y and Z axes to edit interior details. Saves and exports include hidden layers.
- Use the vanilla chisel to carve, add voxels or change materials in a blueprint. Installing QPTech’s Chisel Tools also enables planers, wedges and pantographs. The package includes QPTech’s MIT notice.
- The “Save / Export” window backs up the original file. Click a red coordinate to locate a problem block, or export the current draft as an editable Blockbench project (`.bbmodel`). The project preserves groups, available meshes and textures, with named placeholders for missing models.
