# Buildwright 1.0.10

## 中文

- **弓形架一键雕刻**。锁定投影并放好底材，手持 ChiselTools 弓形架对准底材，按一次 Ctrl+Shift+J 并保持瞄准。每次雕刻一格，会替换弓形架内的形状，无需保存作品。Ctrl+Shift+K 仍用于命名并保存到作品集。
- **生存模式提示**。右下角显示雕刻快捷键。多材质雕刻会先检查快捷栏和背包中的对应方块，缺料时提示所需材质。底材转换期间移开准星或更换工具会停止后续粘贴。
- **关闭投影**。在工作台底栏或“投影工具”页点击“关闭投影”，也可以输入 `.bw close`。关闭固定或跟随准星的投影会保留选区和世界方块。移动预览可以单独取消。
- **操作说明**。按钮和确认提示明确区分取消选区、删除蓝图文件和删除世界方块。窄屏下的侧栏为底部按钮留出空间。

## English

- **One-key pantograph carving.** Lock the projection and place the base block. Aim a ChiselTools pantograph at it, press Ctrl+Shift+J once and keep aiming. This carves one cell and replaces the copied shape on the tool without saving a file. Ctrl+Shift+K still opens the naming dialog for portfolio exports.
- **Survival guidance.** The lower-right HUD shows the carving shortcut. For multi-material shapes, Buildwright checks your hotbar and backpack and identifies missing blocks. Looking away or switching tools during conversion stops the pending paste.
- **Close projection.** Use the bottom toolbar, projection panel or `.bw close` to dismiss a locked or floating projection while keeping your selection and world blocks. You can cancel a move preview separately.
- **Clearer controls.** Button labels and confirmations distinguish deselecting a region, deleting a blueprint file and removing world blocks. On narrow screens, the side panel leaves room for the bottom toolbar.

# Buildwright 1.0.9

## 中文

- 锁定投影后，右下角会提示准星所指方块需要的材料和放置步骤。雕刻引导会显示底材、工具、弓形架操作和体素差异。
- 按 Ctrl+Shift+K 为准星下的雕刻投影或手持雕刻方块命名，确认后保存到 ChiselTools 作品集。导出保留投影旋转、镜像和材质顺序，已有同名作品不会被覆盖。

## English

- The lower-right HUD shows materials and placement steps for the aimed cell of a locked projection. Carving hints include the base block, tools, pantograph instructions and voxel differences.
- Press Ctrl+Shift+K to name the projected or held carving, then confirm to save it to the ChiselTools portfolio. Exports preserve projected rotation, mirroring and material order. Existing files are protected from overwrites.

# Buildwright 1.0.8

## 中文

- **投影自动放置**。在工作台底部按钮栏新增可切换的自动放置按钮。启用后，右键准星指向的投影方块会从当前手持物品、快捷栏或背包中匹配材料，再走游戏原生放置流程。空手时会将匹配物品切换到当前快捷栏槽位。该功能仅在客户端实现，不再添加放置快捷键。

## English

- **Projection auto-placement.** Added a toggle to the workbench shortcut bar. When enabled, right-clicking an aimed projection cell matches a block from the held item, hotbar, or backpack, then uses native block placement. Empty hands switch a matching item into the active hotbar slot. This is client-side and uses a button instead of a placement hotkey.

# Buildwright 1.0.7

## 中文

- **蓝图库**。滚动浏览自动旋转的 3D 卡片，在选区预览下方命名并保存蓝图。右侧文件栏支持重命名。
- **社区蓝图**。从顶部地球按钮打开社区，按名称或作者搜索。点选卡片后，网格和右侧详情一起居中。修复贴图上下颠倒导致的材质错位。游戏内只读取公开预览，完整详情可在网站查看。
- **雕刻引导**。使用原版凿子或 QP Chisel Tools 时，可通过 16×16 正视图查看差异。绿框标出当前笔刷，白框建议下一步操作，黄框提醒可能误凿。准星扫过凹槽时，建议位置保持稳定。
- **差异图例**。右下角图例随材料清单一起显示，根据对比模式和筛选条件解释缺失、多余、朝向及雕刻等标记。
- **界面调整**。底部快捷栏上移，为原版警告留出空间。简化聊天提示，新增爱发电入口。

## English

- **Blueprint library.** Scroll through rotating 3D cards, name and save a selection below its preview, and rename files in the right panel.
- **Community blueprints.** Open the globe menu to search by title or author. Selecting a card centers the grid and details together. Fixed incorrect texture mapping by matching the website’s atlas orientation. The game loads public previews only. Full details open on the website.
- **Chisel guidance.** A 16×16 face view shows differences for vanilla chisels and QP Chisel Tools. Green marks the current brush, white suggests the next stroke, and yellow warns when a stroke could damage correct cells. Aiming across recesses keeps the suggested position stable.
- **Comparison legend.** The lower-right legend follows the material checklist and explains missing blocks, extras, orientation and carving differences for the selected comparison mode and filter.
- **Interface.** Raised the bottom shortcuts to clear game warnings, reduced chat messages and added an AFDIAN support link.

# Buildwright 1.0.6

## 中文

- **工作台重设计**。使用游戏原版控件，将操作集中在顶部图标菜单、快捷按钮和右侧操作栏。按钮增加悬停说明，图标与输入文字样式经过优化。
- **操作与布局**。按 B 打开工作台，按 V 在玩家视角控制和窗口操作之间切换。右侧操作栏自动避让小地图和坐标显示。
- **材料清单**。优化左侧面板的原版背景、进度条、滚动条和物品图标，移除面板中的蓝图名称。材料列表末尾显示缺少的模组 ID，便于查找并安装依赖。
- **模组版本记录**。新采集的 `.vsbp` 蓝图会记录可用的依赖模组版本。缺少依赖时可显示如 `chiseltools@1.17.9` 的信息。旧蓝图或未记录版本的依赖显示模组 ID。
- **木棍模式提示**。调整右下角提示的位置、文字大小和背景样式。
- **模组图标**。客户端和服务端使用游戏中 3×3×3 选区风格的图标，分别标注 CLIENT 和 SERVER。
- **依赖与功能调整**。移除 VSImGui 依赖和游戏内蓝图方块编辑器。蓝图预览、导入、导出和投影功能继续保留。

## English

- **Redesigned workbench.** Native game controls bring actions together in a top icon menu, shortcut buttons and a right-hand panel. Buttons include tooltips, with refined icons and input text.
- **Controls and layout.** Press B to open the workbench and V to switch between player camera control and window interaction. The right-hand panel avoids the minimap and coordinates.
- **Material list.** The left panel uses native backgrounds, progress and scroll controls, with improved item icons. The blueprint name has been removed from the panel. Missing mod IDs appear at the end of the list to help players find dependencies.
- **Mod versions.** Newly captured `.vsbp` blueprints record available dependency versions, allowing entries such as `chiseltools@1.17.9` to be shown. Older blueprints and dependencies without a recorded version show the mod ID.
- **Stick mode hints.** Adjusted the position, text size and background of the lower-right hints.
- **Mod icons.** Client and server icons use the in-game 3×3×3 selection style, with CLIENT and SERVER labels respectively.
- **Dependencies and features.** Removed the VSImGui dependency and in-game blueprint block editor. Blueprint previews, import, export and projection remain available.

# Buildwright 1.0.5

## 中文

- **网站 3D 预览**。在蓝图库、工作台或编辑器中点击「导出文件（轻量 3D 预览）」，即可生成网站可直接读取的文件夹，内含完整蓝图 `.vsbp`、蓝图信息 `preview.json`、三维网格 `preview.mesh` 和材质图片 `atlas-*.png`。图集只收录模型用到的纹理区域，保留透明度，重复区域只存一份。
- **游戏内蓝图编辑器**。从「编辑方块」打开居中的 3D 视图。可以从可搜索的物品栏拖入物品，用横向工具栏添加、替换、删除或旋转方块，调整放置位置，并撤销或重做修改。
- **分层与分组**。支持多选、框选、复制粘贴和嵌套分组。可按 X、Y、Z 轴隐藏单层或限定可见范围，以便编辑内部结构。保存和导出都包含隐藏层。
- **凿刻**。可用原版凿子在蓝图中凿除、补回体素或更换材质。安装 QPTech 的 Chisel Tools 后，还可使用刨子、楔子和仿形器。安装包附有 QPTech 的 MIT 版权声明。
- **草稿保存与导出**。「保存 / 导出」窗口支持备份原文件、点击红色坐标定位问题方块，以及将当前草稿导出为可编辑的 Blockbench 工程（`.bbmodel`）。工程保留分组、可用网格和纹理，缺失模型以命名占位方块表示。

## English

- **Textured website previews.** Choose **Export files (lightweight 3D preview)** in the library, workbench or editor to generate a folder the blueprint site can read directly. It includes the complete `.vsbp`, blueprint information in `preview.json`, geometry in `preview.mesh` and texture images in `atlas-*.png`. The atlases store each used texture region once and preserve transparency.
- **In-game blueprint editor.** Open **Edit blocks** for a centered 3D view. Drag items from the searchable inventory, use the horizontal toolbar to add, replace, delete or rotate blocks, adjust placement, and undo or redo edits.
- **Layers and groups.** Select multiple blocks, box-select, copy and paste, or organize selections into nested groups. Hide individual layers or limit the visible range on the X, Y and Z axes to edit interior details. Saves and exports include hidden layers.
- **Chiseling.** Use the vanilla chisel to carve, add voxels or change materials in a blueprint. Installing QPTech’s Chisel Tools also enables planers, wedges and pantographs. The package includes QPTech’s MIT notice.
- **Draft saves and exports.** The **Save / Export** window backs up the original when saving. Click a red coordinate to locate a problem block, or export the current draft as an editable Blockbench project (`.bbmodel`). The project preserves groups, available meshes and textures, with named placeholders for missing models.
