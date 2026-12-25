# 自由锻造 · Free Forge

《复古物语》Vintage Story 1.23 的自由锻打武器 mod：不再照着固定配方出剑，而是在武器砧上一锤一锤敲出任意形状的体素胚料，再在切割台上划线修型、用砂轮磨掉、淬火、划线开刃，需要时上钢桩砧弯折，最后装手柄、取名，得到一把外观完全属于你自己的武器。

- modid：`freeforge`
- 当前版本：`0.11.1`
- 目标游戏版本：**1.23.0**（构建针对 `1.23.bata-pre.3` 安装，运行时 .NET 10）
- 客户端与服务端都需要安装（`Universal` / `requiredOnClient` / `requiredOnServer`）
- 本项目使用 AI 辅助开发

## 玩法

整个流程按顺序推进，每一步都要求上一步已经完成：

1. **打造**：在武器砧（`anvil-beakhorn-*`）上锻打，不按 Shift 直接右键取下，得到一块保留你敲出形状的体素胚料。普通铁砧仍然走原版配方，不受影响。
2. **回砧再加工**：冷却后的胚料加热后放回空武器砧（Shift+右键或直接右键），在配方选择窗口里选「继续锻造」正常改形，或选「敲薄胚料」「弯折」单独加工；选「继续锻造」不再被强制当成敲薄。
3. **切割台划线修型（淬火前）**：把切割垫（`freeforge:cuttingmat`）右键铺到木桌、大理石桌或陈旧木桌上，桌子变成切割台。胚料放上台面会显示网格辅助线，可用刻刀（`freeforge:carvingknife`）点出多点折线、左键点要保留的那一侧；划线可点在工件外的台面上，一刀只切在所选端点之间。
4. **砂轮磨掉**：手持划好线的胚料对砂轮按住右键，按磨掉的体积计时推进，磨完裁剪后的外形才显示。淬火前可以反复划线修型，没有磨除上限。
5. **淬火**：把胚料烧到对应金属的原版淬火区间（读原版 `metal.json`，铁/陨铁/钢/不锈钢 815~1050℃，其余兜底 500~1050℃），对着水面或装水的桶按住右键，凉透后转成淬火态。
6. **划线开刃（淬火后）**：淬火后再用刻刀划线时，按阶段改画刃线并在第三下选开刃侧；随后对砂轮打磨 10 下，刃口斜面才会显示。没打磨前不能装柄。
7. **钢桩砧弯折（可选）**：副手持钳子、主手持锤子，右键把胚料放上钢桩砧（`freeforge:forgestake`），Shift+右键取回，右键旋转让任一面朝上。锤子 F 键选单里切「移动工件 / 弯折」，弯折模式下左键敲框选处，每 3 下往世界地面方向折 5°，角度存进工件。
8. **装手柄**：副手持一把刀柄（裸柄、裹柄或长柄），主手持淬火并打磨后的胚料，对着空气右键，弹出 3D 预览界面自由选择刀柄套在刀身上的位置，确认后消耗那把刀柄完成组装。
9. **取名成型**：对空气右键弹出输入框，最多 24 字，确认后变成本 mod 的成品武器。

划线画错了：用擦线器（`freeforge:edgeremover`）在切割台上对工件右键，清掉已画的刃线和还没磨掉的修型线，按 Z 可撤回；已经磨好的刀口保留。

成品保留体素外形，伤害、攻速、攻击范围由体素几何与金属共同算出（见下节）。

## 刀柄组装位置

装手柄时弹出的 3D 预览里直接拖动选位，刀柄模型实时跟着动；预览里的刀身就是游戏里旋转、裁切、开刃后的真实外观，与刀柄重叠的那段刀身会隐藏（刀身从刀柄口开始显示）：

- **模型软件式把手**（挂在刀柄口枢轴上，悬停/拖动高亮，带位移吸附）：
  - **轴向箭头**：红 X = 沿刀身长度轴平移、绿 Y = 上下平移、橙 Z = 前后平移；
  - **平面块**：在对应平面内双轴移动；
  - **旋转环**：按住圆环绕该轴旋转刀柄（红 X 滚转 / 绿 Y 偏摆 / 橙 Z 俯仰）；
- **左键拖动刀柄**：在视角平面里整体移动；
- **左键点击或拖动预览区**：按指针落点调刀柄套入深度；
- **右键拖动**旋转视角，**右键单击**复位视角，**滚轮**缩放；
- 面板底部有 `镜像翻转`（上下翻面：绕刀柄长度轴翻 180°，柄尾微弯与端箍偏置换到另一边）与 `确认组装`、`取消` 三个按钮，位置/角度全靠把手拖动（0.05 体素 / 30° 一档吸附）；
- 确认后服务端写入这把武器自己的刀柄位置/偏移/角度，手持、图标、工具架与地面/书架摆放都按该变换显示刀柄，握点锚定在刀柄中点；
- 已装柄的胚料可用 `/handleui` 重新打开面板调整（不再消耗刀柄）。

## 刀柄

- **合成**：小刀 + 支撑梁无序合成，产出对应木种的武士刀柄（小刀不消耗，木种跟着支撑梁走：橡木支撑梁 → 橡木刀柄，依此类推）。
- **三种柄**：`handle-katana`（日本刀柄，裸柄 / 裹柄）、`handle-long`（1 格长柄）、`handle-long2`（1.5 格加长柄），各木种一套；装柄流程与 3D 预览共用，装的是哪把就记哪把的模型与数值增益。
- **裸柄与裹柄**：合成出来是裸柄；副手持裸柄、主手持任意颜色布料按住右键 1.5 秒，缠成同布色的裹柄，消耗一份布料。缠布期间显示游戏内置的白色进度条。
- **安装**：副手放刀柄、主手持淬火并打磨后的胚料，装柄时消耗的是副手那把刀柄，裸柄与裹柄都能装；装上去的外观跟着刀柄状态走（裸柄只显示柄体，裹柄显示缠布外观）。
- **属性增益接口**：刀柄和以后的刀柄配件都可以增益成品武器——物品定义里写
  `attributes.handleBonus: { "powerMul": 1.0, "rangeAdd": 0, "animMul": 1.0, "durabilityMul": 1.0 }`，
  或实现 `IHandleBonusProvider` 并用 `HandleBonusApi.Register` 登记；木种与布色的基础加成表是 `HandleBonusApi.WoodTable` / `WrapTable` / `WrappedBase`。这几张表当前为空，装任何刀柄都不会改变数值。
- 武器面板会多一行「刀柄：裸柄 / 缠布刀柄」。

## 切割台

切割台是淬火前后共用的一台划线工位，靠**淬火阶段自动分流**：淬火前划的是修型线，淬火后划的是刃线。

- **搭台**：切割垫右键木桌 / 大理石桌 / 陈旧木桌 → 桌子变成切割台；空手右键切割台可取回切割垫。
- **放工件**：胚料放上台面后显示网格辅助线，可拖动、旋转工件让任一面朝上。
- **刻刀划线**：右键逐点画折线（柳叶刀方式），左键点要保留的那一侧确认；坐标按 1/64 子格；所有点（含第一点）都能点在工件外的台面上；一刀只在所选两个端点之间切，不顺着刀口线延长把两头削掉；Z 撤销一步。
- **修型（淬火前）**：划过的刀口在工件表面以橙线标出；手持工件对砂轮按住右键，按磨掉的体积计时磨完（`refine.grindSecondsPerSubcell`，默认 0.03 秒/子格）。淬火前可反复修型，没有磨除上限。
- **开刃（淬火后）**：划线改为刃线，确认时选开刃侧；支持多条刃线（双刃两侧各一条）与多点折线，坡面等宽、拐角斜接，衔接无阶梯。淬火后外形锁定，只能改刃面。
- **擦线器**：在切割台上对工件右键，清掉已画的全部刃线（含磨到一半、已磨完的）与还没磨掉的修型切割线，Z 可撤回；已经磨好的刀口保留。
- 弯折过的工件划线时按弯折分区还原坐标，预览与磨出来的实际形状一致。

## 钢桩砧（弯折台）

- 方块 `freeforge:forgestake`，外观沿用原版钢桩砧，创造模式物品栏直接获取（暂无合成表）。
- 副手持钳子、主手持锤子；右键把胚料放上砧，Shift+右键取回，右键旋转可让工件任一面朝上。
- 锤子 F 键选单新增「移动工件 / 弯折」：移动模式按住左键四向拖动工件，松开后吸附到砧上固定框选位置；弯折模式左键敲框选处，**每 3 下往世界地面方向折 5°**，平放 / 翻面 / 侧立都朝地面折。
- 工件随温度烧红，折线用原版线框标出；角度存进工件自身，退出重进不丢。`/freeforge bend` 查看状态，`bend clear` 退回直料。

## 外观、姿态与数值

成品在**手持 / 工具架 / 地面 / 书架 / 陈列方块**各处都显示与手持一致的 GPU 网格（风格是原版的 arming 短剑坐标约定，每体素 1/16 格，刀柄在 x 负端），不再走原版地形网格化。

- 外观有两种模式：`smooth`（平滑等值面）/ `voxel`（方块外观），单把切换用 `/freeforge geom smooth|voxel`。
- 手持 / 图标 / 摆放共用同一条网格装配链，缓存键计入几何修订号、刀口签名、刃口签名、镜像、敲薄厚度与刀柄签名，改完自动重建。
- 姿态与镜像存在**这把武器自己的 `Attributes`** 里，调一把不影响别的锻造武器，也不动任何原版物品；手持、工具架、地面三套默认姿态随模组内置，新玩家首次进游戏即可套用。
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
| `/freeforge hand x y z` | 手持偏移 |
| `/freeforge handrot x y z` | 手持旋转 |
| `/freeforge handflip` | 手持翻刃口朝向到另一面 |
| `/freeforge posedef` | 把当前手持、工具架、地面三套姿态一起存成新物品的默认值 |
| `/freeforge rack x y z 缩放` | 工具架姿态 |
| `/freeforge ground x y z 枢轴x` | 地面姿态 |
| `/freeforge shelf x y z` | 书架姿态 |
| `/freeforge gui [x y z 缩放]` | 本机物品栏图标位置与大小（不带参数=打印当前值） |
| `/freeforge pose` | 查看当前默认值与手上这把的摆放姿态 |
| `/freeforge reset` | 清掉手上这一把的姿态数值，回到默认 |
| `/freeforge ui` | 打开姿态调整 UI |
| `/freeforge debug [on\|off]` | 调试模式开关 |
| `/freeforge stats` | 打印手上这把的长度、体积、宽厚、金属、范围、伤害、攻速 |
| `/freeforge recalc` | 按当前数值表重算手上这把并覆盖旧快照 |
| `/freeforge refine [points]` | 打印这套料的网格尺寸、体积与剩余可磨量；带 points 可直接提交一条折线 |
| `/freeforge geom [smooth\|voxel]` | 查看/切换几何外观模式（胚料与成品都有效） |
| `/freeforge mask` | 导出手上这件的体素轮廓与精修掩码到文本，方便核对形状 |
| `/freeforge edge [键 值]` | 查看 / 就地调刃口参数；`edge save` 写进本机配置 |
| `/freeforge anim [名称]` | 查看 / 切换挥砍动作组 |
| `/freeforge bend [clear]` | 查看弯折分区 / 角度 / 待锻打队列；`clear` 退回直料 |
| `/freeforgeobj` | 把手上的胚料 / 武器导出成 .obj |
| `/handleui` | 打开刀柄组装位置 3D 预览（已装柄胚料可重新调整） |

所有写操作都只作用于**手上这一把**或**你正看着的那一格**。

## 安装

把 `freeforge-0.11.1.zip` 放进游戏数据目录的 `Mods`（例如 `%APPDATA%/VintagestoryData/Mods`，或自建的 `E:\复古物语\1.23\Mods`），重启游戏。仓库只放源码，不附带发布包。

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
src/                      C# 源码，52 个文件，一个功能一个 ModSystem
assets/freeforge/         itemtypes、blocktypes、lang、config、recipes、shapes、textures
docs/                     开发文档（交接说明、功能清单、开发方向报告、代码结构优化与重大bug汇总、
                          待测试清单、踩坑记录）
docs/history/             历史资料（0.6.47 / 0.7.15 清理清单、旧待测试清单、发版清单、
                          未反编译源码说明，只读留档）
modinfo.json              mod 元信息（modid、版本、side）
Freeforge.csproj          工程（GameDir 可覆盖，只编译 src/**）
global.json               .NET SDK 版本钉（10.0.404）
build.ps1                 编译 + 打包到 dist/，-Install 装进数据目录 Mods
                          ——以下为本地目录，已被 .gitignore 排除，不随仓库分发——
bin/ obj/                 编译中间产物
dist/                     打包产物 freeforge-{version}.zip
wip/ 备份/ 归档/          本地实验、备份与历史归档
model/                    Blockbench 模型源文件与生成脚本
```

## 说明与限制

- 物品渲染用的金属贴图**不随 mod 分发**，直接引用原版的 `game:block/metal/ingot/{metal}`（与原版逐字节一致）。
- 修型打磨按磨除体积计时（`refine.grindSecondsPerSubcell`，默认 0.03 秒/子格）；淬火后开刃仍是固定打磨 10 下（`ForgeDemo.GrindHits`，硬编码）。
- 钢桩砧（弯折台）暂无合成表，只能从创造模式物品栏获取。
- 刀柄有三种柄（日本刀柄 / 1 格长柄 / 1.5 格加长柄），但暂无刀柄配件（护手、配重等）与单双手分类。
- 刀柄数值增益表（`HandleBonusApi.WoodTable` / `WrapTable` / `WrappedBase`）当前为空，装任何刀柄都不改变数值。
- 内部日志仍是中文，不影响游戏内界面。
- 从 0.1 之前（modid 还叫 `mixpack`）的旧存档升级：旧刀会变成未知道具，需新开档或迁移存档内的物品前缀。
- 地面 / 工具架默认姿态已内置并可直接套用，个别形状的刀坯仍可能需要用 UI 微调几格 0.05。
- `/freeforge posedef` 只写入当前机器的 `ModConfig/freeforge-weaponpose.json`；要让所有新玩家继承，需把数值固化进代码常量后重新构建。

## 交接

后续接手请看 `docs/交接说明.md`（模块地图、数据流、坑清单、阅读顺序）、`docs/功能清单.md` 与 `docs/开发方向报告.md`（待办与计划）、`docs/代码结构优化与重大bug汇总.md`（未修问题台账）、`docs/待测试清单.md`（回归用例）；`docs/history/` 下的旧清理清单、发版清单为历史资料。

## 许可

MIT，见 [LICENSE](LICENSE)。

## 致谢

- [Vintage Story](https://www.vintagestory.at/) 与原版 `VSSurvivalMod` —— 本 mod 大量机制（砧、工作物、淬火、摆放、动画、工具架）都是顺着原版实现做的。
- Harmony（0Harmony）用于对 `BlockAnvil` / `CollectibleObject` 的最小化挂钩。

---

## English

A free-form forging mod for Vintage Story 1.23. Hammer any shape you like on the weapon anvil, put the billet back to continue forging, thinning or bending, draw the silhouette with a carving knife on the cutting table and grind it away, quench, draw the edge line and grind the bevel in, bend the blade on the stake anvil when you need to, then fit a handle in a 3D preview and name it into a weapon that keeps your exact voxel silhouette on the tool rack, on the ground, on a bookshelf and in displays.

- Damage, attack speed and attack range are derived from the voxel geometry and the metal used.
- Works in singleplayer and dedicated servers (`Universal`, required on both sides). All gameplay logic runs server-side; the client only draws, plays sounds and shows the panels.
- Pose and mirror values are stored per item stack, so adjusting one weapon never touches other forged weapons or vanilla items; the default poses are built into the mod for first-time players.
- Placed weapons, tool racks, bookshelves and displays reuse the same GPU mesh as the held weapon.
- Metal textures are referenced from `game:block/metal/ingot/{metal}` instead of being re-hosted, so this repository is text-only and builds cleanly from a clone.
- Grinding a drawn outline is timed by the removed volume; the post-quench edge grind is a fixed 10 hits.

MIT licensed.
