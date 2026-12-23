本项目使用AI进行开发
# 自由锻造 · Free Forge

《复古物语》Vintage Story 1.23 的自由锻打武器 mod：不再照着固定配方出剑，而是在武器砧上一锤一锤敲出任意形状的体素胚料，再走完精修外形 → 开刃打磨 → 淬火 → 装手柄 → 取名，得到一把外观完全属于你自己的武器。

- modid：`freeforge`
- 当前版本：`0.7.15`
- 目标游戏版本：**1.23.0-pre.2**（运行时 .NET 10）
- 客户端与服务端都需要安装（`Universal` / `requiredOnClient` / `requiredOnServer`）

## 玩法

整个流程按顺序推进，每一步都要求上一步已经完成：

1. **打造**：在武器砧（`anvil-beakhorn-*`）上锻打，不按 Shift 直接右键取下，得到的就是一块保留你敲出形状的体素胚料。普通铁砧仍然走原版配方，不受影响。
2. **冷却**：胚料要降到 40℃ 以下才能动外形。
3. **精修外形**：打开精修面板，画线把轮廓外的料磨掉，把方块胚料修成刀形。
4. **开刃打磨**：对着砂轮右键累计 10 次。
5. **淬火**：把胚料烧到对应金属的原版淬火区间（读原版 `metal.json`，铁/陨铁/钢/不锈钢 815~1050℃，其余兜底 500~1050℃），对着水面或装水的桶按住右键，凉透后转成淬火态。
6. **装手柄**：副手持一根木棍，主手持已淬火的胚料，对着空气右键，弹出 3D 预览界面自由选择刀柄套在刀身上的位置，确认后消耗一根木棍完成组装。
7. **取名成型**：对空气右键弹出输入框，最多 24 字，确认后变成本 mod 的成品武器。

成品保留体素外形，伤害、攻速、攻击范围由体素几何与金属共同算出（见下节）。

## 刀柄组装位置

装手柄时弹出的 3D 预览里直接拖动选位，刀柄模型实时跟着动；预览里的刀身就是游戏里旋转、裁切、开刃后的真实外观，与刀柄重叠的那段刀身会隐藏（刀身从刀柄口开始显示）：

- **模型软件式把手**（挂在刀柄口枢轴上，悬停/拖动高亮，风格与精修面板的弯折把手一致）：
  - **轴向箭头**：红 X = 沿刀身长度轴平移、绿 Y = 上下平移、橙 Z = 前后平移；
  - **平面块**：在对应平面内双轴移动；
  - **旋转环**：按住圆环绕该轴旋转刀柄（红 X 滚转 / 绿 Y 偏摆 / 橙 Z 俯仰）；
- **左键拖动刀柄**：在视角平面里整体移动；
- **左键点击或拖动预览区**：按指针落点调刀柄套入深度；
- **右键拖动**旋转视角，**右键单击**复位视角，**滚轮**缩放；
- 面板底部有 `镜像翻转`（上下翻面：绕刀柄长度轴翻 180°，柄尾微弯与端箍偏置换到另一边）与 `确认组装`、`取消` 三个按钮，位置/角度全靠把手拖动（0.05 体素 / 30° 一档吸附）；
- 确认后服务端写入这把武器自己的刀柄位置/偏移/角度，手持、图标、工具架与地面/书架摆放都按该变换显示刀柄，握点锚定在刀柄中点；
- 已装柄的胚料可用 `/handleui` 重新打开面板调整（不再消耗木棍）。

## 精修面板

俯视角的 1/64 子格视图，用鼠标直接在线上下刀：

- 热键打开，默认**反斜杠**键（中文标点即「、」），可在控制设置里改键；也可用 `/refineui`。
- **选中两点自动成线，三点画弧**，四点以上连成穿过各点的平滑曲线。
- **磨掉哪一侧跟着鼠标走**：鼠标停在线哪边就磨哪边，切边的同时预览把该侧隐藏掉。
- **右键裁切**提交这一刀；Backspace 撤回上一个点，Esc 直接关闭。
- **精细模式**：面板下方居中的按钮，按下后改成逐格点选——点一下去掉一格，再点一下取消；关掉按钮就回到划线裁剪。
- 线外不做体素擦除，外形由画下的刀口连续算出，边线是顺的、不是台阶；每次下刀的曲线都会记录，多次修型后轮廓仍然连续。
- 跟刀身断开的悬空碎块自动剔除；面板按刀口弧线连续裁剪显示，第二次打开看到的是磨完的轮廓。
- **磨除额度按百分比提示**，超上限时在屏幕正中弹出红字，这一刀作废，不会刷聊天栏。

## 外观、姿态与数值

成品在**手持 / 工具架 / 地面 / 书架**四处都显示真实体素外形，风格是原版的 arming 短剑坐标约定（每体素 1/16 格，刀柄在 x 负端）。

- 外观有两种模式：`smooth`（平滑等值面）/ `voxel`（方块外观，默认），单把切换用 `/freeforge geom smooth|voxel`。
- 手持 / 图标 / 工具架 / 地面 / 书架走同一条网格装配链，缓存键计入几何修订号与刀口签名，改完自动重建。
- 姿态数值存在**这把武器自己的 `Attributes`** 里，调一把不影响别的锻造武器，也不动任何原版物品。
- 攻击范围 `1.0 + 0.0625 × 长度`（夹 1.2~3.6 格）；基础伤害与攻速按体积、宽厚、金属算出；数值表在 `assets/freeforge/config/weaponbalance.json`，可在 `ModConfig/freeforge-weaponbalance.json` 里只写要改的键做本机覆盖。

### 姿态微调 UI

- 对着工具架 / 地上的武器 / 书架 **ctrl + 右键**打开；
- 调整手持姿态时，对着**空气** ctrl + 右键；
- 也可以按 `P`，或 `/freeforge ui` 兜底；
- X / Y / Z 各两个按钮，每次 ±0.05；
- 手持姿态面板在 X、Y 行右侧各有一个 `左右镜像`、`上下镜像` 按钮，点击即切换并在手持模型上立即生效，只记在这一把武器上。

## 命令

| 命令 | 作用 |
| --- | --- |
| `/freeforge` | 查看运行状态与已启用功能 |
| `/freeforge flip` | 翻转手上这一把的刀柄端 |
| `/freeforge size 0.6` | 手上这一把的尺寸，1.0 约等于原版短剑长度 |
| `/freeforge hand x y z` | 手上这一把的手持偏移 |
| `/freeforge rack x y z 缩放` | 工具架姿态 |
| `/freeforge ground x y z 枢轴x` | 地面姿态 |
| `/freeforge shelf x y z` | 书架姿态 |
| `/freeforge gui x y z 缩放` | 物品栏图标位置（不带参数=打印当前值） |
| `/freeforge pose` | 查看当前默认值与手上这把的四个摆放姿态 |
| `/freeforge geom [smooth\|voxel]` | 查看/切换几何外观模式（胚料与成品都有效） |
| `/freeforge stats` | 打印手上这把的长度、体积、宽厚、金属、范围、伤害、攻速 |
| `/freeforge recalc` | 按当前数值表重算手上这把并覆盖旧快照 |
| `/freeforge refine` | 打印这套料的网格尺寸、体积与剩余可磨量；带参数可直接提交一条折线 |
| `/freeforge reset` | 清掉手上这一把的姿态数值，回到默认 |
| `/freeforge debug [on\|off]` | 调试模式开关 |
| `/freeforge ui` | 打开姿态调整 UI |
| `/refineui` | 打开精修面板（与反斜杠热键等价） |
| `/handleui` | 打开刀柄组装位置 3D 预览（已装柄胚料可重新调整） |

所有写操作都只作用于**手上这一把**或**你正看着的那一格**。

## 安装

把 `freeforge-0.7.15.zip` 放进游戏数据目录的 `Mods`（例如 `%APPDATA%/VintagestoryData/Mods`，或自建的 `E:\复古物语\1.23\Mods`），重启游戏。仓库只放源码，发布包在 Releases 之外另行分发。

## 从源码构建

需要 .NET 10 SDK（`global.json` 钉在 10.0.404），以及本地有一份 Vintage Story 1.23 的安装（构建要引用它的 DLL）。

```powershell
pwsh -File build.ps1 -GameDir "D:\Vintagestory" -DataDir "D:\VintagestoryData" -Install
```

- `-GameDir`：游戏安装目录（读 `VintagestoryAPI.dll` / `VintagestoryLib.dll` / `Lib\0Harmony.dll` 等）
- `-DataDir`：数据目录（加 `-Install` 时把包复制进它的 `Mods`）
- 产物：`dist/freeforge-{version}.zip`

## 目录结构

```
src/                     C# 源码，一个功能一个 ModSystem
assets/freeforge/        itemtypes、lang、config、recipes
global.json              .NET SDK 版本钉
build.ps1                编译 + 打包 + 安装
ModConfig/freeforge-weaponbalance.json   本机数值覆盖（游戏数据目录下，可不存在）
```

## 说明与限制

- 物品渲染用的金属贴图**不随 mod 分发**，直接引用原版的 `survival:block/metal/ingot/{metal}`（与原版逐字节一致）。
- 精修阶段只管外形轮廓，刃口斜面留给后面的开刃系统；打磨阶段目前仍是固定 10 次。
- 内部日志仍是中文，不影响游戏内界面。
- 从 0.1 之前（modid 还叫 `mixpack`）的旧存档升级：旧刀会变成未知道具，需新开档或迁移存档内的物品前缀。
- 地面摆放的默认姿态是按实测调的，个别形状的刀坯仍可能需要用 UI 微调几格 0.05。

## 交接

后续接手请看 `交接说明.md`（模块地图、数据流、坑清单、阅读顺序）与 `代码清理清单-0.7.15.md`。

## 许可

MIT，见 [LICENSE](LICENSE)。

## 致谢

- [Vintage Story](https://www.vintagestory.at/) 与原版 `VSSurvivalMod` —— 本 mod 大量机制（砧、工作物、淬火、摆放、动画、工具架）都是顺着原版实现做的。
- Harmony（0Harmony）用于对 `BlockAnvil` / `CollectibleObject` 的最小化挂钩。

---

## English

A free-form forging mod for Vintage Story 1.23. Hammer any shape you like on the weapon anvil, refine the silhouette in a top-down panel, then sharpen it, quench it, fit a handle and name it into a weapon that keeps your exact voxel silhouette on the tool rack, on the ground and on a bookshelf.

- Damage, attack speed and attack range are derived from the voxel geometry and the metal used.
- Works in singleplayer and dedicated servers (`Universal`, required on both sides). All gameplay logic runs server-side; the client only draws, plays sounds and shows the panels.
- Pose values are stored per item stack, so adjusting one weapon never touches other forged weapons or vanilla items.
- Metal textures are referenced from `survival:block/metal/ingot/{metal}` instead of being re-hosted, so this repository is text-only and builds cleanly from a clone.

MIT licensed.
