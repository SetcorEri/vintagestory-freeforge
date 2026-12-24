using System;
using System.Globalization;
using System.Text;
using Vintagestory.API.Common;

namespace Freeforge
{
    /// <summary>
    /// 刀柄物品的说明面板：把"装到武器上会得到什么数值"直接写在柄上看。
    ///
    /// 数值来源与实战结算完全同一套：
    /// · 攻速 / 范围 / 攻击力倍率读物品自己的 attributes.handleBonus；
    /// · 缠布补正取 HandleBonusApi.WrappedBase（裹柄物品自己也走这一份）；
    /// · 击退读原版的 knockbackStrength 字段，和武器面板是同一个数。
    /// 所以改 JSON 之后柄的说明会跟着变，不会出现"说明写着 0.6、装上却是旧数"。
    ///
    /// 长柄那条"小头补 50% 攻击力"是条件增益（按工具头体素判定），
    /// 静态数值写不出来，所以单独用一行文字说明判定线。
    /// </summary>
    public class ItemForgeHandle : Item
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private const float Eps = 1e-4f;

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);

            ItemStack stack = inSlot?.Itemstack;
            if (stack?.Collectible?.Code == null) return;

            // 柄本体自己那份（裸柄就是最终值；裹柄还要再乘缠布补正）
            HandleBonus own = HandleBonusApi.OwnBonusOf(stack);
            bool wrapped = !WeaponHandleItems.IsUnwrappedHandle(stack);

            bool any = false;
            StringBuilder lines = new StringBuilder();

            if (Math.Abs(own.AnimMul - 1f) > Eps || wrapped)
            {
                float eff = wrapped ? own.AnimMul * HandleBonusApi.WrappedBase.AnimMul : own.AnimMul;
                if (wrapped)
                {
                    float plus = (eff / Math.Max(own.AnimMul, 1e-4f) - 1f) * 100f;
                    lines.AppendLine(Loc.L("info-handle-attackspeed-wrapped",
                        own.AnimMul.ToString("0.00", Inv),
                        plus.ToString("+0.#;-0.#", Inv),
                        eff.ToString("0.00", Inv)));
                }
                else
                {
                    lines.AppendLine(Loc.L("info-handle-attackspeed", own.AnimMul.ToString("0.00", Inv)));
                }
                any = true;
            }

            if (Math.Abs(own.RangeAdd) > Eps)
            {
                lines.AppendLine(Loc.L("info-handle-range", own.RangeAdd.ToString("+0.0;-0.0", Inv)));
                any = true;
            }

            if (Math.Abs(own.PowerMul - 1f) > Eps)
            {
                lines.AppendLine(Loc.L("info-handle-power", own.PowerMul.ToString("0.00", Inv)));
                any = true;
            }

            // 击退：原版字段，1 是原版默认（等于不额外偏移）
            if (Math.Abs(KnockbackStrength - 1f) > Eps)
            {
                lines.AppendLine(Loc.L("info-handle-knockback",
                    KnockbackStrength.ToString("0.00", Inv),
                    (KnockbackStrength * 100f).ToString("0", Inv)));
                any = true;
            }

            // 长柄 / 加长柄才有的条件增益
            string kind = WeaponHandleItems.KindOf(stack);
            if (kind == HandleLongRules.KindLong || kind == HandleLongRules.KindLong2)
            {
                lines.AppendLine(Loc.L("info-handle-smallhead",
                    HandleLongRules.SmallHeadVoxels.ToString("0", Inv),
                    HandleLongRules.SmallHeadPowerMul.ToString("0.0", Inv)));
                any = true;
            }

            if (!any) return;

            dsc.AppendLine(Loc.L("info-handle-bonus-head"));
            dsc.Append(lines);
        }
    }
}
