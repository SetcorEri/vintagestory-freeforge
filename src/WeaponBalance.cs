using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 单种金属的倍率。只影响这三项，范围与材质无关。
    /// </summary>
    public class MetalBalance
    {
        public float damage = 1f;
        public float speed = 1f;
        public float durability = 1f;
    }

    /// <summary>基准刻度：所有公式以它归一化，它本身倍率恒为 1.0。</summary>
    public class ReferencePoint
    {
        public int lengthVoxels = 24;

        /// <summary>伤害的体积基准：约等于一把正常长剑的实心格数。</summary>
        public int solidVoxels = 100;
    }

    public class RangeBalance
    {
        /// <summary>
        /// 基础范围（格）：手臂 + 握持偏移。长度为零时也能打到这么远。
        /// </summary>
        [JsonProperty("base")]
        public float baseRange = 1.0f;

        /// <summary>
        /// 每 1 体素长度增加的范围。1 体素 = 1/16 格，所以取 0.0625，
        /// 等于"范围 = 臂展 + 刃长"，25 体素的长剑落在 2.5 米附近，32 体素约 3.0 米。
        /// </summary>
        public float perLengthVoxel = 0.0625f;

        public float min = 1.2f;
        public float max = 3.6f;
    }

    public class DamageBalance
    {
        /// <summary>基准体积、基准材质时的伤害。</summary>
        [JsonProperty("base")]
        public float baseDamage = 6.5f;

        /// <summary>下限兜底系数，避免小刀伤害趋近于 0。</summary>
        public float floor = 0.4f;

        /// <summary>体积的边际递减指数，越大越"薄利多销"。</summary>
        public float volumeExponent = 0.65f;

        public float min = 1f;
        public float max = 9f;
    }

    public class SpeedBalance
    {
        /// <summary>基准速度倍率，1.0 = 不改原版节奏。注意是"倍率"，不是动画的绝对速度。</summary>
        [JsonProperty("base")]
        public float baseSpeed = 1f;

        /// <summary>
        /// 攻速用的基准长度（体素）。0 = 用顶层 reference.lengthVoxels。
        /// 攻速和伤害的基准故意分开：伤害按"标准剑"，攻速按"标准挥得动的重量"。
        /// </summary>
        public float lengthRef = 24f;

        /// <summary>
        /// 攻速用的基准体积（实心格）。0 = 用顶层 reference.solidVoxels。
        /// 实测薄刃长剑只有 40~50 格，所以这里默认 50，而不是 240。
        /// </summary>
        public float volumeRef = 50f;

        /// <summary>长度惩罚指数，越大越长刀越拖。</summary>
        public float lengthExponent = 0.35f;

        /// <summary>体积（重量）惩罚指数。越大越"轻的快得多、重的慢得多"。</summary>
        public float volumeExponent = 0.45f;

        /// <summary>下限：再重的武器也不至于慢到挥不动。</summary>
        public float min = 0.40f;

        /// <summary>
        /// 上限。2.2 = 相对原版最多快到 2.2 倍（原版挥砍本身就是 2.0 倍速，实际播放 4.4）。
        /// 依据：一套挥砍动画原始长度约 1.8 秒，2.2 倍速下单刀约 0.41 秒（约 2.4 刀/秒），
        /// 再快动画就糊成一团、看不出挥砍动作了。0 或负数 = 不封顶。
        /// </summary>
        public float max = 2.2f;

        /// <summary>全局增益：整体调快调慢用，不改公式。</summary>
        public float animationGlobal = 1f;
    }

    /// <summary>战斗相关开关。</summary>
    public class CombatBalance
    {
        /// <summary>
        /// 是否无视生物受击后的无敌帧。
        /// 原版 EntityBehaviorHealth 每次受伤都会 SetActivityRunning("invulnerable", 500)，
        /// 500ms 内再打不进去；攻速快到一刀不到 500ms 时，每隔一刀就被吞掉，
        /// 体感攻速会卡在那个 500ms 上。开着就等于"删掉无敌帧"，只有本 mod 的武器生效。
        /// </summary>
        public bool ignoreInvFrames = true;
    }

    /// <summary>几何层开关。</summary>
    public class GeometryBalance
    {
        /// <summary>
        /// 渲染模式：voxel = 方块外观（现状）；smooth = 1/64 等值面平滑。
        /// 单把武器可以用 /freeforge geom 覆盖，方便 A/B 对比。
        /// </summary>
        public string renderMode = "voxel";

        /// <summary>平滑迭代次数，0 = 不用平滑（外形仍是方块棱）。</summary>
        public int smoothIterations = 1;
    }

    /// <summary>精修（磨除）上限与节奏。</summary>
    public class RefineBalance
    {
        /// <summary>
        /// 一把胚料最多磨掉自身体积的多少比例。默认 0.30：
        /// 磨太多就变成"铁块磨成刀"，不是锻出来的刀了。
        /// </summary>
        public float maxRemovedFraction = 0.30f;

        /// <summary>一笔最少按住多少毫秒才算数（服务端校验，防连点）。</summary>
        public int minStrokeMs = 300;

        /// <summary>
        /// 切割台划线后用砂轮磨掉：每磨掉 1 个 1/64 子格的体积需要按住右键多少秒。
        /// 0.03 = 磨掉一整格体素（16 子格）约 0.48 秒，磨掉 100 子格约 3 秒。
        /// </summary>
        public float grindSecondsPerSubcell = 0.03f;

        /// <summary>
        /// 切边收薄宽度（单位 1/64 格）。靠近被磨掉的格子多宽范围内，
        /// 厚度从满厚线性收到 edgeMinHalfSub：把 1/16 的等高楼梯变成连续斜面。
        /// 0 = 关闭（回到纯体素厚度的方块棱）。
        /// </summary>
        public float edgeBevelSub = 6f;

        /// <summary>切边收薄的下限半厚（单位 1/64 格）。1 = 总厚 0.5 体素，刃口最薄就这么厚。</summary>
        public float edgeMinHalfSub = 1f;

        /// <summary>
        /// 局部平滑带宽度（单位 1/64 格）。只有离磨掉的格子这么近的地方才做顶点平滑+平滑法线，
        /// 更远的方块棱角保持原样 —— 锻出来的件有方角是正常的，全抹圆反而不像锻件。
        /// </summary>
        public float smoothBandSub = 16f;

        /// <summary>切口两端这个半径内完全不做平滑，保持角是尖的（单位 1/64 格）。</summary>
        public float sharpCapSub = 3f;

        /// <summary>从尖角过渡到平滑带的宽度（单位 1/64 格）。</summary>
        public float sharpFadeSub = 8f;

        /// <summary>
        /// 刃线影响宽度（单位 1/64 格）：画了刃线之后，只有离刃线这么近的列才按完整楔形收薄，
        /// 越远越钝，这样"刃在哪一段、刀背在哪一段"由玩家的线决定。14 子格 = 3.5 体素。
        /// 必须比 edgeWedgeSub 大，否则斜面还没走完就被衰减回去了。
        /// </summary>
        public float edgeFeatherSub = 8f;

        /// <summary>
        /// 没画刃线的部位保留多少收薄比例（0~1）。1 = 和以前一样整圈都收成刃；
        /// 0.22 = 只留一点倒角，看着是厚刀背，不是没加工的方棱。
        /// </summary>
        public float edgeBluntTaper = 0.35f;

        /// <summary>
        /// 开刃段的斜面宽度（单位 1/64 格）。越大刃面越长越平、看着越薄；
        /// 太小会变成一个陡坡，侧看反而显厚。12 子格 = 3 体素。
        /// </summary>
        public float edgeWedgeSub = 7f;

        /// <summary>开刃段刃尖的半厚（单位 1/64 格）。0.25 ≈ 半子格厚。</summary>
        public float edgeApexSub = 0.25f;

        /// <summary>
        /// 刃面曲线的指数：1 = 直线斜面；2~2.5 = 刃口前段几乎保持极薄、到刃面末端才回到整厚，
        /// 侧看是一道又窄又亮的刃线，比直线斜面利。
        /// </summary>
        public float edgeWedgePow = 2f;

        /// <summary>
        /// 轮廓圆化遍数：体素边界的台阶按有符号距离做 5x5 二项式平滑，每遍约 σ=1 子格。
        /// 0 = 保持方块台阶（原版风格），6 = 楼梯变弧线，10 = 更圆但细尖角会被抹平。
        /// 只改侧影，不改料本身。
        /// </summary>
        public int outlineSmooth = 6;

        /// <summary>
        /// 刃带宽度阈值：开刃强度（0~1）达到这个值的列才算刃口带，用提亮贴图渲染。
        /// 小 = 亮带更宽（连刀身斜面带亮），大 = 只有最靠刃口的一线亮。
        /// </summary>
        public float edgeBandTaper = 0.55f;

        /// <summary>
        /// true = 体素形变渲染（把 1/64 场体素化成一格格小方块，硬边平光，和原版弯刀一个调子）。
        /// false = 之前的连续曲面网格。
        /// </summary>
        public bool cubeRender = true;
    }

    /// <summary>精修面板「弯折」页签参数。</summary>
    public class BendBalance
    {
        /// <summary>每一段选区弯折需要在武器砧上实际敲多少下才生效，默认 3。</summary>
        public int hitsPerBend = 3;
    }

    /// <summary>武器砧「整体敲薄」配方参数。</summary>
    public class ThinBalance
    {
        /// <summary>每敲多少下减薄一档，默认 5。</summary>
        public int hitsPerStep = 5;

        /// <summary>每档减薄多少格厚度，默认 0.25 格（敲 5 下 -> 0.75，10 下 -> 0.5，15 下 -> 0.25）。</summary>
        public float stepVox = 0.25f;

        /// <summary>允许敲到的最薄厚度（体素），防止把料压没。</summary>
        public float minVox = 0.25f;
    }

    /// <summary>
    /// 数值表。字段名用 public field 而不是 property，Json.NET 默认就能读写，少一层样板。
    /// </summary>
    public class WeaponBalanceConfig
    {
        public int version = 1;
        public ReferencePoint reference = new ReferencePoint();
        public float voxelSize = 0.0625f;
        public Dictionary<string, MetalBalance> metals = new Dictionary<string, MetalBalance>();
        public RangeBalance range = new RangeBalance();
        public DamageBalance damage = new DamageBalance();
        public SpeedBalance speed = new SpeedBalance();
        public CombatBalance combat = new CombatBalance();
        public GeometryBalance geometry = new GeometryBalance();
        public RefineBalance refine = new RefineBalance();
        public BendBalance bend = new BendBalance();
        public ThinBalance thin = new ThinBalance();
    }

    /// <summary>
    /// 数值表读取：随包默认值在 assets 里（双端必须一致），
    /// 本机覆盖在 ModConfig 里（调平衡时不用重新打包）。
    /// 任何一步失败都退回代码里的默认值，不允许因为配置写坏把游戏带崩。
    /// </summary>
    public static class WeaponBalance
    {
        /// <summary>随包发布的默认值。</summary>
        public const string AssetPath = "config/weaponbalance.json";

        /// <summary>可选的本机覆盖，放在 ModConfig 目录；只写想改的那几个键即可。</summary>
        public const string OverrideFile = "freeforge-weaponbalance.json";

        public static WeaponBalanceConfig Cfg = new WeaponBalanceConfig();

        /// <summary>最近一次 Load 拿到的 api，供其他类打日志用（可能为 null）。</summary>
        public static ICoreAPI Api;

        /// <summary>数值表当前状态，给 /freeforge stats 显示用。</summary>
        public static string LoadState = "未载入（等待 AssetsLoaded）";

        /// <summary>在 ModSystem.AssetsLoaded（双端都调）里调用一次。</summary>
        public static void Load(ICoreAPI api)
        {
            // 1) 先落代码里的一套默认值，保证后面任何读取失败都还能算
            Cfg = new WeaponBalanceConfig();
            Api = api;

            try
            {
                // 2) 读随包的默认配置
                IAsset asset = api.Assets.TryGet(new AssetLocation("freeforge", AssetPath));
                if (asset == null)
                {
                    LoadState = "找不到 " + AssetPath + "，内置默认值";
                    api.Logger.Warning("[freeforge] 找不到 {0}，数值表全部使用内置默认值", AssetPath);
                    return;
                }

                JObject root = JObject.Parse(asset.ToText());

                // 3.5) metals 里只能放金属代码：混进 "_note" 之类的字符串会让整张表反序列化失败，
                //      这里直接把非对象的条目剔掉，避免一个注释键毁掉全部数值。
                if (root["metals"] is JObject metalsObj)
                {
                    List<string> badKeys = new List<string>();
                    foreach (KeyValuePair<string, JToken> kv in metalsObj)
                    {
                        if (!(kv.Value is JObject)) badKeys.Add(kv.Key);
                    }
                    for (int i = 0; i < badKeys.Count; i++)
                    {
                        metalsObj.Remove(badKeys[i]);
                        api.Logger.Warning("[freeforge] metals 里的 \"{0}\" 不是金属条目，已忽略（说明文字请放 metalsNote）", badKeys[i]);
                    }
                }

                // 4) 有本机覆盖就合并上去
                JObject over = api.LoadModConfig<JObject>(OverrideFile);
                if (over != null)
                {
                    root.Merge(over, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                    api.Logger.Notification("[freeforge] 已合并本机覆盖 {0}", OverrideFile);
                }

                // 4) 一层层填进默认对象：缺的键保留默认，有的键覆盖
                JsonConvert.PopulateObject(root.ToString(), Cfg);

                LoadState = "assets 默认值 v" + Cfg.version + (over != null ? " + ModConfig 覆盖" : "");

                // 几何层参数顺便一起下发（平滑迭代次数是全局的，单把模式另存物品属性）
                WeaponGeometry.SmoothIterations = Math.Max(0, Cfg.geometry?.smoothIterations ?? 1);

                api.Logger.Notification("[freeforge] 数值表已载入 v{0}：{1} 种金属，基准 {2} 体素 / {3} 长；渲染模式 {4}（平滑 {5} 轮）",
                    Cfg.version, Cfg.metals.Count, Cfg.reference.solidVoxels, Cfg.reference.lengthVoxels,
                    Cfg.geometry?.renderMode ?? "voxel", WeaponGeometry.SmoothIterations);

                // 记一下这个存档开没开 OBB 战斗：开着的话实际命中由 OBB 扫掠盒决定，
                // 关着才纯按 GetAttackRange 的距离判定。
                try
                {
                    bool obb = api.World?.Config?.GetBool("obbCombat") ?? false;
                    api.Logger.Notification("[freeforge] 本存档 obbCombat = {0}（{1}）",
                        obb, obb ? "实际命中看 OBB 扫掠盒" : "按攻击范围距离判定");
                }
                catch
                {
                    // 拿不到就算了，不影响数值
                }
            }
            catch (Exception e)
            {
                // 配置写坏了不能崩游戏，退回默认值继续跑
                Cfg = new WeaponBalanceConfig();
                LoadState = "读取失败，内置默认值（" + e.Message + "）";
                api.Logger.Error("[freeforge] 数值表读取失败，已退回默认值：{0}", e.Message);
            }
        }

        /// <summary>取金属倍率，查不到就退回 "*"，再查不到给个中性值。</summary>
        public static MetalBalance MetalOf(string metal)
        {
            if (!string.IsNullOrEmpty(metal)
                && Cfg.metals.TryGetValue(metal, out MetalBalance m) && m != null)
            {
                return m;
            }

            if (Cfg.metals.TryGetValue("*", out MetalBalance d) && d != null)
            {
                return d;
            }

            return new MetalBalance();
        }
    }
}




