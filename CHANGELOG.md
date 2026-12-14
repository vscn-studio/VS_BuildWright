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
