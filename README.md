本项目使用AI进行开发
# 自由锻造 · Free Forge

《复古物语》Vintage Story 1.23 的自由锻打武器 mod：不再照着固定配方出剑，而是在武器砧上一锤一锤敲出任意形状的体素刀坯，再走完打磨、装柄、命名、淬火，得到一把外观完全属于你自己的武器。

- modid：`freeforge`
- 当前版本：`0.1.0-beta`
- 目标游戏版本：**1.23.0-pre.2**（运行时 .NET 10）
- 客户端与服务端都需要安装（`Universal` / `requiredOnClient` / `requiredOnServer`）

## 玩法

1. **自由锻造**：在武器砧（`anvil-beakhorn-*`）上锻打，不按 Shift 直接右键取下，得到的就是一块保留你敲出形状的体素胚料。普通铁砧仍然走原版配方，不受影响。
2. **打磨开刃**：胚料冷却到 40℃ 以下后，对着砂轮右键累计 10 次。
3. **组装手柄**：副手持一根木棍，主手持已开刃的胚料，对着空气右键。
4. **命名**：对空气右键弹出输入框，最多 24 字。
5. **淬火**：把胚料烧到对应金属的原版淬火区间（读原版 `metal.json`，铁/陨铁/钢/不锈钢 815~1050℃，其余兜底 500~1050℃），对着水面或装水的桶按住右键，凉透后换成成品。

成品保留了体素外形，伤害、耐久、工具等级按锻造时用的金属分档（铜 → 金银/钢）。

## 外观与姿态

成品在**手持 / 工具架 / 地面 / 书架**四处都显示真实体素外形，风格是原版的 arming 短剑坐标约定（每体素 1/16 格，刀柄在 x 负端）。

每把武器的姿态数值存在**这把武器自己的 `Attributes`** 里，不是全局配置，所以：

- 调这一把不会影响别的锻造武器，也不会动到任何原版物品；
- 新增一把新锻造的武器，默认值就是调好的那一套，不用重调。

### 姿态微调 UI

- 对着工具架 / 地上的武器 / 书架 **ctrl + 右键**打开；
- 调整手持姿态时，对着**空气** ctrl + 右键；
- 也可以按 `P`，或 `/freeforge ui` 兜底；
- X / Y / Z 各两个按钮，每次 ±0.05，界面上不显示数字（要用数字就用调试模式）；

### 调试模式

```
/freeforge debug on      # 打开（off 关闭，不带参数则切换）
/freeforge debug         # 切换
```

打开后每次点 UI 都会把这把武器四个摆放位置的具体数值打到聊天栏，方便记录进代码默认值。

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
| `/freeforge reset` | 清掉手上这一把的姿态数值，回到默认 |
| `/freeforge debug [on\|off]` | 调试模式开关 |
| `/freeforge ui` | 打开姿态调整 UI |

所有写操作都只作用于**手上这一把**或**你正看着的那一格**。

## 安装

把 `freeforge-0.1.0-beta.zip` 放进游戏数据目录的 `Mods`（例如 `%APPDATA%/VintagestoryData/Mods`，或自建的 `E:\复古物语\1.23\Mods`），重启游戏。

## 从源码构建

需要 .NET 10 SDK，以及本地有一份 Vintage Story 1.23 的安装（构建要引用它的 DLL）。

```powershell
pwsh -File build.ps1 -GameDir "D:\Vintagestory" -DataDir "D:\VintagestoryData" -Install
```

- `-GameDir`：游戏安装目录（读 `VintagestoryAPI.dll` / `VintagestoryLib.dll` / `Lib\0Harmony.dll` 等）
- `-DataDir`：数据目录（加 `-Install` 时把包复制进它的 `Mods`）
- 产物：`dist/freeforge-0.1.0-beta.zip`

## 目录结构

```
src/                     C# 源码，一个功能一个 ModSystem
assets/freeforge/        itemtypes 与语言包
build.ps1                编译 + 打包 + 安装
ModConfig/freeforge-weaponpose.json   运行时生成的姿态默认值配置（游戏数据目录下）
```

## 说明与限制

- 物品渲染用的金属贴图**不随 mod 分发**，直接引用原版的 `survival:block/metal/ingot/{metal}`（与原版逐字节一致），避免重复打包原版素材。
- 内部 `Logger` 日志目前仍是中文，不影响游戏内界面。
- 从 0.1 之前（modid 还叫 `mixpack`）的旧存档升级：旧刀会变成未知道具，需新开档或迁移存档内的物品前缀。
- 地面摆放的默认姿态是按实测调的，个别形状的刀坯仍可能需要用 UI 微调几格 0.05。

## 许可

MIT，见 [LICENSE](LICENSE)。

## 致谢

- [Vintage Story](https://www.vintagestory.at/) 与原版 `VSSurvivalMod` —— 本 mod 大量机制（砧、工作物、淬火、摆放、动画）都是顺着原版实现做的。
- Harmony（0Harmony）用于对 `BlockAnvil` / `CollectibleObject` 的最小化挂钩。

---

## English

A free-form forging mod for Vintage Story 1.23. Hammer any shape you like on the weapon anvil, then sharpen it, fit a handle, name it and quench it into a weapon that keeps your exact voxel silhouette on the tool rack, on the ground and on a bookshelf.

- Works in singleplayer and dedicated servers (`Universal`, required on both sides).
- All gameplay logic runs server-side; the client only draws, plays sounds and shows the pose UI.
- Pose values are stored per item stack, so adjusting one weapon never touches other forged weapons or vanilla items.
- Metal textures are referenced from `survival:block/metal/ingot/{metal}` instead of being re-hosted, so this repository is text-only and builds cleanly from a clone.

MIT licensed.
