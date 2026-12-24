using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Freeforge
{
    /// <summary>
    /// 刀柄：日本刀柄（v2 完整缠柄，140 个方块 = 柄体 2 + 裹柄 138）。
    /// 模型源自 wip/handle_v2_gen/日本刀柄.bbmodel：bbox 约 8.01 × 1.02 × 1.81（单位 = 1/16 格 = 1 体素）。
    /// 坐标换算：bb 的 x（长度轴）→ 本地 x（刀柄口在 x = 0，柄尾在 x = -8.014）；
    /// bb 的 y（高度，中心 1.0 对齐刀身宽度轴）→ 本地 z；bb 的 z（厚度）→ 本地 y。
    /// 模型里绕 bb-Z 的转角（柄尾 4° 微弯、缠带 ±67°）全部落在本地 x–z 平面内，旋转绕 (Ox,Oz)。
    /// 组装位置 ffHandleX = 刀柄口沿刀身长度轴的位置（0 = 贴齐刀柄端，越大套得越深），
    /// 手柄握点始终取在刀柄中点（ffHandleX - Length/2），手持/摆放/图标的网格都把这里锚到握点。
    /// </summary>
    public static class HandleGeometry
    {
        public const string Attr = "ffHandleX";
        public const string AttrY = "ffHandleY";      // 厚度方向偏移（体素，+ 向上）
        public const string AttrZ = "ffHandleZ";      // 宽度方向偏移（体素）
        public const string AttrRX = "ffHandleRX";    // 绕长度轴滚转（度）
        public const string AttrRY = "ffHandleRY";    // 绕厚度轴偏摆（度）
        public const string AttrRZ = "ffHandleRZ";    // 绕宽度轴俯仰（度）
        public const string AttrFlip = "ffHandleFlip"; // 上下镜像（沿刀柄厚度 Y 翻转）0 = 正常，1 = 镜像
        public const float MaxShift = 3f;             // Y/Z 偏移上限（体素）
        public const float MaxAngle = 90f;            // 三个转角上限（度）
        public const float ShiftStep = 0.05f;
        public const float AngleStep = 30f;           // 旋转按 30° 一档吸附
        public const float Scale = 0.6f;              // 模型整体缩放（0.6 = 在 0.5 基础上加大 20%）
        public const float Length = 8.0143f * Scale;  // 刀柄总长（体素）
        public const float HalfY = 0.51f * Scale;     // 厚度方向半宽（裹柄最厚处）
        public const float HalfZ = 0.96f * Scale;     // 宽度方向半宽（含柄尾 4° 微弯与缘结）
        public const float MouthHalfY = 0.51f * Scale;   // 刀柄口（护手端箍）厚度半宽
        public const float MouthHalfZ = 0.61f * Scale;   // 刀柄口宽度半宽
        public const float MouthCenterZ = 0.10f * Scale; // 刀柄口宽度中心（护手端箍在本地 z 上略偏 +0.10）
        public const float DefaultX = 5f * Scale;     // 默认口位：按比例套住刀身（缩小后 2.5 体素，柄尾余约 1.5 体素）

        // 预览用的材质平均色（与 birch 去皮原木 / 黑色亚麻布贴图的均值一致）
        public const int BodyRgb = 0x967E5D;
        /// <summary>裹柄布条不额外染色：颜色由布纹贴图自带（以前这里是深灰，贴图再亮也会被压成黑）。</summary>
        public const int WrapRgb = 0xFFFFFF;

        /// <summary>刀柄组装变换：刀柄口沿长度轴的位置 + 上下/前后偏移 + 三个转角（绕刀柄口旋转）+ 上下镜像。</summary>
        public struct HXform
        {
            public float X, Y, Z;       // 体素
            public float RX, RY, RZ;    // 度
            public int Flip;            // 0 = 正常，1 = 上下镜像（沿刀柄厚度 Y 翻转，正面/背面缠带对调）
        }

        public readonly struct HBox
        {
            public readonly float X0, Y0, Z0, X1, Y1, Z1;
            public readonly float Rot, Ox, Oy, Oz;   // 绕 x–z 平面内的 (Ox, Oz) 旋转 Rot 度（Oy 只作记录）
            public readonly bool Wrap;

            public HBox(float x0, float y0, float z0, float x1, float y1, float z1,
                float rot, float ox, float oy, float oz, bool wrap)
            {
                X0 = x0; Y0 = y0; Z0 = z0; X1 = x1; Y1 = y1; Z1 = z1;
                Rot = rot; Ox = ox; Oy = oy; Oz = oz; Wrap = wrap;
            }
        }

        /// <summary>
        /// 裸柄专用补块：裹柄时柄口靠布条那层收口，不缠布就没人挡，
        /// 柄体（只到本地 x = −0.14）和刀身的裁切面（x = 0）之间会露出一段缝。
        /// 这块木头用刀柄口外廓（MouthHalfY/MouthHalfZ）从 −0.20 伸到 +0.10，
        /// 伸过去那 0.10 是压进刀身一点，避免两个面贴平出现接缝亮线。
        /// </summary>
        public static readonly HBox[] BareBoxes =
        {
            new HBox(-0.2000f, -0.5100f, -0.5100f, 0.1000f, 0.5100f, 0.7100f, 0f, 0f, 0f, 0f, false)
        };

        /// <summary>140 个方块（坐标单位 = 1 体素 = 1/16 格；本地 y = 厚度、z = 刀身宽度轴）。</summary>
        public static readonly HBox[] Boxes =
        {
            new HBox(-3.1150f, -0.4000f, -0.5000f, -0.1400f, 0.4000f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, false), // 柄体_护手段
            new HBox(-7.8150f, -0.4000f, -0.3500f, -2.9900f, 0.4000f, 0.8500f, 4.0000f, -0.7900f, 0.0000f, -0.7500f, false), // 柄体_柄尾段
            new HBox(-3.6050f, -0.4950f, 0.0000f, -2.1750f, -0.3950f, 0.2000f, 67.0000f, -2.8900f, -0.4450f, 0.1000f, true), // 裹柄_护手段正面斜缠A1
            new HBox(-3.6050f, -0.5000f, 0.0000f, -2.1750f, -0.4000f, 0.2000f, -67.0000f, -2.8900f, -0.4500f, 0.1000f, true), // 裹柄_护手段正面斜缠B1
            new HBox(-2.9800f, -0.4950f, 0.0000f, -1.5500f, -0.3950f, 0.2000f, 67.0000f, -2.2650f, -0.4450f, 0.1000f, true), // 裹柄_护手段正面斜缠A2
            new HBox(-2.9800f, -0.5000f, 0.0000f, -1.5500f, -0.4000f, 0.2000f, -67.0000f, -2.2650f, -0.4500f, 0.1000f, true), // 裹柄_护手段正面斜缠B2
            new HBox(-2.3550f, -0.4950f, 0.0000f, -0.9250f, -0.3950f, 0.2000f, 67.0000f, -1.6400f, -0.4450f, 0.1000f, true), // 裹柄_护手段正面斜缠A3
            new HBox(-2.3550f, -0.5000f, 0.0000f, -0.9250f, -0.4000f, 0.2000f, -67.0000f, -1.6400f, -0.4500f, 0.1000f, true), // 裹柄_护手段正面斜缠B3
            new HBox(-1.7300f, -0.4950f, 0.0000f, -0.3000f, -0.3950f, 0.2000f, 67.0000f, -1.0150f, -0.4450f, 0.1000f, true), // 裹柄_护手段正面斜缠A4
            new HBox(-1.7300f, -0.5000f, 0.0000f, -0.3000f, -0.4000f, 0.2000f, -67.0000f, -1.0150f, -0.4500f, 0.1000f, true), // 裹柄_护手段正面斜缠B4
            new HBox(-1.1050f, -0.4950f, 0.0000f, 0.3250f, -0.3950f, 0.2000f, 67.0000f, -0.3900f, -0.4450f, 0.1000f, true), // 裹柄_护手段正面斜缠A5
            new HBox(-1.1050f, -0.5000f, 0.0000f, 0.3250f, -0.4000f, 0.2000f, -67.0000f, -0.3900f, -0.4500f, 0.1000f, true), // 裹柄_护手段正面斜缠B5
            new HBox(-8.2834f, -0.4950f, -0.3215f, -6.8534f, -0.3950f, -0.1215f, 71.0000f, -7.5684f, -0.4450f, -0.2215f, true), // 裹柄_柄尾段正面斜缠A1
            new HBox(-8.2834f, -0.5000f, -0.3215f, -6.8534f, -0.4000f, -0.1215f, -63.0000f, -7.5684f, -0.4500f, -0.2215f, true), // 裹柄_柄尾段正面斜缠B1
            new HBox(-7.6750f, -0.4950f, -0.2790f, -6.2450f, -0.3950f, -0.0790f, 71.0000f, -6.9600f, -0.4450f, -0.1790f, true), // 裹柄_柄尾段正面斜缠A2
            new HBox(-7.6750f, -0.5000f, -0.2790f, -6.2450f, -0.4000f, -0.0790f, -63.0000f, -6.9600f, -0.4500f, -0.1790f, true), // 裹柄_柄尾段正面斜缠B2
            new HBox(-7.0667f, -0.4950f, -0.2365f, -5.6367f, -0.3950f, -0.0365f, 71.0000f, -6.3517f, -0.4450f, -0.1365f, true), // 裹柄_柄尾段正面斜缠A3
            new HBox(-7.0667f, -0.5000f, -0.2365f, -5.6367f, -0.4000f, -0.0365f, -63.0000f, -6.3517f, -0.4500f, -0.1365f, true), // 裹柄_柄尾段正面斜缠B3
            new HBox(-6.4583f, -0.4950f, -0.1939f, -5.0283f, -0.3950f, 0.0061f, 71.0000f, -5.7433f, -0.4450f, -0.0939f, true), // 裹柄_柄尾段正面斜缠A4
            new HBox(-6.4583f, -0.5000f, -0.1939f, -5.0283f, -0.4000f, 0.0061f, -63.0000f, -5.7433f, -0.4500f, -0.0939f, true), // 裹柄_柄尾段正面斜缠B4
            new HBox(-5.8500f, -0.4950f, -0.1514f, -4.4200f, -0.3950f, 0.0486f, 71.0000f, -5.1350f, -0.4450f, -0.0514f, true), // 裹柄_柄尾段正面斜缠A5
            new HBox(-5.8500f, -0.5000f, -0.1514f, -4.4200f, -0.4000f, 0.0486f, -63.0000f, -5.1350f, -0.4500f, -0.0514f, true), // 裹柄_柄尾段正面斜缠B5
            new HBox(-5.2417f, -0.4950f, -0.1089f, -3.8117f, -0.3950f, 0.0911f, 71.0000f, -4.5267f, -0.4450f, -0.0089f, true), // 裹柄_柄尾段正面斜缠A6
            new HBox(-5.2417f, -0.5000f, -0.1089f, -3.8117f, -0.4000f, 0.0911f, -63.0000f, -4.5267f, -0.4500f, -0.0089f, true), // 裹柄_柄尾段正面斜缠B6
            new HBox(-4.6333f, -0.4950f, -0.0663f, -3.2033f, -0.3950f, 0.1337f, 71.0000f, -3.9183f, -0.4450f, 0.0337f, true), // 裹柄_柄尾段正面斜缠A7
            new HBox(-4.6333f, -0.5000f, -0.0663f, -3.2033f, -0.4000f, 0.1337f, -63.0000f, -3.9183f, -0.4500f, 0.0337f, true), // 裹柄_柄尾段正面斜缠B7
            new HBox(-4.0250f, -0.4950f, -0.0238f, -2.5950f, -0.3950f, 0.1762f, 71.0000f, -3.3100f, -0.4450f, 0.0762f, true), // 裹柄_柄尾段正面斜缠A8
            new HBox(-4.0250f, -0.5000f, -0.0238f, -2.5950f, -0.4000f, 0.1762f, -63.0000f, -3.3100f, -0.4500f, 0.0762f, true), // 裹柄_柄尾段正面斜缠B8
            new HBox(-3.6050f, 0.3950f, 0.0000f, -2.1750f, 0.4950f, 0.2000f, 67.0000f, -2.8900f, 0.4450f, 0.1000f, true), // 裹柄_护手段背面斜缠A1
            new HBox(-3.6050f, 0.4000f, 0.0000f, -2.1750f, 0.5000f, 0.2000f, -67.0000f, -2.8900f, 0.4500f, 0.1000f, true), // 裹柄_护手段背面斜缠B1
            new HBox(-2.9800f, 0.3950f, 0.0000f, -1.5500f, 0.4950f, 0.2000f, 67.0000f, -2.2650f, 0.4450f, 0.1000f, true), // 裹柄_护手段背面斜缠A2
            new HBox(-2.9800f, 0.4000f, 0.0000f, -1.5500f, 0.5000f, 0.2000f, -67.0000f, -2.2650f, 0.4500f, 0.1000f, true), // 裹柄_护手段背面斜缠B2
            new HBox(-2.3550f, 0.3950f, 0.0000f, -0.9250f, 0.4950f, 0.2000f, 67.0000f, -1.6400f, 0.4450f, 0.1000f, true), // 裹柄_护手段背面斜缠A3
            new HBox(-2.3550f, 0.4000f, 0.0000f, -0.9250f, 0.5000f, 0.2000f, -67.0000f, -1.6400f, 0.4500f, 0.1000f, true), // 裹柄_护手段背面斜缠B3
            new HBox(-1.7300f, 0.3950f, 0.0000f, -0.3000f, 0.4950f, 0.2000f, 67.0000f, -1.0150f, 0.4450f, 0.1000f, true), // 裹柄_护手段背面斜缠A4
            new HBox(-1.7300f, 0.4000f, 0.0000f, -0.3000f, 0.5000f, 0.2000f, -67.0000f, -1.0150f, 0.4500f, 0.1000f, true), // 裹柄_护手段背面斜缠B4
            new HBox(-1.1050f, 0.3950f, 0.0000f, 0.3250f, 0.4950f, 0.2000f, 67.0000f, -0.3900f, 0.4450f, 0.1000f, true), // 裹柄_护手段背面斜缠A5
            new HBox(-1.1050f, 0.4000f, 0.0000f, 0.3250f, 0.5000f, 0.2000f, -67.0000f, -0.3900f, 0.4500f, 0.1000f, true), // 裹柄_护手段背面斜缠B5
            new HBox(-8.2834f, 0.3950f, -0.3215f, -6.8534f, 0.4950f, -0.1215f, 71.0000f, -7.5684f, 0.4450f, -0.2215f, true), // 裹柄_柄尾段背面斜缠A1
            new HBox(-8.2834f, 0.4000f, -0.3215f, -6.8534f, 0.5000f, -0.1215f, -63.0000f, -7.5684f, 0.4500f, -0.2215f, true), // 裹柄_柄尾段背面斜缠B1
            new HBox(-7.6750f, 0.3950f, -0.2790f, -6.2450f, 0.4950f, -0.0790f, 71.0000f, -6.9600f, 0.4450f, -0.1790f, true), // 裹柄_柄尾段背面斜缠A2
            new HBox(-7.6750f, 0.4000f, -0.2790f, -6.2450f, 0.5000f, -0.0790f, -63.0000f, -6.9600f, 0.4500f, -0.1790f, true), // 裹柄_柄尾段背面斜缠B2
            new HBox(-7.0667f, 0.3950f, -0.2365f, -5.6367f, 0.4950f, -0.0365f, 71.0000f, -6.3517f, 0.4450f, -0.1365f, true), // 裹柄_柄尾段背面斜缠A3
            new HBox(-7.0667f, 0.4000f, -0.2365f, -5.6367f, 0.5000f, -0.0365f, -63.0000f, -6.3517f, 0.4500f, -0.1365f, true), // 裹柄_柄尾段背面斜缠B3
            new HBox(-6.4583f, 0.3950f, -0.1939f, -5.0283f, 0.4950f, 0.0061f, 71.0000f, -5.7433f, 0.4450f, -0.0939f, true), // 裹柄_柄尾段背面斜缠A4
            new HBox(-6.4583f, 0.4000f, -0.1939f, -5.0283f, 0.5000f, 0.0061f, -63.0000f, -5.7433f, 0.4500f, -0.0939f, true), // 裹柄_柄尾段背面斜缠B4
            new HBox(-5.8500f, 0.3950f, -0.1514f, -4.4200f, 0.4950f, 0.0486f, 71.0000f, -5.1350f, 0.4450f, -0.0514f, true), // 裹柄_柄尾段背面斜缠A5
            new HBox(-5.8500f, 0.4000f, -0.1514f, -4.4200f, 0.5000f, 0.0486f, -63.0000f, -5.1350f, 0.4500f, -0.0514f, true), // 裹柄_柄尾段背面斜缠B5
            new HBox(-5.2417f, 0.3950f, -0.1089f, -3.8117f, 0.4950f, 0.0911f, 71.0000f, -4.5267f, 0.4450f, -0.0089f, true), // 裹柄_柄尾段背面斜缠A6
            new HBox(-5.2417f, 0.4000f, -0.1089f, -3.8117f, 0.5000f, 0.0911f, -63.0000f, -4.5267f, 0.4500f, -0.0089f, true), // 裹柄_柄尾段背面斜缠B6
            new HBox(-4.6333f, 0.3950f, -0.0663f, -3.2033f, 0.4950f, 0.1337f, 71.0000f, -3.9183f, 0.4450f, 0.0337f, true), // 裹柄_柄尾段背面斜缠A7
            new HBox(-4.6333f, 0.4000f, -0.0663f, -3.2033f, 0.5000f, 0.1337f, -63.0000f, -3.9183f, 0.4500f, 0.0337f, true), // 裹柄_柄尾段背面斜缠B7
            new HBox(-4.0250f, 0.3950f, -0.0238f, -2.5950f, 0.4950f, 0.1762f, 71.0000f, -3.3100f, 0.4450f, 0.0762f, true), // 裹柄_柄尾段背面斜缠A8
            new HBox(-4.0250f, 0.4000f, -0.0238f, -2.5950f, 0.5000f, 0.1762f, -63.0000f, -3.3100f, 0.4500f, 0.0762f, true), // 裹柄_柄尾段背面斜缠B8
            new HBox(-3.0500f, -0.4930f, 0.3400f, -2.7300f, -0.3970f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片上1
            new HBox(-3.0500f, -0.4930f, -0.5000f, -2.7300f, -0.3970f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片下1
            new HBox(-2.4250f, -0.4930f, 0.3400f, -2.1050f, -0.3970f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片上2
            new HBox(-2.4250f, -0.4930f, -0.5000f, -2.1050f, -0.3970f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片下2
            new HBox(-1.8000f, -0.4930f, 0.3400f, -1.4800f, -0.3970f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片上3
            new HBox(-1.8000f, -0.4930f, -0.5000f, -1.4800f, -0.3970f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片下3
            new HBox(-1.1750f, -0.4930f, 0.3400f, -0.8550f, -0.3970f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片上4
            new HBox(-1.1750f, -0.4930f, -0.5000f, -0.8550f, -0.3970f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片下4
            new HBox(-0.5500f, -0.4930f, 0.3400f, -0.2300f, -0.3970f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片上5
            new HBox(-0.5500f, -0.4930f, -0.5000f, -0.2300f, -0.3970f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段正面交叉压片下5
            new HBox(-7.7577f, -0.4930f, 0.0174f, -7.4377f, -0.3970f, 0.3774f, 4.0000f, -7.5977f, -0.4450f, 0.1974f, true), // 裹柄_柄尾段正面交叉压片上1
            new HBox(-7.6991f, -0.4930f, -0.8205f, -7.3791f, -0.3970f, -0.4605f, 4.0000f, -7.5391f, -0.4450f, -0.6405f, true), // 裹柄_柄尾段正面交叉压片下1
            new HBox(-7.1493f, -0.4930f, 0.0600f, -6.8293f, -0.3970f, 0.4200f, 4.0000f, -6.9893f, -0.4450f, 0.2400f, true), // 裹柄_柄尾段正面交叉压片上2
            new HBox(-7.0907f, -0.4930f, -0.7780f, -6.7707f, -0.3970f, -0.4180f, 4.0000f, -6.9307f, -0.4450f, -0.5980f, true), // 裹柄_柄尾段正面交叉压片下2
            new HBox(-6.5410f, -0.4930f, 0.1025f, -6.2210f, -0.3970f, 0.4625f, 4.0000f, -6.3810f, -0.4450f, 0.2825f, true), // 裹柄_柄尾段正面交叉压片上3
            new HBox(-6.4824f, -0.4930f, -0.7354f, -6.1624f, -0.3970f, -0.3754f, 4.0000f, -6.3224f, -0.4450f, -0.5554f, true), // 裹柄_柄尾段正面交叉压片下3
            new HBox(-5.9326f, -0.4930f, 0.1450f, -5.6126f, -0.3970f, 0.5050f, 4.0000f, -5.7726f, -0.4450f, 0.3250f, true), // 裹柄_柄尾段正面交叉压片上4
            new HBox(-5.8740f, -0.4930f, -0.6929f, -5.5540f, -0.3970f, -0.3329f, 4.0000f, -5.7140f, -0.4450f, -0.5129f, true), // 裹柄_柄尾段正面交叉压片下4
            new HBox(-5.3243f, -0.4930f, 0.1876f, -5.0043f, -0.3970f, 0.5476f, 4.0000f, -5.1643f, -0.4450f, 0.3676f, true), // 裹柄_柄尾段正面交叉压片上5
            new HBox(-5.2657f, -0.4930f, -0.6504f, -4.9457f, -0.3970f, -0.2904f, 4.0000f, -5.1057f, -0.4450f, -0.4704f, true), // 裹柄_柄尾段正面交叉压片下5
            new HBox(-4.7160f, -0.4930f, 0.2301f, -4.3960f, -0.3970f, 0.5901f, 4.0000f, -4.5560f, -0.4450f, 0.4101f, true), // 裹柄_柄尾段正面交叉压片上6
            new HBox(-4.6574f, -0.4930f, -0.6078f, -4.3374f, -0.3970f, -0.2478f, 4.0000f, -4.4974f, -0.4450f, -0.4278f, true), // 裹柄_柄尾段正面交叉压片下6
            new HBox(-4.1076f, -0.4930f, 0.2727f, -3.7876f, -0.3970f, 0.6327f, 4.0000f, -3.9476f, -0.4450f, 0.4527f, true), // 裹柄_柄尾段正面交叉压片上7
            new HBox(-4.0490f, -0.4930f, -0.5653f, -3.7290f, -0.3970f, -0.2053f, 4.0000f, -3.8890f, -0.4450f, -0.3853f, true), // 裹柄_柄尾段正面交叉压片下7
            new HBox(-3.4993f, -0.4930f, 0.3152f, -3.1793f, -0.3970f, 0.6752f, 4.0000f, -3.3393f, -0.4450f, 0.4952f, true), // 裹柄_柄尾段正面交叉压片上8
            new HBox(-3.4407f, -0.4930f, -0.5227f, -3.1207f, -0.3970f, -0.1627f, 4.0000f, -3.2807f, -0.4450f, -0.3427f, true), // 裹柄_柄尾段正面交叉压片下8
            new HBox(-3.0500f, 0.3970f, 0.3400f, -2.7300f, 0.4930f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片上1
            new HBox(-3.0500f, 0.3970f, -0.5000f, -2.7300f, 0.4930f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片下1
            new HBox(-2.4250f, 0.3970f, 0.3400f, -2.1050f, 0.4930f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片上2
            new HBox(-2.4250f, 0.3970f, -0.5000f, -2.1050f, 0.4930f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片下2
            new HBox(-1.8000f, 0.3970f, 0.3400f, -1.4800f, 0.4930f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片上3
            new HBox(-1.8000f, 0.3970f, -0.5000f, -1.4800f, 0.4930f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片下3
            new HBox(-1.1750f, 0.3970f, 0.3400f, -0.8550f, 0.4930f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片上4
            new HBox(-1.1750f, 0.3970f, -0.5000f, -0.8550f, 0.4930f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片下4
            new HBox(-0.5500f, 0.3970f, 0.3400f, -0.2300f, 0.4930f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片上5
            new HBox(-0.5500f, 0.3970f, -0.5000f, -0.2300f, 0.4930f, -0.1400f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段背面交叉压片下5
            new HBox(-7.7577f, 0.3970f, 0.0174f, -7.4377f, 0.4930f, 0.3774f, 4.0000f, -7.5977f, 0.4450f, 0.1974f, true), // 裹柄_柄尾段背面交叉压片上1
            new HBox(-7.6991f, 0.3970f, -0.8205f, -7.3791f, 0.4930f, -0.4605f, 4.0000f, -7.5391f, 0.4450f, -0.6405f, true), // 裹柄_柄尾段背面交叉压片下1
            new HBox(-7.1493f, 0.3970f, 0.0600f, -6.8293f, 0.4930f, 0.4200f, 4.0000f, -6.9893f, 0.4450f, 0.2400f, true), // 裹柄_柄尾段背面交叉压片上2
            new HBox(-7.0907f, 0.3970f, -0.7780f, -6.7707f, 0.4930f, -0.4180f, 4.0000f, -6.9307f, 0.4450f, -0.5980f, true), // 裹柄_柄尾段背面交叉压片下2
            new HBox(-6.5410f, 0.3970f, 0.1025f, -6.2210f, 0.4930f, 0.4625f, 4.0000f, -6.3810f, 0.4450f, 0.2825f, true), // 裹柄_柄尾段背面交叉压片上3
            new HBox(-6.4824f, 0.3970f, -0.7354f, -6.1624f, 0.4930f, -0.3754f, 4.0000f, -6.3224f, 0.4450f, -0.5554f, true), // 裹柄_柄尾段背面交叉压片下3
            new HBox(-5.9326f, 0.3970f, 0.1450f, -5.6126f, 0.4930f, 0.5050f, 4.0000f, -5.7726f, 0.4450f, 0.3250f, true), // 裹柄_柄尾段背面交叉压片上4
            new HBox(-5.8740f, 0.3970f, -0.6929f, -5.5540f, 0.4930f, -0.3329f, 4.0000f, -5.7140f, 0.4450f, -0.5129f, true), // 裹柄_柄尾段背面交叉压片下4
            new HBox(-5.3243f, 0.3970f, 0.1876f, -5.0043f, 0.4930f, 0.5476f, 4.0000f, -5.1643f, 0.4450f, 0.3676f, true), // 裹柄_柄尾段背面交叉压片上5
            new HBox(-5.2657f, 0.3970f, -0.6504f, -4.9457f, 0.4930f, -0.2904f, 4.0000f, -5.1057f, 0.4450f, -0.4704f, true), // 裹柄_柄尾段背面交叉压片下5
            new HBox(-4.7160f, 0.3970f, 0.2301f, -4.3960f, 0.4930f, 0.5901f, 4.0000f, -4.5560f, 0.4450f, 0.4101f, true), // 裹柄_柄尾段背面交叉压片上6
            new HBox(-4.6574f, 0.3970f, -0.6078f, -4.3374f, 0.4930f, -0.2478f, 4.0000f, -4.4974f, 0.4450f, -0.4278f, true), // 裹柄_柄尾段背面交叉压片下6
            new HBox(-4.1076f, 0.3970f, 0.2727f, -3.7876f, 0.4930f, 0.6327f, 4.0000f, -3.9476f, 0.4450f, 0.4527f, true), // 裹柄_柄尾段背面交叉压片上7
            new HBox(-4.0490f, 0.3970f, -0.5653f, -3.7290f, 0.4930f, -0.2053f, 4.0000f, -3.8890f, 0.4450f, -0.3853f, true), // 裹柄_柄尾段背面交叉压片下7
            new HBox(-3.4993f, 0.3970f, 0.3152f, -3.1793f, 0.4930f, 0.6752f, 4.0000f, -3.3393f, 0.4450f, 0.4952f, true), // 裹柄_柄尾段背面交叉压片上8
            new HBox(-3.4407f, 0.3970f, -0.5227f, -3.1207f, 0.4930f, -0.1627f, 4.0000f, -3.2807f, 0.4450f, -0.3427f, true), // 裹柄_柄尾段背面交叉压片下8
            new HBox(-2.9200f, -0.5050f, 0.7000f, -0.3600f, 0.5050f, 0.8000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段上缘带
            new HBox(-2.9200f, -0.5050f, -0.6000f, -0.3600f, 0.5050f, -0.5000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段下缘带
            new HBox(-7.6440f, -0.5050f, 0.5293f, -3.2240f, 0.5050f, 0.6293f, 4.0000f, -5.4340f, 0.0000f, 0.5793f, true), // 裹柄_柄尾段上缘带
            new HBox(-7.5534f, -0.5050f, -0.7675f, -3.1334f, 0.5050f, -0.6675f, 4.0000f, -5.3434f, 0.0000f, -0.7175f, true), // 裹柄_柄尾段下缘带
            new HBox(-2.4050f, -0.5100f, 0.8000f, -2.1250f, 0.5100f, 0.8500f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段上缘结1
            new HBox(-2.4050f, -0.5100f, -0.6500f, -2.1250f, 0.5100f, -0.6000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段下缘结1
            new HBox(-1.7800f, -0.5100f, 0.8000f, -1.5000f, 0.5100f, 0.8500f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段上缘结2
            new HBox(-1.7800f, -0.5100f, -0.6500f, -1.5000f, 0.5100f, -0.6000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段下缘结2
            new HBox(-1.1550f, -0.5100f, 0.8000f, -0.8750f, 0.5100f, 0.8500f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段上缘结3
            new HBox(-1.1550f, -0.5100f, -0.6500f, -0.8750f, 0.5100f, -0.6000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手段下缘结3
            new HBox(-7.1506f, -0.5100f, 0.5192f, -6.8706f, 0.5100f, 0.5692f, 4.0000f, -7.0106f, 0.0000f, 0.5442f, true), // 裹柄_柄尾段上缘结1
            new HBox(-7.0495f, -0.5100f, -0.9272f, -6.7695f, 0.5100f, -0.8772f, 4.0000f, -6.9095f, 0.0000f, -0.9022f, true), // 裹柄_柄尾段下缘结1
            new HBox(-6.5423f, -0.5100f, 0.5618f, -6.2623f, 0.5100f, 0.6118f, 4.0000f, -6.4023f, 0.0000f, 0.5868f, true), // 裹柄_柄尾段上缘结2
            new HBox(-6.4411f, -0.5100f, -0.8847f, -6.1611f, 0.5100f, -0.8347f, 4.0000f, -6.3011f, 0.0000f, -0.8597f, true), // 裹柄_柄尾段下缘结2
            new HBox(-5.9339f, -0.5100f, 0.6043f, -5.6539f, 0.5100f, 0.6543f, 4.0000f, -5.7939f, 0.0000f, 0.6293f, true), // 裹柄_柄尾段上缘结3
            new HBox(-5.8328f, -0.5100f, -0.8422f, -5.5528f, 0.5100f, -0.7922f, 4.0000f, -5.6928f, 0.0000f, -0.8172f, true), // 裹柄_柄尾段下缘结3
            new HBox(-5.3256f, -0.5100f, 0.6468f, -5.0456f, 0.5100f, 0.6968f, 4.0000f, -5.1856f, 0.0000f, 0.6718f, true), // 裹柄_柄尾段上缘结4
            new HBox(-5.2244f, -0.5100f, -0.7996f, -4.9444f, 0.5100f, -0.7496f, 4.0000f, -5.0844f, 0.0000f, -0.7746f, true), // 裹柄_柄尾段下缘结4
            new HBox(-4.7172f, -0.5100f, 0.6894f, -4.4372f, 0.5100f, 0.7394f, 4.0000f, -4.5772f, 0.0000f, 0.7144f, true), // 裹柄_柄尾段上缘结5
            new HBox(-4.6161f, -0.5100f, -0.7571f, -4.3361f, 0.5100f, -0.7071f, 4.0000f, -4.4761f, 0.0000f, -0.7321f, true), // 裹柄_柄尾段下缘结5
            new HBox(-4.1089f, -0.5100f, 0.7319f, -3.8289f, 0.5100f, 0.7819f, 4.0000f, -3.9689f, 0.0000f, 0.7569f, true), // 裹柄_柄尾段上缘结6
            new HBox(-4.0077f, -0.5100f, -0.7145f, -3.7277f, 0.5100f, -0.6645f, 4.0000f, -3.8677f, 0.0000f, -0.6895f, true), // 裹柄_柄尾段下缘结6
            new HBox(-0.3900f, -0.5100f, -0.5000f, 0.0000f, -0.4000f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手端箍_正面
            new HBox(-0.3900f, 0.4000f, -0.5000f, 0.0000f, 0.5100f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手端箍_背面
            new HBox(-0.3800f, -0.5100f, 0.7000f, -0.0100f, 0.5100f, 0.8100f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手端箍_上
            new HBox(-0.3800f, -0.5100f, -0.6100f, -0.0100f, 0.5100f, -0.5000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_护手端箍_下
            new HBox(-3.3100f, -0.5100f, -0.5000f, -2.8900f, -0.4000f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_中箍_正面
            new HBox(-3.3100f, 0.4000f, -0.5000f, -2.8900f, 0.5100f, 0.7000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_中箍_背面
            new HBox(-3.3000f, -0.5100f, 0.7000f, -2.9000f, 0.5100f, 0.8100f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_中箍_上
            new HBox(-3.3000f, -0.5100f, -0.6100f, -2.9000f, 0.5100f, -0.5000f, 0.0000f, -0.1400f, 0.0000f, -1.0000f, true), // 裹柄_中箍_下
            new HBox(-7.9729f, -0.5100f, -0.8357f, -7.5679f, -0.4000f, 0.3643f, 4.0000f, -7.7704f, -0.4550f, -0.2357f, true), // 裹柄_柄尾端箍_正面
            new HBox(-7.9729f, 0.4000f, -0.8357f, -7.5679f, 0.5100f, 0.3643f, 4.0000f, -7.7704f, 0.4550f, -0.2357f, true), // 裹柄_柄尾端箍_背面
            new HBox(-8.0086f, -0.5100f, 0.3627f, -7.6236f, 0.5100f, 0.4727f, 4.0000f, -7.8161f, 0.0000f, 0.4177f, true), // 裹柄_柄尾端箍_上
            new HBox(-7.9172f, -0.5100f, -0.9441f, -7.5322f, 0.5100f, -0.8341f, 4.0000f, -7.7247f, 0.0000f, -0.8891f, true), // 裹柄_柄尾端箍_下
        };

        private static readonly int[][] FaceVerts =
        {
            new[] { 1, 3, 7, 5 },   // +X
            new[] { 0, 4, 6, 2 },   // -X
            new[] { 2, 6, 7, 3 },   // +Y
            new[] { 0, 1, 5, 4 },   // -Y
            new[] { 4, 5, 7, 6 },   // +Z
            new[] { 0, 2, 3, 1 },   // -Z
        };

        private static readonly float[][] FaceNormals =
        {
            new[] { 1f, 0f, 0f },
            new[] { -1f, 0f, 0f },
            new[] { 0f, 1f, 0f },
            new[] { 0f, -1f, 0f },
            new[] { 0f, 0f, 1f },
            new[] { 0f, 0f, -1f },
        };

        private static readonly float[] QuadU = { 0f, 1f, 1f, 0f };
        private static readonly float[] QuadV = { 0f, 0f, 1f, 1f };

        /// <summary>这件物品现在该不该画刀柄：成品武器都有；胚料要装完柄（StageHandled）才有。</summary>
        public static bool HasHandle(ItemStack stack)
        {
            if (stack?.Attributes == null) return false;
            if (stack.Collectible is ItemForgedWeapon) return true;
            if (ForgeDemo.IsBillet(stack)) return ForgeDemo.GetStage(stack) >= ForgeDemo.StageHandled;
            return false;
        }

        /// <summary>读组装位置（体素）；没有属性时按默认口位。</summary>
        public static float RawXOf(ItemStack stack)
            => stack?.Attributes == null ? DefaultX : stack.Attributes.GetFloat(Attr, DefaultX);

        /// <summary>夹到有效范围并吸附到 1/4 体素：0 = 刀柄口贴齐刀柄端，最大 = 刀身至少留 1 体素在外。</summary>
        public static float ClampX(WeaponGeometry.Packed p, float x) => ClampX(p.Len, x);

        public static float ClampX(int len, float x)
        {
            float max = Math.Max(0f, len - 1f);
            if (float.IsNaN(x) || float.IsInfinity(x)) x = 0f;
            x = (float)Math.Round(x / ShiftStep) * ShiftStep;
            if (x < 0f) x = 0f;
            if (x > max) x = max;
            return x;
        }

        public static float ClampShift(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            v = (float)Math.Round(v / ShiftStep) * ShiftStep;
            if (v < -MaxShift) v = -MaxShift;
            if (v > MaxShift) v = MaxShift;
            return v;
        }

        public static float ClampAngle(float a)
        {
            if (float.IsNaN(a) || float.IsInfinity(a)) a = 0f;
            a = (float)Math.Round(a / AngleStep) * AngleStep;
            if (a < -MaxAngle) a = -MaxAngle;
            if (a > MaxAngle) a = MaxAngle;
            return a;
        }

        public static HXform Clamp(WeaponGeometry.Packed p, HXform t) => Clamp(p.Len, t);

        public static HXform Clamp(int len, HXform t)
        {
            t.X = ClampX(len, t.X);
            t.Y = ClampShift(t.Y);
            t.Z = ClampShift(t.Z);
            t.RX = ClampAngle(t.RX);
            t.RY = ClampAngle(t.RY);
            t.RZ = ClampAngle(t.RZ);
            t.Flip = t.Flip != 0 ? 1 : 0;
            return t;
        }

        /// <summary>默认变换：刀柄口套在 DefaultX，无偏移无旋转。</summary>
        public static HXform DefaultOf(WeaponGeometry.Packed p)
            => Clamp(p, new HXform { X = Katana.DefaultX });

        /// <summary>按柄种类取默认变换：柄口套在该种类的 DefaultX，无偏移无旋转。</summary>
        public static HXform DefaultOf(HandleDef d, WeaponGeometry.Packed p)
            => Clamp(p, new HXform { X = (d ?? Katana).DefaultX });

        /// <summary>读这一件存下来的完整刀柄变换（没写过就按默认口位，偏移/角度为 0）。</summary>
        public static HXform Of(ItemStack stack, WeaponGeometry.Packed p)
        {
            HandleDef d = DefOf(stack);
            var t = new HXform { X = d.DefaultX };
            if (stack?.Attributes != null)
            {
                t.X = stack.Attributes.GetFloat(Attr, d.DefaultX);
                t.Y = stack.Attributes.GetFloat(AttrY, 0f);
                t.Z = stack.Attributes.GetFloat(AttrZ, 0f);
                t.RX = stack.Attributes.GetFloat(AttrRX, 0f);
                t.RY = stack.Attributes.GetFloat(AttrRY, 0f);
                t.RZ = stack.Attributes.GetFloat(AttrRZ, 0f);
                t.Flip = stack.Attributes.GetInt(AttrFlip, 0) != 0 ? 1 : 0;
            }
            return Clamp(p, t);
        }

        public static void Save(ItemStack stack, HXform t)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.SetFloat(Attr, t.X);
            stack.Attributes.SetFloat(AttrY, t.Y);
            stack.Attributes.SetFloat(AttrZ, t.Z);
            stack.Attributes.SetFloat(AttrRX, t.RX);
            stack.Attributes.SetFloat(AttrRY, t.RY);
            stack.Attributes.SetFloat(AttrRZ, t.RZ);
            stack.Attributes.SetInt(AttrFlip, t.Flip != 0 ? 1 : 0);
        }

        /// <summary>缓存键用签名：六个量 + 上下镜像 + 是否裹柄 + 有没有柄数据，都要进键，否则改完网格不重建。</summary>
        public static string RawSigOf(ItemStack stack)
        {
            if (stack?.Attributes == null) return "d";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            // 木种、裹布色、贴图取值版本都要进键：换了刀柄/换了布料必须重建网格，
            // 否则会一直显示上一把刀柄的贴图（灰布显示成别的颜色就是这么来的）
            return string.Format(inv,
                "{0:0.###},{1:0.###},{2:0.###},{3:0.###},{4:0.###},{5:0.###},{6},w{7},h{8},b{9},c{10},k{11},v{12}",
                RawXOf(stack),
                stack.Attributes.GetFloat(AttrY, 0f),
                stack.Attributes.GetFloat(AttrZ, 0f),
                stack.Attributes.GetFloat(AttrRX, 0f),
                stack.Attributes.GetFloat(AttrRY, 0f),
                stack.Attributes.GetFloat(AttrRZ, 0f),
                stack.Attributes.GetInt(AttrFlip, 0) != 0 ? 1 : 0,
                HandleBonusApi.IsWrapped(stack) ? 1 : 0,
                HandleBonusApi.HasHandleData(stack) ? 1 : 0,
                stack.Attributes.GetString(HandleBonusApi.WoodAttr, "-") ?? "-",
                HandleBonusApi.WrapColorOf(stack) ?? "-",
                DefOf(stack).Kind,
                TexLogicVersion);
        }

        /// <summary>刀柄贴图取值逻辑的版本号，逻辑一改就要加，好让旧缓存网格强制重建。</summary>
        public const int TexLogicVersion = 2;

        public static float XOf(ItemStack stack, WeaponGeometry.Packed p)
            => ClampX(p, RawXOf(stack));

        public static void SetX(ItemStack stack, float x)
        {
            if (stack?.Attributes == null) return;
            stack.Attributes.SetFloat(Attr, x);
        }

        /// <summary>刀柄握点（刀柄中点）在打包坐标里的 x：手持/摆放时把它锚到固定握点。</summary>
        public static float GripCenterX(float handleX) => handleX - Length * 0.5f;

        /// <summary>按柄种类取握点 x（长柄的握点比日本刀柄远得多，必须按各自的 Length 算）。</summary>
        public static float GripCenterX(HandleDef d, float handleX)
            => handleX - (d != null ? d.Length : Length) * 0.5f;

        /// <summary>
        /// 把刀柄局部坐标（相对刀柄口，已含方块自身 x–z 平面转角）变换成预览/打包坐标（体素）：
        /// 先绕刀柄口旋转（RX→RY→RZ），再平移到刀身中轴 + 位置偏移。
        /// </summary>
        public static void TransformPoint(in HXform t, float ycVox, float zcVox,
            float lx, float ly, float lz, out float wx, out float wy, out float wz)
        {
            // 上下翻面：绕刀柄长度轴转 180°（y、z 同时取反）。刀柄厚度方向本身左右对称，
// 单翻 y 看不出任何区别；转 180° 后柄尾微弯与端箍偏置会翻到另一边，预览里能直接看到。
            if (t.Flip != 0) { ly = -ly; lz = -lz; }
            RotateDir(t, lx, ly, lz, out float rx, out float ry, out float rz);
            wx = t.X + rx;
            wy = ycVox + t.Y + ry;
            wz = zcVox + t.Z + rz;
        }

        /// <summary>方向向量按整体转角（RX→RY→RZ）旋转，不平移。</summary>
        public static void RotateDir(in HXform t, float vx, float vy, float vz,
            out float ox, out float oy, out float oz)
        {
            float rad = t.RX * (float)Math.PI / 180f;
            float c = (float)Math.Cos(rad), s = (float)Math.Sin(rad);
            float y1 = vy * c - vz * s;
            float z1 = vy * s + vz * c;

            rad = t.RY * (float)Math.PI / 180f;
            c = (float)Math.Cos(rad); s = (float)Math.Sin(rad);
            float x2 = vx * c + z1 * s;
            float z2 = -vx * s + z1 * c;

            rad = t.RZ * (float)Math.PI / 180f;
            c = (float)Math.Cos(rad); s = (float)Math.Sin(rad);
            ox = x2 * c - y1 * s;
            oy = x2 * s + y1 * c;
            oz = z2;
        }

        /// <summary>第 ci 个角（0..7，位 0=x、1=y、2=z 取上界）的预览坐标（体素）。</summary>
        public static void BoxCorner(in HBox b, in HXform t, float ycVox, float zcVox, int ci,
            out float wx, out float wy, out float wz)
            => BoxCorner(Katana, b, t, ycVox, zcVox, ci, out wx, out wy, out wz);

        /// <summary>按指定柄种类取缩放：第 ci 个角（0..7，位 0=x、1=y、2=z 取上界）的预览坐标（体素）。</summary>
        public static void BoxCorner(in HandleDef d, in HBox b, in HXform t, float ycVox, float zcVox, int ci,
            out float wx, out float wy, out float wz)
        {
            float lx = (ci & 1) == 0 ? b.X0 : b.X1;
            float ly = (ci & 2) == 0 ? b.Y0 : b.Y1;
            float lz = (ci & 4) == 0 ? b.Z0 : b.Z1;
            if (Math.Abs(b.Rot) > 1e-4f)
            {
                float rad = b.Rot * (float)Math.PI / 180f;
                float c = (float)Math.Cos(rad), s = (float)Math.Sin(rad);
                float dx = lx - b.Ox, dz = lz - b.Oz;
                lx = b.Ox + dx * c - dz * s;
                lz = b.Oz + dx * s + dz * c;
            }
            // HBox 原始数据保持建模单位，这里统一乘缩放系数（旋转后再等比缩放等价）
            float sc = d != null ? d.Scale : Scale;
            lx *= sc; ly *= sc; lz *= sc;
            TransformPoint(t, ycVox, zcVox, lx, ly, lz, out wx, out wy, out wz);
        }

        /// <summary>方块面法线：先套方块自身（x–z 平面）旋转，再套整体转角。</summary>
        public static void BoxNormal(in HBox b, in HXform t, float nx, float ny, float nz,
            out float ox, out float oy, out float oz)
        {
            if (Math.Abs(b.Rot) > 1e-4f)
            {
                float rad = b.Rot * (float)Math.PI / 180f;
                float c = (float)Math.Cos(rad), s = (float)Math.Sin(rad);
                float rnx = nx * c - nz * s;
                float rnz = nx * s + nz * c;
                nx = rnx; nz = rnz;
            }
            if (t.Flip != 0) { ny = -ny; nz = -nz; }
            RotateDir(t, nx, ny, nz, out ox, out oy, out oz);
        }

        /// <summary>握点（刀柄中点）在打包/预览坐标（体素）里的位置。</summary>
        public static void GripWorldVox(in HXform t, float ycVox, float zcVox,
            out float gx, out float gy, out float gz)
            => GripWorldVox(Katana, t, ycVox, zcVox, out gx, out gy, out gz);

        /// <summary>按柄种类取握点（柄中点）在打包/预览坐标（体素）里的位置。</summary>
        public static void GripWorldVox(in HandleDef d, in HXform t, float ycVox, float zcVox,
            out float gx, out float gy, out float gz)
            => TransformPoint(t, ycVox, zcVox, -(d != null ? d.Length : Length) * 0.5f, 0f, 0f,
                out gx, out gy, out gz);

        /// <summary>
        /// 刀柄本体的贴图：装上去的刀柄是什么木，就取什么木的去皮木纹。
        /// 每个木种在 edgeproxy 的 textures 里各登记了一份（开局和别的贴图一起入册，
        /// 运行期才能直接拿到图集坐标）。老武器没记木种、或木种没登记过，退回固定的 body 贴图。
        /// </summary>
        private static TextureAtlasPosition BodyTexture(ICoreClientAPI capi, ItemStack stack, TextureAtlasPosition fallback)
        {
            string wood = stack?.Attributes?.GetString(HandleBonusApi.WoodAttr, null);
            string key = string.IsNullOrEmpty(wood) ? "handlebody" : "handlebody-" + wood.ToLowerInvariant();
            TextureAtlasPosition p = string.IsNullOrEmpty(wood) ? null : ProxyTexture(capi, key, null);
            Diag.Log(capi, "body-tex-" + key + (p != null ? "-ok" : "-miss"),
                "柄木=" + (string.IsNullOrEmpty(wood) ? "无记录" : wood) + " 取图=" + key
                + (p != null ? " 命中" : " 未命中，退回固定柄体图"));
            if (p != null) return p;
            return ProxyTexture(capi, "handlebody", fallback);
        }

        /// <summary>
        /// 裹柄布条的贴图：缠的是什么布就取什么布的布纹（edgeproxy 里按颜色各登记一份），
        /// 没登记过的布色才退回固定的 wrap 图。裸柄不会走到这里。
        /// </summary>
        private static TextureAtlasPosition WrapTexture(ICoreClientAPI capi, ItemStack stack, TextureAtlasPosition fallback)
        {
            string cloth = HandleBonusApi.WrapColorOf(stack);
            string key = string.IsNullOrEmpty(cloth) ? "handlewrap" : "handlewrap-" + cloth.ToLowerInvariant();
            TextureAtlasPosition p = string.IsNullOrEmpty(cloth) ? null : ProxyTexture(capi, key, null);
            Diag.Log(capi, "wrap-tex-" + key + (p != null ? "-ok" : "-miss"),
                "裹布色=" + (string.IsNullOrEmpty(cloth) ? "无记录" : cloth) + " 取图=" + key
                + (p != null ? " 命中" : " 未命中，退回固定 wrap 图"));
            if (p != null) return p;
            return ProxyTexture(capi, "handlewrap", fallback);
        }

        private static TextureAtlasPosition ProxyTexture(ICoreClientAPI capi, string key, TextureAtlasPosition fallback)
        {
            try
            {
                Block proxy = capi.World.GetBlock(new AssetLocation("freeforge:edgeproxy"));
                if (proxy != null)
                {
                    TextureAtlasPosition p = capi.BlockTextureAtlas.GetPosition(proxy, key, true);
                    TextureAtlasPosition unk = capi.BlockTextureAtlas.UnknownTexturePosition;
                    bool isUnknown = unk != null && p != null
                        && p.atlasTextureId == unk.atlasTextureId
                        && Math.Abs(p.x1 - unk.x1) < 1e-6f
                        && Math.Abs(p.y1 - unk.y1) < 1e-6f;
                    if (p != null && !isUnknown) return p;
                }
            }
            catch
            {
                // 贴图缺失时退回刀身贴图
            }
            return fallback;
        }

        // ───────────── 柄种类：长柄与日本刀柄共用同一套组装/装柄/姿态/加成逻辑，只换几何与尺寸数据 ─────────────

        /// <summary>
        /// 一种柄的全部数据。装柄、姿态、加成、预览的代码都不区分柄种类，
        /// 差别只有这里：方块表、缩放、总长、外廓、默认口位、预览平均色。
        /// 接新柄 = 再加一个 HandleDef 并在 defs 里登记 + 对应的 itemtype，其它代码不用动。
        /// </summary>
        public sealed class HandleDef
        {
            /// <summary>种类名，取自物品码 handle-{kind}-...，例如 "katana" / "long"。</summary>
            public string Kind;
            public HBox[] Boxes;
            public HBox[] BareBoxes;
            public float Scale = 1f;
            /// <summary>柄总长（体素，已含 Scale），握点取它的中点。</summary>
            public float Length;
            /// <summary>整柄外廓半宽（厚度方向 / 宽度方向）。</summary>
            public float HalfY, HalfZ;
            /// <summary>柄口（插到刀身那一端）的外廓，用于裁掉插进去那截。</summary>
            public float MouthHalfY, MouthHalfZ, MouthCenterZ;
            /// <summary>默认口位（柄口沿刀身长度轴的位置）。</summary>
            public float DefaultX;
            /// <summary>预览用的柄体/裹布平均色。</summary>
            public int BodyRgb, WrapRgb;
            /// <summary>
            /// 贴图按"位置 / 16 体素"逐体素取（和刀身同一套），不会把整张木纹拉长成条纹。
            /// 开了以后长面会按 1 体素一段细分，超过一块贴图长度的柄也不会出现接缝。
            /// </summary>
            public bool UvPerVoxel;
        }

        /// <summary>日本刀柄（现有那套，数据就是本类上面的常量与 Boxes）。</summary>
        public static readonly HandleDef Katana = new HandleDef
        {
            Kind = "katana",
            Boxes = Boxes,
            BareBoxes = BareBoxes,
            Scale = Scale,
            Length = Length,
            HalfY = HalfY,
            HalfZ = HalfZ,
            MouthHalfY = MouthHalfY,
            MouthHalfZ = MouthHalfZ,
            MouthCenterZ = MouthCenterZ,
            DefaultX = DefaultX,
            BodyRgb = BodyRgb,
            WrapRgb = WrapRgb
        };

        private static readonly System.Collections.Generic.Dictionary<string, HandleDef> defs =
            new System.Collections.Generic.Dictionary<string, HandleDef>(StringComparer.OrdinalIgnoreCase)
            {
                { Katana.Kind, Katana }
            };

        /// <summary>静态构造里登记所有内置柄种类，保证第一次用到就能取到。</summary>
        static HandleGeometry()
        {
            // 长柄比原版刀柄长得多，整张木纹铺一个面会被拉成细条纹，改成和刀身一样的逐体素 UV
            HandleLong.Long.UvPerVoxel = true;
            HandleLong.Long2.UvPerVoxel = true;
            Register(HandleLong.Long);
            Register(HandleLong.Long2);
        }

        /// <summary>登记一种柄（新柄的数据到了就在这里加一行，或在定义处直接调用）。</summary>
        public static void Register(HandleDef d)
        {
            if (d?.Kind == null || d.Boxes == null || d.Boxes.Length == 0) return;
            defs[d.Kind] = d;
        }

        /// <summary>按种类取柄数据；没登记过的种类退回日本刀柄（老存档不会因此变样）。</summary>
        public static HandleDef Def(string kind)
        {
            if (!string.IsNullOrEmpty(kind) && defs.TryGetValue(kind, out HandleDef d)) return d;
            return Katana;
        }

        /// <summary>从物品码里取柄种类：handle-katana-birch / handle-katana-wrapped-birch-red / handle-long-oak…</summary>
        public static string KindOfCode(string code)
        {
            if (string.IsNullOrEmpty(code)) return Katana.Kind;
            int i = code.IndexOf("handle-", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return Katana.Kind;
            string rest = code.Substring(i + "handle-".Length);
            int cut = rest.IndexOf('-');
            string kind = cut >= 0 ? rest.Substring(0, cut) : rest;
            return kind.Length > 0 ? kind.ToLowerInvariant() : Katana.Kind;
        }

        /// <summary>
        /// 这一件用哪种柄：装好的武器看记下来的柄物品码（ffHandleItem），
        /// 还没装的就是副手那把柄本身，两样都没有按日本刀柄。
        /// </summary>
        public static HandleDef DefOf(ItemStack stack)
        {
            if (stack == null) return Katana;

            string item = stack.Attributes?.GetString(HandleBonusApi.ItemAttr, null);
            if (!string.IsNullOrEmpty(item)) return Def(KindOfCode(item));

            string path = stack.Collectible?.Code?.Path;
            if (!string.IsNullOrEmpty(path)
                && path.StartsWith(WeaponHandleItems.HandlePrefix, StringComparison.OrdinalIgnoreCase))
                return Def(KindOfCode(path));

            return Katana;
        }

        /// <summary>
        /// 生成刀柄网格（原始武器坐标：1 体素 = 1/16 格，y 从 0.625 起、z 从 0 起，与刀身同一坐标系）。
        /// 调用方负责整体缩放与锚点平移（weapon mesh 缩放、Translate），这里不做任何缩放。
        /// </summary>
        public static MeshData BuildMesh(ICoreClientAPI capi, ItemStack stack, WeaponGeometry.Packed p, HXform t)
        {
            if (capi == null || !p.Valid) return null;

            HandleDef def = DefOf(stack);

            TextureAtlasPosition fallback = WeaponGeometry.AtlasPosition(capi, stack);
            if (fallback == null)
            {
                fallback = new TextureAtlasPosition { x1 = 0f, y1 = 0f, x2 = 1f, y2 = 1f, atlasTextureId = 0 };
            }
            TextureAtlasPosition bodyTex = BodyTexture(capi, stack, fallback);
            TextureAtlasPosition wrapTex = WrapTexture(capi, stack, bodyTex);

            // 老存档（还没记录刀柄来源）按裹柄显示，保持原来的样子；记了裸柄的就只画柄体
            bool showWrap = !HandleBonusApi.HasHandleData(stack) || HandleBonusApi.IsWrapped(stack);
            string dbgWood = stack?.Attributes?.GetString(HandleBonusApi.WoodAttr, null);
            string dbgCloth = HandleBonusApi.WrapColorOf(stack);
            Diag.Log(capi, "handle-layer-" + (showWrap ? "wrap" : "bare") + "-" + (dbgWood ?? "-") + "-" + (dbgCloth ?? "-"),
                "刀柄图层=" + (showWrap ? "柄体+裹布" : "只有柄体")
                + "，柄木=" + (dbgWood ?? "无记录") + "，裹布=" + (dbgCloth ?? "无记录"));

            float flipU = 2f / capi.BlockTextureAtlas.Size.Width;
            float flipV = 2f / capi.BlockTextureAtlas.Size.Height;

            int bodyCount = def.Boxes.Length;
            int bareCount = showWrap ? 0 : def.BareBoxes.Length;
            int boxCount = bodyCount + bareCount;

            // 刀身厚度/宽度的中心（预览/打包坐标，单位体素）
            float ycVox = p.Thk * 0.5f;
            float zcVox = p.Wid * 0.5f;

            // 先把每个面要切成几段算出来（UvPerVoxel：1 体素一段，贴图密度和刀身一致）
            int qCount = 0;
            for (int bi = 0; bi < boxCount; bi++)
            {
                HBox b = bi < bodyCount ? def.Boxes[bi] : def.BareBoxes[bi - bodyCount];
                if (!showWrap && b.Wrap) continue;

                for (int f = 0; f < 6; f++)
                {
                    Segments(def, b, f, out int cnu, out int cnv);
                    qCount += cnu * cnv;
                }
            }
            if (qCount <= 0) return null;

            MeshData mesh = new MeshData(4 * qCount, 6 * qCount, false, true, true, true);
            mesh.XyzFaces = new byte[qCount];
            mesh.XyzFacesCount = qCount;
            mesh.CustomBytes = new CustomMeshDataPartByte
            {
                Conversion = DataConversion.NormalizedFloat,
                Count = 4 * qCount,
                InterleaveSizes = new[] { 1 },
                InterleaveOffsets = new[] { 0 },
                InterleaveStride = 1,
                Values = new byte[4 * qCount]
            };

            int vOut = 0, iOut = 0, qOut = 0;
            const float inv16 = 1f / 16f;

            for (int bi = 0; bi < boxCount; bi++)
            {
                HBox b = bi < bodyCount ? def.Boxes[bi] : def.BareBoxes[bi - bodyCount];

                // 裸柄不画裹柄那层：装的是没缠布的刀柄，手上/地上就不该出现布条
                if (!showWrap && b.Wrap) continue;

                for (int f = 0; f < 6; f++)
                {
                    BoxNormal(b, t, FaceNormals[f][0], FaceNormals[f][1], FaceNormals[f][2],
                        out float rnx, out float rny, out float rnz);

                    TextureAtlasPosition tex = b.Wrap ? wrapTex : bodyTex;
                    float tileU = tex.x2 - tex.x1;
                    float tileV = tex.y2 - tex.y1;

                    float ax = Math.Abs(rnx), ay = Math.Abs(rny), az = Math.Abs(rnz);
                    byte facing;
                    if (ay >= ax && ay >= az)
                        facing = (byte)(rny >= 0f ? BlockFacing.UP : BlockFacing.DOWN).MeshDataIndex;
                    else if (ax >= az)
                        facing = (byte)(rnx >= 0f ? BlockFacing.EAST : BlockFacing.WEST).MeshDataIndex;
                    else
                        facing = (byte)(rnz >= 0f ? BlockFacing.SOUTH : BlockFacing.NORTH).MeshDataIndex;

                    FacePlane(f, out int fixedAxis, out int axU, out int axV, out int uMask, out int vMask);

                    float u0 = LocalAxis(b, axU, false), u1 = LocalAxis(b, axU, true);
                    float v0 = LocalAxis(b, axV, false), v1 = LocalAxis(b, axV, true);
                    float cw = LocalAxis(b, fixedAxis, (((FaceVerts[f][0] >> fixedAxis) & 1) == 1));

                    int nu, nv;
                    Segments(def, b, f, out nu, out nv);
                    for (int iu = 0; iu < nu; iu++)
                    {
                        float ua = u0 + (u1 - u0) * iu / nu;
                        float ub = u0 + (u1 - u0) * (iu + 1) / nu;
                        for (int iv = 0; iv < nv; iv++)
                        {
                            float va = v0 + (v1 - v0) * iv / nv;
                            float vb = v0 + (v1 - v0) * (iv + 1) / nv;

                            // 贴图窗口按"这一小格"取。直接在角点上对 16 取模，坐标一旦跨过 0 就会整张图跳一圈
                            // （长柄柄体的 y 是 ±0.41 这种跨零坐标，之前正是被这里拉成了细条纹）
                            float sc = def.Scale;
                            float ul = Math.Min(ua, ub), uh = Math.Max(ua, ub);
                            float vl = Math.Min(va, vb), vh = Math.Max(va, vb);
                            float fuBase = Frac(ul * sc * inv16);
                            float fvBase = Frac(vl * sc * inv16);
                            float fuSpan = (uh - ul) * sc * inv16;
                            float fvSpan = (vh - vl) * sc * inv16;

                            int b0 = vOut;
                            for (int n = 0; n < 4; n++)
                            {
                                bool uHi = ((uMask >> n) & 1) == 1;
                                bool vHi = ((vMask >> n) & 1) == 1;
                                float lu = uHi ? ub : ua;
                                float lv = vHi ? vb : va;

                                float lx = fixedAxis == 0 ? cw : axU == 0 ? lu : lv;
                                float ly = fixedAxis == 1 ? cw : axU == 1 ? lu : lv;
                                float lz = fixedAxis == 2 ? cw : axU == 2 ? lu : lv;

                                LocalToWorld(def, b, t, ycVox, zcVox, lx, ly, lz,
                                    out float wx, out float wy, out float wz);

                                int vi = vOut + n;
                                mesh.xyz[vi * 3] = wx * inv16;
                                mesh.xyz[vi * 3 + 1] = (0.625f * 16f + wy) * inv16;   // 原始坐标 y 从 0.625 起
                                mesh.xyz[vi * 3 + 2] = wz * inv16;
                                mesh.Flags[vi] = VertexFlags.PackNormal(rnx, rny, rnz);

                                float fu, fv;
                                if (def.UvPerVoxel)
                                {
                                    // 和刀身同一套：1 体素 = 1 像素，密度一致不拉伸
                                    fu = fuBase + (lu > ul + 1e-5f ? fuSpan : 0f);
                                    fv = fvBase + (lv > vl + 1e-5f ? fvSpan : 0f);
                                }
                                else
                                {
                                    fu = QuadU[n];
                                    fv = QuadV[n];
                                }

                                mesh.Uv[vi * 2] = tex.x1 + 0.5f * flipU + fu * (tileU - flipU);
                                mesh.Uv[vi * 2 + 1] = tex.y1 + 0.5f * flipV + fv * (tileV - flipV);
                                mesh.Rgba[vi * 4] = 255;
                                mesh.Rgba[vi * 4 + 1] = 255;
                                mesh.Rgba[vi * 4 + 2] = 255;
                                mesh.Rgba[vi * 4 + 3] = 255;
                                mesh.CustomBytes.Values[vi] = 0;
                            }

                            mesh.AddTextureId(tex.atlasTextureId);
                            mesh.XyzFaces[qOut++] = facing;

                            mesh.Indices[iOut++] = b0;
                            mesh.Indices[iOut++] = b0 + 1;
                            mesh.Indices[iOut++] = b0 + 2;
                            mesh.Indices[iOut++] = b0;
                            mesh.Indices[iOut++] = b0 + 2;
                            mesh.Indices[iOut++] = b0 + 3;
                            vOut += 4;
                        }
                    }
                }
            }

            mesh.VerticesCount = vOut;
            mesh.IndicesCount = iOut;
            return mesh;
        }

        /// <summary>
        /// 面 f 的三个轴：哪个是固定轴、面内两个轴（按轴序号升序），
        /// 以及四个角在每个面内轴上取的是低界还是高界（位掩码，第 n 位对应第 n 个角）。
        /// </summary>
        private static void FacePlane(int f, out int fixedAxis, out int axU, out int axV,
            out int uMask, out int vMask)
        {
            int[] fv = FaceVerts[f];
            fixedAxis = 0;
            for (int a = 0; a < 3; a++)
            {
                bool same = true;
                for (int n = 1; n < 4; n++)
                    if (((fv[n] >> a) & 1) != ((fv[0] >> a) & 1)) { same = false; break; }
                if (same) { fixedAxis = a; break; }
            }
            axU = fixedAxis == 0 ? 1 : 0;
            axV = fixedAxis == 2 ? 1 : 2;

            uMask = 0; vMask = 0;
            for (int n = 0; n < 4; n++)
            {
                uMask |= ((fv[n] >> axU) & 1) << n;
                vMask |= ((fv[n] >> axV) & 1) << n;
            }
        }

        /// <summary>取小数部分（对负数也返回 [0,1) 内的值），把贴图坐标折回一张图里。</summary>
        private static float Frac(float v)
        {
            v -= (float)Math.Floor(v);
            return v;
        }

        /// <summary>这个面要切成几段：UvPerVoxel 时按体素 1:1 切（长柄 24 体素超过一块贴图才不会出现接缝）。</summary>
        private static void Segments(in HandleDef d, in HBox b, int f, out int nu, out int nv)
        {
            nu = 1; nv = 1;
            if (d == null || !d.UvPerVoxel) return;

            FacePlane(f, out _, out int axU, out int axV, out _, out _);
            float sc = d.Scale;
            float eu = Math.Abs(LocalAxis(b, axU, true) - LocalAxis(b, axU, false)) * sc;
            float ev = Math.Abs(LocalAxis(b, axV, true) - LocalAxis(b, axV, false)) * sc;
            nu = Math.Max(1, (int)Math.Ceiling(eu - 1e-3f));
            nv = Math.Max(1, (int)Math.Ceiling(ev - 1e-3f));
            if (nu > 64) nu = 64;
            if (nv > 64) nv = 64;
        }

        private static float LocalAxis(in HBox b, int axis, bool hi)
            => axis == 0 ? (hi ? b.X1 : b.X0)
             : axis == 1 ? (hi ? b.Y1 : b.Y0)
             : (hi ? b.Z1 : b.Z0);

        /// <summary>刀柄局部坐标 → 预览/打包坐标（体素）：先套方块自身的 x–z 转角，再乘缩放、套整体转角与偏移。</summary>
        private static void LocalToWorld(in HandleDef d, in HBox b, in HXform t, float ycVox, float zcVox,
            float lx, float ly, float lz, out float wx, out float wy, out float wz)
        {
            if (Math.Abs(b.Rot) > 1e-4f)
            {
                float rad = b.Rot * (float)Math.PI / 180f;
                float c = (float)Math.Cos(rad), s = (float)Math.Sin(rad);
                float dx = lx - b.Ox, dz = lz - b.Oz;
                lx = b.Ox + dx * c - dz * s;
                lz = b.Oz + dx * s + dz * c;
            }
            float sc = d != null ? d.Scale : Scale;
            TransformPoint(t, ycVox, zcVox, lx * sc, ly * sc, lz * sc, out wx, out wy, out wz);
        }
    }
}