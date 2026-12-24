using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 长柄 / 加长柄的额外规则。柄自身的攻速与范围增益写在物品 JSON 的 attributes.handleBonus 里，
    /// 这里是不能用静态 JSON 表达的那一条：工具头（刀身）体素偏少时，长柄的杠杆优势补 50% 攻击力。
    /// 这条的存在意义是"矛 / 枪"：头小、杆长，纯按体积算攻击力会低得没法用；
    /// 而偃月刀 / 画戟这类大头长杆本来就能靠体积吃到攻击力，不该再叠这一层。
    /// 所以判定线只划到"像矛头那么小"为止，动了它等于动了矛与偃月刀的分界。
    /// </summary>
    public static class HandleLongRules
    {
        /// <summary>算"工具头体素偏少"的判定线（实心体素）。基准长≈100，取 15 以下算小头（矛头 / 枪头量级）。</summary>
        public const float SmallHeadVoxels = 15f;

        /// <summary>小头配长柄的攻击力倍率。</summary>
        public const float SmallHeadPowerMul = 1.5f;

        public const string KindLong = "long";
        public const string KindLong2 = "long2";

        /// <summary>这把武器装的是不是长柄 / 加长柄。</summary>
        public static bool IsLong(ItemStack weapon)
        {
            string code = HandleBonusApi.HandleCodeOf(weapon);
            if (string.IsNullOrEmpty(code)) return false;
            string kind = HandleGeometry.KindOfCode(code);
            return kind == KindLong || kind == KindLong2;
        }

        /// <summary>
        /// 长柄 + 小头时的攻击力额外倍率；不满足条件返回 1。
        /// 体素量取淬火时写下的 ffSolid（精修接进来后是加权体积），没有这个键就按中性处理。
        /// </summary>
        public static float SmallHeadMul(ItemStack weapon)
        {
            if (!IsLong(weapon)) return 1f;
            if (weapon?.Attributes == null) return 1f;
            if (!weapon.Attributes.HasAttribute(ItemForgedWeapon.BodyVolAttr)) return 1f;

            float vol = weapon.Attributes.GetFloat(ItemForgedWeapon.BodyVolAttr, 0f);
            return vol > 0f && vol < SmallHeadVoxels ? SmallHeadPowerMul : 1f;
        }
    }
}
