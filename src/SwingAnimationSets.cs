using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Freeforge
{
    /// <summary>
    /// 官方挥砍动作组。玩家选定后只把 id 写进这一把武器的属性里（ffSwingSet），
    /// 跟着物品走，重进世界也在。
    ///
    /// 规则：
    ///   斩击模式用 Slash 组，突刺模式用 Pierce 组；某个组没配就保持武器自带的动作。
    ///   伤害类型不跟着动作组变，仍然由现有的斩/刺模式决定。
    ///
    /// 动作代码全部来自原版 itemtypes：剑（onehandthreehit）、斧/锤（onehandtwohit）、
    /// 短刀（knifethreestab）、矛（spearhit）。要加新组就在 All 里加一条。
    /// </summary>
    public static class SwingAnimationSets
    {
        /// <summary>武器属性键：选中的动作组 id。</summary>
        public const string Attr = "ffSwingSet";
        public const string DefaultId = "default";

        public sealed class SwingSet
        {
            public string Id;
            public string NameKey;
            public HeldAttackDamageMode Slash;
            public HeldAttackDamageMode Pierce;

            private string[] codes;

            /// <summary>本组收录的动作代码（默认组用来做旧存档兜底）。</summary>
            public string[] Codes { get { return codes; } }

            public HeldAttackDamageMode For(EnumDamageType type)
            {
                if (type == EnumDamageType.SlashingAttack) return Slash;
                if (type == EnumDamageType.PiercingAttack) return Pierce;
                return null;
            }

            /// <summary>这条动画是不是本组里的片段（带 -fp 之类后缀也算）。</summary>
            public bool Matches(string anim)
            {
                if (string.IsNullOrEmpty(anim) || codes == null) return false;
                for (int i = 0; i < codes.Length; i++)
                {
                    if (anim.StartsWith(codes[i], StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }

            internal void BuildCodes()
            {
                List<string> list = new List<string>();
                Collect(Slash, list);
                Collect(Pierce, list);
                codes = list.ToArray();
            }

            private static void Collect(HeldAttackDamageMode mode, List<string> into)
            {
                if (mode == null) return;
                Add(mode.HeldTpHitAnimation, into);
                Add(mode.HeldTpHitCombo, into);
                Add(mode.HeldTpHitComboHigh, into);
                Add(mode.HeldTpHitComboMid, into);
                Add(mode.HeldTpHitComboLow, into);
            }

            private static void Add(string code, List<string> into)
            {
                if (string.IsNullOrEmpty(code)) return;
                for (int i = 0; i < into.Count; i++) if (into[i] == code) return;
                into.Add(code);
            }

            private static void Add(string[] codes, List<string> into)
            {
                if (codes == null) return;
                for (int i = 0; i < codes.Length; i++) Add(codes[i], into);
            }
        }

        private static string[] Combo(string prefix, int count, string aim)
        {
            string[] arr = new string[count];
            for (int i = 0; i < count; i++) arr[i] = prefix + (i + 1) + aim;
            return arr;
        }

        private static HeldAttackDamageMode Mode(EnumDamageType type, string ready, string single,
            string[] high, string[] mid, string[] low)
        {
            // pre.5 起构造多了攻击力倍率（填 1，跟 JSON 缺省一致）和第一/第三人称待机、使用动作（null = 用物品默认）
            return new HeldAttackDamageMode(type, 1f, ready, null, null, single, null, high, mid, low);
        }

        // ---- 原版动作表 ----

        private static readonly string[] SwordHigh = Combo("onehandthreehit", 3, "high");
        private static readonly string[] SwordMid = Combo("onehandthreehit", 3, "mid");
        private static readonly string[] SwordLow = Combo("onehandthreehit", 3, "low");

        private static readonly string[] StabHigh = Combo("onehandedstab", 3, "high");
        private static readonly string[] StabMid = Combo("onehandedstab", 3, "mid");
        private static readonly string[] StabLow = Combo("onehandedstab", 3, "low");

        private static readonly string[] TwoHigh = Combo("onehandtwohit", 2, "high");
        private static readonly string[] TwoMid = Combo("onehandtwohit", 2, "mid");
        private static readonly string[] TwoLow = Combo("onehandtwohit", 2, "low");

        private static readonly string[] KnifeHigh = Combo("knifethreestab", 3, "high");
        private static readonly string[] KnifeMid = Combo("knifethreestab", 3, "mid");
        private static readonly string[] KnifeLow = Combo("knifethreestab", 3, "low");

        private static readonly string[] FalxHigh = Combo("falxcut", 2, "high");
        private static readonly string[] FalxMid = Combo("falxcut", 2, "mid");
        private static readonly string[] FalxLow = Combo("falxcut", 2, "low");

        /// <summary>武器 itemtype 里没选动作组时实际会用的那两套，攻速缩放按它兜底。</summary>
        private static readonly HeldAttackDamageMode DefaultSlash =
            Mode(EnumDamageType.SlashingAttack, "weaponready", null, SwordHigh, SwordMid, SwordLow);

        private static readonly HeldAttackDamageMode DefaultPierce =
            Mode(EnumDamageType.PiercingAttack, "helditemreadyslant", null, StabHigh, StabMid, StabLow);

        public static readonly List<SwingSet> All = new List<SwingSet>
        {
            Set("sword", "swingset-sword",
                Mode(EnumDamageType.SlashingAttack, "weaponready", null, SwordHigh, SwordMid, SwordLow),
                Mode(EnumDamageType.PiercingAttack, "helditemreadyslant", null, StabHigh, StabMid, StabLow)),

            Set("falx", "swingset-falx",
                Mode(EnumDamageType.SlashingAttack, "weaponready", "falx", FalxHigh, FalxMid, FalxLow),
                null),

            Set("axe", "swingset-axe",
                Mode(EnumDamageType.SlashingAttack, "weaponready", "axechop", TwoHigh, TwoMid, TwoLow),
                null),

            Set("club", "swingset-club",
                Mode(EnumDamageType.SlashingAttack, "clubready", "breaktool", null, null, null),
                null),

            Set("knife", "swingset-knife",
                Mode(EnumDamageType.SlashingAttack, "bladeready", "knifecut", null, null, null),
                Mode(EnumDamageType.PiercingAttack, "bladeready", null, KnifeHigh, KnifeMid, KnifeLow)),

            Set("spear", "swingset-spear",
                null,
                Mode(EnumDamageType.PiercingAttack, "spearidle", "spearhit", null, null, null)),
        };

        private static readonly Dictionary<string, SwingSet> ById = BuildIndex();

        private static SwingSet Set(string id, string nameKey, HeldAttackDamageMode slash, HeldAttackDamageMode pierce)
        {
            SwingSet set = new SwingSet();
            set.Id = id;
            set.NameKey = nameKey;
            set.Slash = slash;
            set.Pierce = pierce;
            set.BuildCodes();
            return set;
        }

        private static Dictionary<string, SwingSet> BuildIndex()
        {
            Dictionary<string, SwingSet> map = new Dictionary<string, SwingSet>(StringComparer.OrdinalIgnoreCase);
            foreach (SwingSet set in All) map[set.Id] = set;
            return map;
        }

        private static readonly string[] DefaultCodes = BuildDefaultCodes();

        private static string[] BuildDefaultCodes()
        {
            List<string> list = new List<string>();
            SwingSet temp = Set("default", "swingset-default", DefaultSlash, DefaultPierce);
            for (int i = 0; i < temp.Codes.Length; i++) list.Add(temp.Codes[i]);
            return list.ToArray();
        }

        /// <summary>这把武器选的动作组；没选（或失效）返回 null。</summary>
        public static SwingSet Get(ItemStack stack)
        {
            string id = stack?.Attributes?.GetString(Attr, null);
            if (string.IsNullOrEmpty(id) || id == DefaultId) return null;
            return ById.TryGetValue(id, out SwingSet set) ? set : null;
        }

        public static string CurrentId(ItemStack stack)
        {
            string id = stack?.Attributes?.GetString(Attr, null);
            if (string.IsNullOrEmpty(id)) return DefaultId;
            return Get(stack) != null ? id : DefaultId;
        }

        /// <summary>物品面板显示用；没选返回 null。</summary>
        public static string CurrentName(ItemStack stack)
        {
            SwingSet set = Get(stack);
            return set == null ? null : Loc.L(set.NameKey);
        }

        public static string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id) || id == DefaultId) return Loc.L("swingset-default");
            return ById.TryGetValue(id, out SwingSet set) ? Loc.L(set.NameKey) : id;
        }

        public static bool Exists(string id)
        {
            return !string.IsNullOrEmpty(id) && (id == DefaultId || ById.ContainsKey(id));
        }

        /// <summary>当前模式该用的动作组；没选或该模式没配返回 null，调用方保持原样。</summary>
        public static HeldAttackDamageMode Resolve(ItemStack stack, EnumDamageType type)
        {
            SwingSet set = Get(stack);
            return set == null ? null : set.For(type);
        }

        /// <summary>这条动画是不是这把武器该缩放的挥砍片段。</summary>
        public static bool IsSwingAnim(ItemStack stack, string anim)
        {
            if (string.IsNullOrEmpty(anim)) return false;

            SwingSet set = Get(stack);
            if (set != null && set.Matches(anim)) return true;

            // 动作组只配了一半时（比如斧只在斩模式配了动作），另一半仍走武器自带动作
            for (int i = 0; i < DefaultCodes.Length; i++)
            {
                if (anim.StartsWith(DefaultCodes[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>把选择写进手上这一把；返回 false 表示 id 不认识。</summary>
        public static bool Apply(ItemSlot slot, string id, out string displayName)
        {
            displayName = null;
            ItemStack stack = slot?.Itemstack;
            if (stack?.Collectible is not ItemForgedWeapon) return false;

            if (string.IsNullOrEmpty(id) || id == DefaultId)
            {
                stack.Attributes.RemoveAttribute(Attr);
                displayName = Loc.L("swingset-default");
                slot.MarkDirty();
                return true;
            }

            if (!ById.TryGetValue(id, out SwingSet set)) return false;

            stack.Attributes.SetString(Attr, set.Id);
            displayName = Loc.L(set.NameKey);
            slot.MarkDirty();
            return true;
        }
    }

    /// <summary>
    /// 原版 DamageModes 的 GetDamageMode 是唯一选动作的入口：
    /// 剑、斧、锤、矛都是从这里拿 combo 列表。这里按武器属性换成玩家选的组，
    /// 伤害类型保持原值，所以只换动作、不换伤害。
    /// </summary>
    [HarmonyPatch(typeof(CollectibleBehaviorDamageModes), "GetDamageMode")]
    public static class PatchDamageModeSwingSet
    {
        private static void Postfix(ItemStack stack, ref HeldAttackDamageMode __result)
        {
            if (__result == null) return;
            if (stack?.Collectible is not ItemForgedWeapon) return;

            HeldAttackDamageMode mode = SwingAnimationSets.Resolve(stack, __result.DamageType);
            if (mode != null) __result = mode;
        }
    }
}
