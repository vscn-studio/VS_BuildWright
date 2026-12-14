# Buildwright 1.0.6

## 中文

- 客户端和服务端图标采用游戏中的 3×3×3 选区，右下角分别标有 CLIENT 和 SERVER。

## English

- Both mod icons show a 3×3×3 in-game selection, with CLIENT or SERVER in the lower-right corner.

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
