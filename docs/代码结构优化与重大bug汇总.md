# 代码结构优化与重大 bug 汇总

基线：v0.9.10（commit `1650636`）审查 → 分批修复至 v0.9.16（commit `49e1714`）。
范围：`src/` 37 个文件 24489 行 + `assets/freeforge/` 全部配置 + 启动日志。
本文只记录**尚未修**的问题；已修部分见第一节、第二节里标「已修」的条目、以及 0.9.16 攻速档案与 CHANGELOG。

---

## 一、已在 0.9.11 修复（P0）

| 问题 | 位置 | 说明 |
|---|---|---|
| `/freeforgeobj`、`/handleui` 命令永远不可用 | `CoreModSystem` / `ForgeDemoClient` | 聊天指令只认服务端注册；改为服务端注册 + 发消息让客户端执行 |
| 坯料/生坯/成品贴图域写错 | `rawweapon.json`、`workitem-billet.json`、`weapon.json` | `survival:` 在 1.23 解析不到（启动 192 条警告、24 种金属），改 `game:` |
| 缠布刀柄不在创造物品栏 | `handle-katana-wrapped.json` | 补 `creativeinventory` |
| 重算刀柄增益会清空配件加成 | `HandleBonus.Refresh` | 改为按 `ffHandlePartBonus` 快照补回 |
| `states` 在 `loadFromProperties` 组里不生效 | 5 个 itemtype | VS 不按它过滤（日志证明 24 种金属全部生成），删掉这行无效配置 |

---

## 二、待修的重大问题（P1，会影响实际游玩）

### 1. 挥砍状态按 EntityId 累积，永不清理（已修，0.9.16）
原问题：`swings` 字典只增不减，EntityId 会被复用，新实体继承上一任的挥砍状态，第一次挥砍的 Before 快照是错的。
已修：状态条目带实体弱引用，取用时校验「同一个实体实例」才算命中，ID 被复用则重建；每 256 次未命中顺带清扫死条目。

### 2. 命中冻结参数改的是共享的原版行为实例（已修，0.9.16）
原问题：`ScaleHitFreeze` 用反射写 `CollectibleBehavior` 实例的 `HitFreezeMs`，而该实例是物品模板级单例，同 code 的所有物品共用。
已修：原值改成按 behavior 实例各记一份（模板数有限，字典不会涨），每攻击步按当前这把刀的倍率重算并写回，下限 30ms；不再在收招时写回原值。
**遗留风险**：`HitFreezeMs` 本身仍是共享字段，同屏两把倍率不同的同款武器时，谁最后挥谁的手感生效（每步重算能纠回，但同帧多目标未验证）。要彻底干净得改成复制 behavior 实例，属于 P2。

---

## 二之二、0.9.16 连段攻速档案（已修，供以后复发时对照）

**症状**：高攻速匕首连点三段，第 2、3 刀明显变慢；低攻速武器感觉正常。
**用户定义**：攻速 = 动画播放速度，倍速越高越快。

**三次失败尝试（别重走）**
1. 收招时把 `HitFreezeMs` 写回原值 → 原版只在连段第一刀调 `OnHeldAttackStart`，写回等于让第 2、3 刀冻结回到 150ms，更慢。
2. 改成每步重算冻结 + 用 `ConditionalWeakTable` 存挥砍状态 → 症状一模一样（`.NET` 的 CWT 是 ephemeron，键活着值就活着，根本不是"值被收走"）。
3. 回退成 `Dictionary<long, SwingState>` + 弱引用校验 → 症状仍然一模一样，说明状态存储压根不是病灶。

**决定性证据**（`client-main.log`，诊断日志）
把那次挥砍里所有被改过速度的动画名去重，只剩一条：`weaponready-fp`，基准 0.5 → 写 1.757。
即：**真正的攻击动画从来没被我们抓住过**，一直在加速的是"持械待命姿势"。以前觉得三段都很快，很大程度是靠待命姿势被提速把节奏撑起来的。

**真正的机制（反编译 `PlayerAnimationManager` 得到）**
- 原版有 `public string lastRunningHeldHitAnimation`，专门记"当前正在跑的攻击动画"的元代码。
- 原版自己的 `StartHeldHitAnim(animCode, speedMultiplier)` → `ApplyHeldHitAnimationSpeedMultiplier(animCode, mul)` 就是顺着它找速度的：
  `实体属性.AnimationsByMetaCode[码-fp 或 码]` → `ActiveAnimationsByAnimCode[meta.Animation]` → `AnimationSpeed *= mul`。
- 所以攻击动画的 key 是**形状动画名**（`meta.Animation`），跟我们原来在 `ActiveAnimationsByAnimCode` 里看到的元代码不是一回事，靠猜必然抓偏。

**现在的做法**（`ItemForgedWeapon.ScaleRunningHitAnim`）
读 `lastRunningHeldHitAnimation` → 依次找 `码-fp`、`码` 拿到 `AnimationMetaData` → 取 `ActiveAnimationsByAnimCode[meta.Animation]` → 按「原值 × 倍率」写 `AnimationSpeed`；原值按动画码只拍一次快照，不会越乘越大。起手时（base 之后）改一次，攻击步每步再重算，连段后两刀同样生效。旧的通用提速 `ApplySwingSpeed` 已停用（会和新方案抢同一个字段，且抓的是待命姿势）。

**教训**
- 不要从 `ActiveAnimationsByAnimCode` 里猜哪条是挥砍；要提速就跟 `lastRunningHeldHitAnimation`。
- 手感问题必须先拿到"到底改了哪条动画"的日志证据再改代码，否则三次都白改。
- 诊断开关保留在 `ItemForgedWeapon.diagLeft`，默认 0（正式包不刷日志），排查时改 40 即可拿到每刀记录。

**遗留风险**：写的是实体模板共享的 `AnimationMetaData.AnimationSpeed`，单机单人无影响；多人同屏、或同时拿两种不同倍率武器时可能互相覆盖（每步重算基本能纠回）。要彻底隔离需要给玩家侧动画做独立副本，属 P2。

### 3. `/freeforge reset` 清不干净（已修）
`CoreModSystem` 的 `PoseAttrs` 漏了 `GroundRotX/Y/Z`、`PivotX/Y/Z`、`HandFlipX/Y`。
**后果**：玩家 reset 之后地面旋转和枢轴还是旧的，看起来像命令没生效。

### 4. 书架姿态串用了武器架的配置（已修，0.9.17）
`ItemForgedWeapon.PoseTransform` 的 shelf 分支对长武器读的是 `RackLongX/Y/Z`（武器架专用刻度）。书架和武器架被绑成一套。
**修法**：给书架加独立的 `ShelfLong*`，或明确写注释说明两者共用是有意的。

### 5. 刀柄网格缓存键漏了一个输入（已修）
`HandleGeometry.RawSigOf` 只有 6 个位移量 + `IsWrapped`，但 `BuildMesh` 的显示条件是 `!HasHandleData(stack) || IsWrapped(stack)`。老存档（无柄数据）与「装了裸柄」签名同为 `w0`，X 又恰好是默认值时就撞键，布层该消失却刷不掉。
**修法**：`HasHandleData` 也进键。

### 6. 刀柄网格没有写贴图页索引（复核为非 bug，0.9.17）
原判断错了：1.23 的 `MeshData.AddTextureId(atlasId)` 内部就是 `TextureIndices[TextureIndicesCount++] = getTextureIndex(atlasId)`，一次调用等于给一个面写贴图页；`HandleGeometry.cs:604` 每面都调了它。合并网格走 `MeshData.AddMeshData` → `addMeshDataEtc()`，同样按 `sourceMesh.TextureIndices` 逐面重新 `AddTextureId` 映射。ctor 的 `new byte[vertices/4]` 容量也刚好够每面一条。**结论：无需改动，多页图集下也是对的。**

### 7. `OnSectionMessage` 靠取模猜数据长度
用 `count%8==0 ? 8 : count%7==0 ? 7 : 5` 反推 stride。协议没有长度前缀、没有版本号，客户端一改就静默错位。
**修法**：消息里显式带 stride 或分段长度。

### 8. 每锤一次都在为拼日志做三遍大计算（已修）
`ForgeDemo` 打日志处的参数里现算 `WeaponRefine.LoadCuts(...)`、`LoadMask(...)`、`Pack(...)`。日志级别过滤发生在参数求值之后，等于每锤白算三遍。
**修法**：先判 `Logger` 级别，或只在调试开关打开时计算。

### 9. 刀柄两件都缺第一人称手持变换（复核为非 bug，0.9.17）
原判断是想当然。原版同类的长条物品 `survival:itemtypes/resource/stick.json` 也只有 `tpHandTransform`，一个 `fpHandTransform` 都没写；刀柄两件的 `tpHandTransform` 本来就是照木棍抄的（含 shape 内部 rotationY），配置结构跟原版一致。原版能正常拿在手里，说明引擎对缺省 `fpHandTransform` 有合理回退，不需要我们补一套凭猜的数值。**结论：不动，别给刀柄塞没验证过的 fp 变换。**

### 10. `edgeproxy` 引用了不存在的形状（已修）
启动日志：`Did not find required shape freeforge:shapes/block/basic/invisible.json anywhere. (defined in Shape for block freeforge:edgeproxy)`。它靠这个代理方块取图集坐标，目前只退化成空形状，但每次启动都报。

### 11. 淬火时可能丢弯折队列（待实测复核）
`ForgeDemo.CreateWeapon` 的属性拷贝是白名单，里面没有 `WeaponBends` 的待锻打队列键。坯料上还没锻完的弯折，淬火后可能丢失。**需实测确认**。

### 12. 精修同步整包推送
`RefineSyncMessage` 直接推整棵属性树字节（含体素 + 掩码 + 折线），单次可能几十 KB。频繁提交会放大带宽。

### 13. 16 处空 catch
集中在反射兼容层（`AnvilLongWorkspace`、`ForgeBilletRender`、`PlacedWeaponRenderer`）与界面贴图回退。其中 `GuiDialogHandle` 的贴图 catch 曾经把贴图域错误藏了很久。
**修法**：至少留 `Logger.Debug`。

---

## 三、结构优化（P2，改动面大，必须分步验证）

### 1. 两个 3D 预览器是复制粘贴，且已开始分叉
`GuiDialogRefine`（4950 行）与 `GuiDialogHandle`（1402 行）有 **10 个完全同名的方法**：`Project`、`PlotDepth`、`Tri`、`ScreenRay`、`DrawGizmo`、`DiscBuf`、`TriBuf`、`ScreenToBuf`、`Rebuild`、`OnTitleBarClose`，逐字相同的 10 行代码窗口 32 处。
已经开始分叉的证据：同样是三角形填充退化阈值，3D 路径 `GuiDialogRefine:3163` 用 `1e-5f`，缓冲路径 `GuiDialogHandle:792` 的 `TriBuf` 用 `1e-4f`。
**建议**：抽 `Preview3D`（相机 + z-buffer + 面光栅 + gizmo + 截图纹理），两个面板只保留布局与事件。这是「改一个界面另一个不对」的物理原因，优先级最高。

### 2. `GuiDialogRefine.cs` 4950 行一件事干四件
布局、撤销/笔刷状态、软件光栅器、提交校验全在一个类。建议拆：面板 / 预览 / 编辑状态 / 提交。

### 3. `WeaponGeometry.cs` 3449 行是几何总仓
Packed、Mask2D、布局、方块发射、平滑发射、图集、缓存都在一个类。建议按 `Pack` / `Mask` / `EmitCube` / `EmitSmooth` 拆文件，逻辑不动只挪位置。

### 4. 三套裁剪实现并存
`PlaneClip`（internal）、`PlaneCut`（public）、`EdgeBevel` 里自带的 `ClipPoly`/`ClipBox`/`NewBoxFaces`。建议合并到一套，保留已验证的边界行为。

### 5. 37 个文件全在扁平目录
建议分层：`Core/`（入口、命令、网络）、`Geometry/`、`Weapon/`、`Handle/`、`UI/`、`Patches/`。

### 6. 命令表混在 `CoreModSystem.StartServerSide`
800 行文件里 140 行是命令树，建议抽 `Commands.cs`。

### 7. 网格缓存键是 14 段字符串拼接
`WeaponMeshBuilder.Key()` 用 `string.Format` 乱序占位拼 14 段，且每帧 `OnBeforeRender` 都重算 `StrokeSig` 与 `RawSigOf`（字符串 + FNV），格子里的武器一多就有 GC 压力。
**建议**：改成结构化 `MeshKey`（记录 + Equals/GetHashCode），并把签名缓存在属性里。

### 8. 静态可变状态偏多
`CoreModSystem.LoadedFeatures`、`Diag.seen`、`GuiDialogRefine.undoStack/redoStack`（static，每次打开都 Clear，没必要静态）、`MetalQuenchTable.Temps`、`PlacedWeaponRenderer.placed`、`WeaponPose.tongApplied`、`SwingAnimationSets.All/ById`。除注册表类（`HandleBonusApi` 的表、`providers`）外，其余建议挂到对应实例或实体上。

---

## 四、死代码清理（约 250 行）

| 位置 | 情况 |
|---|---|
| `ForgeDemo.OnThinStart`（178 行）+ `OpenThinPickerMessage` + `GuiDialogThinPick.cs`（73 行） | 零调用点。0.9.9 改成配方选项后整条链已死 |
| `ItemForgedWeapon.Bounds` / `EndWeight` | 与 `WeaponGeometry` 同名实现重复，且无调用点（约 45 行） |
| `ForgeDemoClient` 里的 `refineui` / `handleui` 客户端注册 | 已在 0.9.11 移除 |
| `WeaponMeshBuilder.skipAnims` | `"sleep"` 写了两遍 |
| `modinfo.json` 的 `description` | 被 `CoreModSystem.LocalizeModInfo` 用硬编码覆盖，改 json 不生效；文案还停在「组装手柄」，没提刀柄/敲薄/弯折 |

---

## 五、工程与资产

### 1. 零测试，几何核心全靠肉眼验收
`PlaneCut`、`EdgeBevel`、`WeaponFormulas`、`HandleGeometry`、`WeaponGeometry.Pack` 都是纯函数，最适合做不依赖游戏的用例。建议先补 5 条：
- 给定体素 → 面数 / 包围盒
- 刃线折线 → 刃面法线朝向
- 装柄裁切 → 被隐藏的刀身体素数量
- 敲薄 / 弯折 → 体素总数守恒
- 缓存键 → 同输入必须同键、不同输入必须不同键

### 2. 刀柄 140 个方块的数据不可复现
`HandleGeometry` 文件头写明数据来自 `wip/handle_v2_gen/日本刀柄.bbmodel`，但 `wip/` 被 gitignore。以后调模型，版本库里既没有源模型也没有生成脚本。
**建议**：把 bbmodel 与生成脚本挪到 `tools/handle_v2_gen/` 并纳入版本库。

### 3. 仓库根目录堆积 10 个过程文档
`踩坑记录`、`代码清理清单`×2、`待测试清单`×2、`发版清单`、`功能清单`、`交接说明`、`开发方向报告`、`未反编译源码说明`，其中「待测试清单-0.6.49-刃口」明显过期。
**建议**：挪到 `docs/`，根目录只留 README + CHANGELOG + 本文件，并在 README 建索引。

### 4. 仓库目录里的历史包袱
`wip/`（113 MB / 6335 文件）、`备份/`、`归档/`、`历史备份/`、`_src_0.7.02_recovered/`、`_src_backup_0.7.15/`、`.cmp/`、`model/`。gitignore 挡住了大部分，但 `.cmp`、`_src_*` 没挡。

### 5. 文档漂移
`smithing/thinbillet.json` 注释说次数看 `thin.hits`，配置里实际叫 `thin.hitsPerStep`。

### 6. 风格不一致
3 个文件用 `namespace Freeforge;`（文件作用域），34 个用块式；`Diag`、`ObjExport` 这类调试工具没有编译开关；`PoseAttrs`、网络协议 `Target` 用裸数字（3/5/6/7/8/9/10），没有枚举或常量。

---

## 六、建议执行顺序

1. **P1 前 5 条**：挥砍状态、命中冻结 ~~（0.9.16 已修）~~，剩下三条是 reset、书架姿态、缓存键，都是小改动，改完各验一次。
2. **展开预览器**（P2-1）：先抽 `Preview3D` 并只让 `GuiDialogHandle` 用，验证刀柄预览不掉帧、不错位；再让精修面板切过去。
3. **拆 `GuiDialogRefine`**，再拆 `WeaponGeometry`，每步单独提交。
4. 补 5 条几何回归用例，之后每次动几何先跑用例。
5. 清死代码与文档目录（`docs/`）。

任何一步只要画面或手感不对，立刻回退该步，不做连续改动。





---

## 七、0.9.17 顺手修掉的（不在原清单里，用户实测提出）

| 问题 | 位置 | 做法 |
|---|---|---|
| 调姿态时不管指向哪一格都只改同一个位置 | `WeaponPose.LookedAtWeapon` | 原实现遍历方块背包只返回第一把武器，且发包带的是原始 `SelectionBoxIndex`（对工具架不是槽位号）。改为按原版定位规则取格：工具架看 `HitPosition` 象限 + 朝向、书架 `SelectionBoxIndex - 5`、地面 `BlockEntityGroundStorage.GetSlotAt`；界面打开时锁定那一件并同步槽位号 |
| 调姿态时武器闪烁 | `ForgeDemo.OnPoseAdjustMessage` | 每改一步都发"重建该方块网格"的包，而摆放武器网格是我们按属性实时画的，强制重建会在两次重建之间露出空帧。去掉这一步；发包改成 120ms 一批，松手/关界面补发最终值 |
| 姿态面板加减号不能按住连调 | `WeaponPoseClient.GuiDialogWeaponPose` | 加按住连发：按下走一步，0.35s 后进入 0.07s/步，松手或关界面即停，单帧最多补 4 步 |

**经验**：摆放渲染走的是自己的 GPU 网格时，不要再叠加原版的 `MarkMeshesDirty`/`MarkBlockDirty`，那次重建只会制造空帧。

---

## 八、0.9.18 姿态面板对齐「自由摆放」

用户诉求是"UI 和调整自由度都直接复用自由放置的代码"（参考仓库 `SetcorEri/vintagestory-freeplace`，本地副本 `%TEMP%\freeplace_ref`）。

| 项 | 改动前 | 改动后 |
|---|---|---|
| 旋转轴 | 只有地面/手持/钳子有 RX/RY/RZ；工具架和书架的旋转是 `PoseTransform` 里写死的 `(0,180,1)`，根本没有可写属性 | 四套摆放全部 6 轴可调；新增 `rackRotX/Y/Z`、`shelfRotX/Y/Z` 四个属性，默认值 = 原来写死的 `0/180/1`，所以旧武器外观不变 |
| `SetValue`/`CurrentValue` 分派 | 只分"手持"和"其它"，工具架/书架写旋转会误写进 `groundRot*` | 按 `kind` 分成 Hand / Rack / Shelf / Ground 四支，各写自己的属性键 |
| 复制 / 粘贴 / 恢复默认 | 无 | 复制把当前这套的 6 轴（手持连带左右/上下镜像共 8 个）存客户端内存；粘贴整套写回并排队发包；恢复默认 = 本地 `ClearValues` 删属性 + 发 `Axis = -1` 让服务端同删（自由摆放的 `ResetTarget` 就是这个思路） |
| 步长 | `WeaponPose.Step = 0.05` / `RotStep = 5` 写死在常量里 | 配置项 `MoveStep` / `TurnStep`，默认仍是 0.05 / 5；`WeaponPose.StepFor(axis)` 读配置，读到 0 或不合法退回常量 |

**0.9.18 修的 bug：按住微调时画面闪回上一步。** 根因是发包节奏与服务端回传打架：原来拖动中每 120ms 发一批 → 服务端写属性后 `slot.MarkDirty()` → 客户端收到整份物品回传，回传永远慢一拍，画面就从第 N 步退回第 N-1 步再跳回来。改法：拖动/连发期间一个包都不发，只改客户端本地那份（渲染本来就按本地属性实时算），松手、关面板、关标题栏、或换到另一个轴时才把每个轴的最终值一次性发过去——回传值与松手值一致，不再有视觉跳变。代价：中途强退会丢掉这一次未松手的调整。

**经验**：姿态数值若"客户端先写、服务端后落盘、落盘即整份回传"，任何在拖动过程中触发的回传都会变成可见的闪回；要么拖动期静默，要么在客户端保留一层"预测值"覆盖回传，前者代价小得多。

**同批修掉**：`/freeforge reset` 的 `PoseAttrs` 白名单补上 `RackRotX/Y/Z`、`ShelfRotX/Y/Z`（原来只清位移和地面旋转，工具架/书架的新旋转会残留）。**仍存的缺口**：`WeaponPose.SaveCurrentAllAsDefaults` 不覆盖书架那套，也不含工具架/书架的旋转——按用户要求暂不处理。

---

## 九、P1 第一批清理（空 catch / 重复项 / 说明文案 / 死代码）

| 项 | 处理 |
|---|---|
| 空 `catch` | 全部清零（单行 17 处 + `ForgeDemoClient.RefreshRefineStat` 一处多行）。`Diag` 新增两个重载：`Log(ICoreAPI,…)` 与 `Log(key,msg)`（后者自动退到 `ForgeDemo.Api` / `ItemForgedWeapon.ClientApi`）。逐处带上下文消息，一次性打印，不刷屏。`AnvilFarPick` 里那两处是"日志本身失败"的兜底，改成显式 `catch (Exception)` + 注释，行为不变 |
| `skipAnims` 重复 | `"sleep"` 写了两遍，删掉一个 |
| `modinfo.json` 说明被覆盖 | `CoreModSystem.LocalizeModInfo` 不再写 `Description`（只按语言切 `Name`），说明文字以 `modinfo.json` 为准，并补上刀柄/敲薄/弯折/姿态微调 |
| 死代码 | 删 `ForgeDemo.OnThinStart`、`OpenThinPickerMessage`、`ForgeDemoClient.OpenThinPicker/TryOpenThinPicker`+`thinDialog`、整份 `GuiDialogThinPick.cs`（73 行）；删 `ItemForgedWeapon.Bounds`/`EndWeight`（约 45 行，调用点全在 `WeaponGeometry`）。**保留** `WeaponThinMessage`+`OnThinMessage`（整体设定/恢复厚度的唯一写入口，UI 已下线但现在敲薄走 `ThinAnvil` 逐下减薄，留着给以后接命令或配方），注释已写明 |

编译结果：0 错误；源文件从 37 → 36 个。

验收：用户实测通过，随 0.9.19 提交（`E:\复古物语\1.23\Mods\freeforge-0.9.19.zip`）。同批补了 `modinfo` 版本号与 CHANGELOG 的 `[0.9.19]` 条目。

## 十、0.9.20 三处遗留 bug（**本轮未实测，用户明确选择不测**）

| 项 | 改法 | 日后出问题的症状自查 |
|---|---|---|
| `OnSectionMessage` 取模猜 stride | 删掉 `data.Length % 7/5` 的猜测，只认每块 8 个数（客户端 `SectionData()` 的固定格式）；对不上直接拒收，新增语言键 `err-bend-format` | 屏上出现"弯折数据格式不对，已拒收"= 客户端与服务端的块格式不一致，不是数据坏了 |
| 命中冻结写到共享 behavior 上的时序 | `ScaleHitFreeze` 从 `base.OnHeldAttackStart/OnHeldAttackStep` **之后**挪到**之前**。原来 base 里读到的是上一次（可能是另一把刀、另一个玩家）留下的值 | 连段/换刀时冻结手感忽然短或长 → 看日志 `诊断·命中冻结 原值/倍率/写入`，`原值` 应等于原版值（150 一档） |
| `SendRefineSync` 每次都整包推 | 按属性指纹（FNV-1a）去重，同指纹不发；签名 `force:true` 强制重发 | 提交后面板不重开、数字不变 → 看是否是"属性确实没变"的正常情况；否则检查是不是漏了 `force` |

**改这条时自己挖的坑（已补）**：去重会让"被拒收后拉回客户端"的那几条失效——拒收路径属性根本没变，指纹相同就被跳过，面板会停在服务端不认可的状态。现在 4 处拒收/过期路径全部 `force:true`（`ForgeDemo.cs` 内 `err-refine-stale`、`ApplyEdgeTip`/`ApplyEdge` 的 `!o.Ok`、精修提交的 `!o.Ok`）。

**明确不改**：动画速度仍写在按动画码共享的 `AnimationMetaData` 上。每个客户端进程只管自己的玩家，单人/联机都不会串；唯一场景是同一玩家切成同码的另一把刀，而攻击步每步按当前刀重算会自愈。理由留档，避免以后又当 bug 改一轮。

**未覆盖**：本轮改动没有实测（编译 0 错误、已装 `freeforge-0.9.20.zip`）。若日后出现弯折记录后外形不对、连段冻结异常、精修提交后面板不同步，先按上表自查，再怀疑几何那一层。




## 十一、0.9.21 装柄预览相机与 Gizmo 手感（**本轮未实测**）

| 项 | 改法 | 日后出问题的症状自查 |
|---|---|---|
| 装柄预览不能平移 | 补中键拖动平移，**逐字复用精修面板那套**：`panX/panY` 缓冲像素、`panX += ddx*BW/w`、`Project` 加、`ScreenRay` 减、右键单击复位清零 | 拖完以后点击位置和画面错开 → 检查 `Project` 与 `ScreenRay` 的 pan 符号是否被改成一加一加（必须一个加一个减） |
| 三轴箭头太短、被旋转环抢命中 | `GizLenPx 50→78`、`GizRingPx 34→42`、`GizConePx 16→20`、`GizConeRadPx 6→7`、`GizPickPx 9→10`；`HitGizmo` 开头加"锥头优先"循环，轴杆权重 `0.9→0.8` | 点箭头却拖动旋转环 → 看是否有人把锥头优先循环删了，或把环半径改得比箭头长 |
| 缩放下限 | 一度放宽到 0.32，后**回退 0.55 与精修一致**（`pscale` 已按整段取景，看远端靠平移不靠缩） | 长武器整体入不了画 → 先查 `pscale` 取景基准，不要把 `zoom` 下限继续往下放 |

**纪律**：这轮一开始自己另造了一套"相机中心世界偏移 + 限幅"的平移，与精修面板的实现分叉，被用户当场指出。已全部删除，改成与 `GuiDialogRefine.cs:2438/4611-4612/2705-2706/3322-3323/4817-4818` 同一套写法。**以后补相机操作先搜姊妹面板有没有现成的，逐字抄，不要另写。**

**合并 `Preview3D` 时要保留的差异（不是 bug）**：`Tri` 精修多 `bool clip` 参数；`TriBuf` 退化阈值 精修 `1e-6f` vs 装柄 `1e-4f`（长柄细三角不能用 1e-4f）；`DrawGizmo` 精修收 `WeaponSections.Sec`；Gizmo 常量两份且装柄已调长（精修未调，待用户定）。

**未覆盖**：编译 0 错误、已装 `freeforge-0.9.21.zip`，未实测中键是否被游戏吞掉。

## 十二、0.9.22 长柄 / 加长柄接入（**UV 与数值两轮返工后未实测**）

| 项 | 改法 | 日后出问题的症状自查 |
|---|---|---|
| 新柄种类 | 全部差异收进 `HandleGeometry.HandleDef`（Kind / Boxes / BareBoxes / Scale / Length / Mouth* / DefaultX / BodyRgb / WrapRgb / UvPerVoxel），`defs` 登记后 `Def(kind)` 取；日本刀柄仍是原数据，逻辑一份 | 新柄画出来是武士刀柄 → 查 `KindOfCode` 解析（物品码 `handle-{kind}-{wood}`）与 `Register` 有没有漏；柄口位置不对 → 查该 def 的 `DefaultX / Mouth*` |
| 柄几何来源 | `HandleLong.cs` 由 `wip\handle_long_gen\_gen_long.py` 从 bbmodel 导出的 shape.json 生成，**不要手改** | 改模型后没重跑脚本 → 手上还是旧尺寸 |
| 配方不加载 | `ingredientPattern` 必须每行等长、空位写 `_`（`KS,S_` / `KS,S_,S_`），否则日志报 `incorrect ingredient pattern length` | 见该红字 → 先数每行字符数 |
| 贴图纯白 | 生成物品形状时纹理字典键 `wood`→`body`，**面里的 `"texture": "#wood"` 必须同步改成 `#body`** | 形状全白 → 查面引用与 textures 键是否同名 |
| 木纹被拉成细条纹 | 柄网格改逐体素 UV（`HandleDef.UvPerVoxel`，长柄/加长柄开、武士刀柄关），1 体素 = 1 像素，并把长面按 1 体素切段（24 体素柄越过一块贴图不出接缝） | 又见条纹 → 看 UV 是不是退回"每面铺满整张图"；若已逐体素仍条纹 → 见下一行 |
| 逐体素 UV 却没效果 | 第一版在角点上直接 `frac(坐标/16)`；长柄柄体 y 是 **±0.41 跨零坐标**，一端 0.974 一端 0.026，一个面横跨整张图 → 等于没改。现改为**按每个小格**算（基准 `Frac(低端/16)` + 本格跨度），格内不跳圈 | 只有某几段纹理被拉长/错位 → 查 `Frac` 与"格内跨度"是否被改回角点取模 |
| 所有武器突然变成原版短剑 | 网格生成抛 `IndexOutOfRangeException` 后，引擎拿 `weapon.json` 里声明的 `game:item/tool/blade/arming` 兜底渲染。根因：数每一面切几段时用了循环外共用的数组，只留下最后一个方块的值，生成时按残留值切 → 顶点数对不上。改成计数与生成两遍都按当前方块各算一次 | 又见到那把大剑 → 先看 `Logs\client-main.log` 有没有 `成品武器网格生成失败`，**不要**以为是模型被换了 |
| 改了柄 JSON 数值不生效 | 柄的增益在装柄那一刻快照进 `ffHandleBonus`，之后只读快照。新增 `HandleBonusApi.SyncOwnFromItem`：读数值时用柄物品**当前**定义覆盖快照，已装好的武器也跟着变 | 改完 JSON 面板还是旧数 → 查 `SyncOwnFromItem` 是否被调用（`StatsTotal` 开头）、`ffHandleItem` 是否记录 |
| 小头加成定位 | 判定线 15 体素、倍率 ×1.5；这条只为"矛 / 枪"小头长杆不弱得没法用，偃月刀/画戟这类大头本来靠体积吃攻击力，不该再叠。判定线即矛与偃月刀的分界，不是随手能调的平衡旋钮 | 矛太弱/偃月刀白嫖 → 改 `HandleLongRules.SmallHeadVoxels`，改前先想清楚是对谁生效 |

**数值现状**：长柄 animMul 0.6 / rangeAdd 1.0；加长柄 animMul 0.4 / rangeAdd 1.6；小头（<15 实心体素）再 ×1.5。设计基线是同材料下不强于原版同类武器（例：陨铁弯刀 5.3 / 2.5m）。

**未实测**：编译 0 错误、已装 `freeforge-0.9.22.zip`；逐体素 UV 与小格窗口是返工第二版，用户尚未回测；已装好的武器数值热同步也未回测。日后若"木纹还是条纹"或"数值没变"，先按上表对应行查。

## 十三、0.9.23 地面自动贴地 / 柄击退与攻速差 / 柄说明面板（**三项均未实测**）

| 项 | 改法 | 日后出问题的症状自查 |
|---|---|---|
| 长柄摆地上插进地里 | `PlacedWeaponRenderer.FitGround`：只对 `WeaponPoseKind.Ground`，遍历 `WeaponMeshBuilder.GetRaw` 顶点用 `local.TransformVector` 求最低点，`dy = -minY`，再 `Translate(0,dy,0).Mul(local)`（方块空间抬升，姿态有转角也不会带歪）。结果按 `WeaponMeshBuilder.ContainedKey` 缓存在 `ConcurrentDictionary groundFit` | 长柄仍插地/短刀悬空 → 查该 kind 是否 Ground、`GroundAutoFit` 配置、以及本把是否写过 `GroundX/Y/ZAttr`（写了就完全按玩家的，不自动抬） |
| 贴地后每帧都在动 | 抬升量按网格键缓存，同键只算一次 | 画面抖/缓慢漂移 → 查缓存键是否含姿态（`ContainedKey` 必须进姿态），否则改姿态后拿到旧 dy |
| 击退数值 | 走原版：柄 itemtype 的 `knockbackStrength`（短柄 0.8、长柄/加长柄 0.4）；`ItemForgedWeapon.GetKnockbackStrength(ItemStack)` 取柄物品自己的原版字段，柄没写（默认 1）就沿用武器自身值。面板用原版行，`weapon.json` 开 `showKnockbackStrength` | 面板没这行 → 查 `showKnockbackStrength`；数值不跟柄变 → 查 `ffHandleItem` 记录的码是否真能 `World.GetItem` 到 |
| 短柄攻速差 5% | 两个武士刀柄 JSON 都写 `handleBonus{animMul:0.95}`；裹柄的 +0.05 落在 `HandleBonusApi.WrappedBase`，放 `1/0.95≈1.0526`（柄增益是倍率相乘，写 1.05 只有 0.9975） | 裹柄仍是 ×0.95 → 查 `IsWrapped(weapon)` 的 `ffHandleWrapped`；面板 ×1.01 之类 → 有人把 `WrappedBase` 改回 1.05 了 |
| 柄上看不到增益 | 新增 `ItemForgeHandle`（`GetHeldItemInfo` 列攻速/范围/攻击力/击退 + 长柄小头说明），四个柄 itemtype 改 `class: "ItemForgeHandle"`，在 `CoreModSystem.Start` 注册 | 柄面板空白 → 查类是否注册、itemtype 的 class 名拼写；数值与武器面板不一致 → 查是否绕开了 `HandleBonusApi.OwnBonusOf` |

**未实测**：编译 0 错误、已装 `freeforge-0.9.23.zip` 并提交（commit `ccdceb7` / tag `v0.9.23`）。三项（贴地、击退、柄说明）用户尚未回测；夹在其中的 0.9.22 UV 第三版与数值热同步同样未回测。

## 十四、0.9.24 底层薄件锤不动 / 0.9.25 修型只切两点之间

| 项 | 改法 | 日后出问题的症状自查 |
|---|---|---|
| 胚料第二次放砧敲不动 | 原版 `BlockEntityAnvil.OnHit` 首行 `Voxels[x,y,z]!=1 || voxelPos.Y<=0 → return`，而本 mod 锻出的胚料几乎都是 **1 层厚贴底（y=0）**，于是每一下都静默返回。`AnvilLong.Hit` 去掉 `p.Y<=0` 的拦截，只保留"该格不是金属就不动"；铺开时越界的 `y-1` 改为落在同层；底层禁用"整格挪到斜对角"那条分支（会在原处留洞、薄刃敲出一排孔），只走"把邻格往外挤" | 又敲不动 → 看 `[freeforge] 诊断·anvil-layers-…` 那行是否 `y0-0`（1 层贴底）；若厚度不止 1 层还敲不动，就不是这条，去查温度/配方/`ffThinActive` |
| 修型的一刀顺着延长线把两头削掉 | 一刀是**半平面**，原来 `Extend=true` 表示"延长到料边"。0.9.25 起存盘标记多一档 `±3 = Bounded`，`CutRec.Bounded` 为真时：`CutSignedDist`/`CutPlaneDist` 用 `InsideSpan`（首尾两点投影）拦在段外→一律当保留；`PlaneCut.Plane` 增加 `HasBound/Bx/Bz/Ex/Ez` + `AppliesAt`，`ClipMesh` 遇到带边界的平面先把三角形按跨度切成"段内/段外"（`SplitSpan`），段外原样留、只给段内下刀，封盖自然被端点截断；预览侧 `psolid`、逐格裁剪、`ClipPolyhedron`、轮廓逐列都加了 `AppliesAt` 判断 | 切完两头还是被削 → 先查该刀口存盘的标记位是不是 `3`（老武器是 `2`，仍按延长到料边，属预期）；切面在端点处留一小块缺口 → 看 `SplitSpan` 是否被绕过（`HasBound` 没传进去） |
| 老武器外形被改样 | 老刀口（标记 `2`，无 `Bounded`）继续无限半平面，`PlaneFromCut` 还会主动把 `HasBound` 清掉 | 老武器一开面板外形变了 → 查是否有人给 `PlaneFromCut` 去掉了清边界那段 |

**已回测通过**（2026-12-24）：0.9.24 底层锤击、0.9.25 只切两点之间。日后若出现"切面在端点处有台阶/缺口"，先查 `SplitSpan` 与 `AppliesAt`，别去动刃尖/刃面那条精修链。

## 十五、0.9.26 砧上工件显示偏半格（看着"飞出砧外"、敲着"方向反了"）

| 项 | 改法 | 日后出问题的症状自查 |
|---|---|---|
| 选「继续锻造」后工件悬在砧外、敲体素方向像反的 | 位置根本没错：`ItemWorkItem.TryPlaceOn` 就是原版那句 `Voxels = deserializeVoxels(...)`，一格不挪，选择框也按 `i/16` 排。错的是**画**：`AnvilLongWorkspace.PatchWorkItemGenMeshLong` 里对 `ffThinActive` 的平滑网格多做了 `Translate(-0.5f,0,0)`（或 z 向）——半格 = **8 体素**。原版 `AnvilWorkItemRenderer` 只有位移没有旋转缩放，每体素就是 `x/16`、y 从 `0.625` 起，于是工件被画到体素格左侧半格，小件（9 长）几乎整条跑出砧块；红色轮廓（配方提示）仍画在真实格子上，两者一错位，看着就是"工件飞出去 + 敲哪都不是那里"。0.9.26 删掉这段平移，网格与体素格/选择框 1:1 | 又偏半格 → 查 `PatchWorkItemGenMeshLong` 是否又有人补了 `Translate`；工件大小不对（看着 1.5 倍）→ 那是别处按 `SizeFor(stack)` 建网格，砧上这条固定 `WeaponMeshBuilder.BilletSize = 1f` |
| 为什么不能靠平移"居中" | 加长工作台只是把格子在 +x 方向从 16 拓到 32（`Widen` 复制 x=0..15），原版那半张仍落在方块正上方 `[0,1]`；再挪半格反而把正版那半推出方块 | 想居中只能动相机/拓格方向，不能动工件坐标 |
| 右键「旋转工件」不像原版 | 原版 `RotateWorkItem` 是**绕方块中心 (8,8)** 转 90°（`array[k,j,i]=Voxels[15-i,j,k]`，ccw 则取 `Voxels[i,j,15-k]`），只认 16×6×16。0.9.26 之前所有工件都被加宽成 32 格，于是全走我们自己的 `Rotate`——它绕的是 **32 格的中线**（x=15.5），一转就把工件整件甩到隔壁方块上。现在：①短件 `Normalize` 只给到 16×6×16，`IsLong` 为假 → **直接走原版 `RotateWorkItem`**；②`AnvilLong.Rotate` 照抄原版那条 16 常量的公式（绕方块中心），长件转过来跨两格时按落点把网格撑大，一格金属都不丢 | 旋转后又跳位 → 查日志 `武器砧工作台已归位到 AxBxC` 的尺寸：短件必须是 16×6×16（否则 `IsLong` 为真、走了我们那条）；长件旋转后 Z 方向应该变大而不是 X 变小 |
| 长度沿 z 的工件画出来是镜像 | 打包 `Pack` 把长度轴换到 x，换的过程是**转置=镜像**。0.9.26 在 `WeaponMeshBuilder` 的胚料分支加了 `SwapXZReverseWinding`：坐标 x/z 对调把形状转回原版坐标，同时把每个四边形的绕序反过来（不反就是面朝里看不见） | 工件转 90° 后形状左右不合手 → 查 `SwapXZReverseWinding` 是否还在 `!anchorToHand && p.LengthZ` 分支里；模型看不见/透明 → 绕序没反 || 放回砧上就被镜像 / 又偏出砧面 | 取工件时存的是砧上那一整张网格（`32×6×16`，含"旋转工件"转成沿 z 的朝向、也可能停在加宽那半张 x≥16）。再次"继续锻造"时原版一句 `deserializeVoxels` 照搬，起点坐标系就和第一次"自由锻造"不是同一个：长度轴转了 90°、整件偏一格、配方红轮廓还在规范位。0.9.26 在 `BlockEntityAnvil.TryPut` 的后置补丁里先 `AnvilLong.Normalize`（长度转回 x 轴用的是真旋转不是镜像、各轴平移到 0、统一成 32×6×16）再 `RegenBoxes`。另外 `Pack` 新增 `orient` 开关：胚料不按"哪头轻哪头是握把"自动定向（毛坯两头体素数一敲就变，一变整件就被 180° 翻过来画） | 又被镜像 → 先看日志有没有 `billet-normalized-turned`；有就是归位没生效（补丁被跳过）；砧上工件朝向正常但手上那把镜像 → `WeaponMeshBuilder.BuildRaw` 的 `orient = !IsBillet(stack)` 被改动了 |
**已回测通过并发布**（2026-12-24）：三处（显示对齐、放回归位、旋转按原版）用户验过，随 0.9.26 一起提交，commit `03a00c9` / tag `v0.9.26`。
