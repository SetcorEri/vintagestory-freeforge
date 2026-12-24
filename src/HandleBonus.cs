using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge
{
    /// <summary>
    /// 刀柄 / 刀柄配件给成品武器的数值增益。默认全中性（倍率 1、加值 0），
    /// 没配增益的刀柄装上之后数值和没装一样。
    /// </summary>
    public class HandleBonus
    {
        /// <summary>伤害倍率。</summary>
        public float PowerMul = 1f;

        /// <summary>攻击范围加值（格，可负）。</summary>
        public float RangeAdd;

        /// <summary>攻速倍率（&gt;1 更快）。</summary>
        public float AnimMul = 1f;

        /// <summary>耐久倍率。当前武器还没有耐久，先留字段给后续接。</summary>
        public float DurabilityMul = 1f;

        public bool IsNeutral
            => Math.Abs(PowerMul - 1f) < 1e-4f
               && Math.Abs(RangeAdd) < 1e-4f
               && Math.Abs(AnimMul - 1f) < 1e-4f
               && Math.Abs(DurabilityMul - 1f) < 1e-4f;

        /// <summary>叠一份增益进来（倍率相乘、加值相加）。</summary>
        public void Merge(HandleBonus other)
        {
            if (other == null) return;
            PowerMul *= Safe(other.PowerMul);
            AnimMul *= Safe(other.AnimMul);
            DurabilityMul *= Safe(other.DurabilityMul);
            RangeAdd += other.RangeAdd;
        }

        private static float Safe(float mul)
            => float.IsNaN(mul) || float.IsInfinity(mul) || mul <= 0f ? 1f : mul;

        public void WriteTo(ITreeAttribute tree)
        {
            if (tree == null) return;
            tree.SetFloat("powerMul", PowerMul);
            tree.SetFloat("rangeAdd", RangeAdd);
            tree.SetFloat("animMul", AnimMul);
            tree.SetFloat("durabilityMul", DurabilityMul);
        }

        public static HandleBonus ReadFrom(ITreeAttribute tree)
        {
            var b = new HandleBonus();
            if (tree == null) return b;
            b.PowerMul = Safe(tree.GetFloat("powerMul", 1f));
            b.RangeAdd = tree.GetFloat("rangeAdd", 0f);
            b.AnimMul = Safe(tree.GetFloat("animMul", 1f));
            b.DurabilityMul = Safe(tree.GetFloat("durabilityMul", 1f));
            return b;
        }

        /// <summary>
        /// 从物品定义的 attributes.handleBonus 读一份增益：
        /// { "powerMul": 1.05, "rangeAdd": 0.1, "animMul": 1.02, "durabilityMul": 1.2 }
        /// 物品 JSON 里配了就算数，不用改代码。
        /// </summary>
        public static HandleBonus FromJson(JsonObject json)
        {
            var b = new HandleBonus();
            if (json == null || !json.Exists) return b;
            b.PowerMul = Safe(json["powerMul"].AsFloat(1f));
            b.RangeAdd = json["rangeAdd"].AsFloat(0f);
            b.AnimMul = Safe(json["animMul"].AsFloat(1f));
            b.DurabilityMul = Safe(json["durabilityMul"].AsFloat(1f));
            return b;
        }
    }

    /// <summary>
    /// 刀柄和刀柄配件（柄头、目贯、缘头之类以后加的东西）都可以实现这个接口，
    /// 装柄 / 装配件时被调用，往这把武器上叠增益。
    /// 想少写代码的配件也可以只在物品 JSON 里写 attributes.handleBonus。
    /// </summary>
    public interface IHandleBonusProvider
    {
        /// <param name="weapon">正在装柄的胚料或成品</param>
        /// <param name="part">提供增益的物品（刀柄本体或配件）</param>
        /// <param name="bonus">往这里叠</param>
        void ApplyHandleBonus(ItemStack weapon, ItemStack part, HandleBonus bonus);
    }

    /// <summary>
    /// 刀柄数据的读写与增益结算。
    /// 装柄那一刻把"用的是哪把刀柄、什么木、缠没缠布"记进武器属性，
    /// 数值增益同时结算成一份合值，之后读武器只读属性、不碰 API，老存档没这些键也照常跑。
    /// </summary>
    public static class HandleBonusApi
    {
        /// <summary>装上去的刀柄物品代码（如 freeforge:handle-katana-oak）。</summary>
        public const string ItemAttr = "ffHandleItem";

        /// <summary>刀柄木种。</summary>
        public const string WoodAttr = "ffHandleWood";

        /// <summary>1 = 裹柄，0 / 没有 = 裸柄。</summary>
        public const string WrappedAttr = "ffHandleWrapped";

        /// <summary>裹柄的布色（裸柄没有这个键）。</summary>
        public const string WrapAttr = "ffHandleWrap";

        /// <summary>刀柄本体自己贡献的增益（装柄时快照，换配置后可用 Refresh 重算）。</summary>
        public const string OwnAttr = "ffHandleOwnBonus";

        /// <summary>结算后的总增益：刀柄 + 所有配件。</summary>
        public const string BonusAttr = "ffHandleBonus";

        /// <summary>已装配件列表（字符串数组，留给后续配件用）。</summary>
        public const string PartsAttr = "ffHandleParts";

        /// <summary>已装配件各自的增益快照（子键 = 物品代码），Refresh 重算总增益时照这份补回来。</summary>
        public const string PartBonusAttr = "ffHandlePartBonus";

        /// <summary>
        /// 木种自带的基础增益。现在是空的（木种不改数值）；
        /// 要区分木种手感就往里加，键是小写木种名。
        /// </summary>
        public static readonly Dictionary<string, HandleBonus> WoodTable =
            new Dictionary<string, HandleBonus>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 短柄（武士刀柄）裸柄的攻速倍率：稍慢一点。刀柄本体 JSON 里写的是同一个值，
        /// 这里留常量是给裹柄补差用（见 WrappedBase）。
        /// </summary>
        public const float KatanaBareAnimMul = 0.95f;

        /// <summary>
        /// 裹柄的基础增益：缠了布握得更稳，正好把裸柄那点变慢补回来。
        /// 倍率是相乘的，所以这里放 1/0.95 ≈ 1.0526，0.95 × 1.0526 = 1.00（= 无增益）。
        /// 直接写 1.05 会得到 0.9975，面板仍显示 ×1.00，但手感上还是差 0.25%，不如按倒数写准。
        /// 同样默认中性，要调直接改这里或按布色扩表。
        /// </summary>
        public static HandleBonus WrappedBase = new HandleBonus { AnimMul = 1f / KatanaBareAnimMul };

        /// <summary>按布色区分的裹柄增益，优先于 WrappedBase。</summary>
        public static readonly Dictionary<string, HandleBonus> WrapTable =
            new Dictionary<string, HandleBonus>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, IHandleBonusProvider> providers =
            new Dictionary<string, IHandleBonusProvider>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 注册一个按物品代码生效的增益来源。配件物品实现 IHandleBonusProvider 后在这里登记一次，
        /// 以后装这种配件就会自动叠增益。
        /// </summary>
        public static void Register(string itemCode, IHandleBonusProvider provider)
        {
            if (string.IsNullOrEmpty(itemCode) || provider == null) return;
            providers[itemCode] = provider;
        }

        public static void Register(Item item, IHandleBonusProvider provider)
        {
            if (item?.Code == null) return;
            Register(item.Code.ToString(), provider);
        }

        /// <summary>物品自己的增益：物品 JSON 的 attributes.handleBonus + 注册过的代码钩子。</summary>
        public static HandleBonus OwnBonusOf(ItemStack part)
        {
            var b = new HandleBonus();
            if (part == null) return b;

            b.Merge(HandleBonus.FromJson(part.Collectible?.Attributes?["handleBonus"]));

            if (part.Collectible is IHandleBonusProvider inline) inline.ApplyHandleBonus(part, part, b);

            if (part.Collectible?.Code != null
                && providers.TryGetValue(part.Collectible.Code.ToString(), out IHandleBonusProvider provider))
            {
                provider.ApplyHandleBonus(part, part, b);
            }
            return b;
        }

        /// <summary>
        /// 裹柄用的布色：武器读装柄时记下的 ffHandleWrap；
        /// 手里那把还没装上去的裹柄物品，布色写在物品代码里，从代码取。裸柄 / 木柄返回 null。
        /// </summary>
        public static string WrapColorOf(ItemStack stack)
        {
            if (stack == null) return null;
            string color = stack.Attributes?.GetString(WrapAttr, null);
            if (!string.IsNullOrEmpty(color)) return color;
            return WeaponHandleItems.ClothOf(stack);
        }

        /// <summary>装柄：记录刀柄来源并结算增益。调用方负责扣掉副手那把刀柄。</summary>
        public static void Attach(ItemStack weapon, ItemStack handle)
        {
            if (weapon?.Attributes == null || handle?.Collectible?.Code == null) return;

            string wood = WeaponHandleItems.WoodOf(handle);
            bool wrapped = !WeaponHandleItems.IsUnwrappedHandle(handle);
            string wrap = wrapped ? WeaponHandleItems.ClothOf(handle) : null;

            weapon.Attributes.SetString(ItemAttr, handle.Collectible.Code.ToString());
            weapon.Attributes.SetString(WoodAttr, wood ?? "");
            weapon.Attributes.SetInt(WrappedAttr, wrapped ? 1 : 0);
            if (wrapped)
            {
                if (wrap == null) weapon.Attributes.RemoveAttribute(WrapAttr);
                else weapon.Attributes.SetString(WrapAttr, wrap);
            }
            else
            {
                weapon.Attributes.RemoveAttribute(WrapAttr);
            }

            HandleBonus own = OwnBonusOf(handle);
            var tree = new TreeAttribute();
            own.WriteTo(tree);
            weapon.Attributes[OwnAttr] = tree;

            Refresh(weapon);
        }

        /// <summary>装配件：记进配件列表并把它的增益并进总增益。</summary>
        public static void AddPart(ItemStack weapon, ItemStack part)
        {
            if (weapon?.Attributes == null || part?.Collectible?.Code == null) return;

            string code = part.Collectible.Code.ToString();
            HandleBonus add = OwnBonusOf(part);
            HandleBonus total = Of(weapon);
            total.Merge(add);
            var tree = new TreeAttribute();
            total.WriteTo(tree);
            weapon.Attributes[BonusAttr] = tree;

            // 配件增益留一份快照：Refresh 是从零重算的，没有这份就会把配件加成抹掉
            var snaps = weapon.Attributes.GetTreeAttribute(PartBonusAttr);
            if (snaps == null)
            {
                snaps = new TreeAttribute();
                weapon.Attributes[PartBonusAttr] = snaps;
            }
            var one = new TreeAttribute();
            add.WriteTo(one);
            snaps[code] = one;

            var existing = weapon.Attributes[PartsAttr] as StringArrayAttribute;
            var list = existing?.value == null ? new List<string>() : new List<string>(existing.value);
            if (!list.Contains(code)) list.Add(code);
            weapon.Attributes[PartsAttr] = new StringArrayAttribute(list.ToArray());
        }

        /// <summary>
        /// 重算总增益：基础（木种 + 裹柄）+ 刀柄本体快照 + 已装配件的快照。
        /// 配件在 AddPart 时把自己的增益存进了 PartBonusAttr，这里按那份补回来，
        /// 重算不会把配件加成弄丢。
        /// </summary>
        public static void Refresh(ItemStack weapon)
        {
            if (weapon?.Attributes == null) return;

            var total = new HandleBonus();

            string wood = weapon.Attributes.GetString(WoodAttr, null);
            if (!string.IsNullOrEmpty(wood) && WoodTable.TryGetValue(wood, out HandleBonus woodBonus))
            {
                total.Merge(woodBonus);
            }

            if (IsWrapped(weapon))
            {
                string wrap = weapon.Attributes.GetString(WrapAttr, null);
                if (!string.IsNullOrEmpty(wrap) && WrapTable.TryGetValue(wrap, out HandleBonus wrapBonus))
                {
                    total.Merge(wrapBonus);
                }
                else
                {
                    total.Merge(WrappedBase);
                }
            }

            total.Merge(HandleBonus.ReadFrom(weapon.Attributes.GetTreeAttribute(OwnAttr)));

            var snaps = weapon.Attributes.GetTreeAttribute(PartBonusAttr);
            var parts = weapon.Attributes[PartsAttr] as StringArrayAttribute;
            if (snaps != null && parts?.value != null)
            {
                foreach (string code in parts.value)
                {
                    total.Merge(HandleBonus.ReadFrom(snaps.GetTreeAttribute(code)));
                }
            }

            var tree = new TreeAttribute();
            total.WriteTo(tree);
            weapon.Attributes[BonusAttr] = tree;
        }

        /// <summary>这把武器的总增益；没装柄（或老存档）返回中性值。</summary>
        public static HandleBonus Of(ItemStack weapon)
            => weapon?.Attributes == null
                ? new HandleBonus()
                : HandleBonus.ReadFrom(weapon.Attributes.GetTreeAttribute(BonusAttr));

        /// <summary>
        /// 用「当前」刀柄物品定义里的 handleBonus 覆盖装柄那一刻的快照。
        /// 柄的数值是调平衡时天天改的东西，不能让已经装好的武器一直沿用旧数，
        /// 否则改完 JSON 只有重新组装的武器才会变，玩家（和测试）看到的还是老样子。
        /// </summary>
        public static void SyncOwnFromItem(ICoreAPI api, ItemStack weapon)
        {
            if (api?.World == null || weapon?.Attributes == null) return;
            string code = HandleCodeOf(weapon);
            if (string.IsNullOrEmpty(code)) return;

            Item item = api.World.GetItem(new AssetLocation(code));
            if (item == null) return;

            HandleBonus live = HandleBonus.FromJson(item.Attributes?["handleBonus"]);
            HandleBonus snap = HandleBonus.ReadFrom(weapon.Attributes.GetTreeAttribute(OwnAttr));
            if (Math.Abs(live.PowerMul - snap.PowerMul) < 1e-4f
                && Math.Abs(live.RangeAdd - snap.RangeAdd) < 1e-4f
                && Math.Abs(live.AnimMul - snap.AnimMul) < 1e-4f
                && Math.Abs(live.DurabilityMul - snap.DurabilityMul) < 1e-4f) return;

            var tree = new TreeAttribute();
            live.WriteTo(tree);
            weapon.Attributes[OwnAttr] = tree;
            Refresh(weapon);
        }

        public static bool HasHandleData(ItemStack weapon)
            => weapon?.Attributes?.HasAttribute(ItemAttr) == true;

        public static bool IsWrapped(ItemStack weapon)
            => weapon?.Attributes?.GetInt(WrappedAttr, 0) == 1;

        public static string WoodOf(ItemStack weapon)
            => weapon?.Attributes?.GetString(WoodAttr, null);

        public static string HandleCodeOf(ItemStack weapon)
            => weapon?.Attributes?.GetString(ItemAttr, null);

        /// <summary>面板上显示用："裸柄" / "缠布刀柄"。</summary>
        public static string Describe(ItemStack weapon)
        {
            if (!HasHandleData(weapon)) return null;
            return IsWrapped(weapon) ? Loc.L("info-handle-wrapped") : Loc.L("info-handle-bare");
        }
    }
}
