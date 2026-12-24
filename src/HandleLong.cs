using System;

namespace Freeforge
{
    /// <summary>
    /// 长柄 / 加长柄的方块表。由 wip/handle_long_gen/_gen_long.py 从
    /// D:\素材\【VS建模】\长柄武器\模块 的两份 shape.json 生成，不要手改；
    /// 模型改了重新跑脚本。
    /// 换算：本地 X = -x（柄口在 x=0，柄尾在负方向），本地 Y = z，本地 Z = y - 1.0。
    /// 两把柄都只有木杆 + 两端木端箍，没有裹布层，所以全部 Wrap = false、没有 BareBoxes 补块。
    /// </summary>
    public static class HandleLong
    {
        /// <summary>1 格长柄：4 个方块，X -16.00..-0.00，Y -0.47..0.47，Z -0.37..0.57。</summary>
        public static readonly HandleGeometry.HBox[] LongBoxes =
        {
            new HandleGeometry.HBox(-0.6000f, -0.4700f, -0.3700f, -0.0000f, 0.4700f, 0.5700f, 0f, 0f, 0f, 0f, false), // 基础段_木端箍
            new HandleGeometry.HBox(-16.0000f, -0.4700f, -0.3700f, -15.4000f, 0.4700f, 0.5700f, 0f, 0f, 0f, 0f, false), // 基础段_木端箍
            new HandleGeometry.HBox(-15.8000f, -0.4100f, -0.2000f, -0.2000f, 0.4100f, 0.4000f, 0f, 0f, 0f, 0f, false), // 基础段_木杆_00a
            new HandleGeometry.HBox(-15.8000f, -0.3000f, -0.3100f, -0.2000f, 0.3000f, 0.5100f, 0f, 0f, 0f, 0f, false), // 基础段_木杆_00b
        };

        /// <summary>1.5 格加长柄：6 个方块，X -24.00..-0.00，Y -0.47..0.47，Z -0.37..0.57。</summary>
        public static readonly HandleGeometry.HBox[] Long2Boxes =
        {
            new HandleGeometry.HBox(-0.6000f, -0.4700f, -0.3700f, -0.0000f, 0.4700f, 0.5700f, 0f, 0f, 0f, 0f, false), // 加长段_木端箍
            new HandleGeometry.HBox(-24.0000f, -0.4700f, -0.3700f, -23.4000f, 0.4700f, 0.5700f, 0f, 0f, 0f, 0f, false), // 加长段_木端箍
            new HandleGeometry.HBox(-16.0000f, -0.4100f, -0.2000f, -0.2000f, 0.4100f, 0.4000f, 0f, 0f, 0f, 0f, false), // 加长段_木杆_00a
            new HandleGeometry.HBox(-16.0000f, -0.3000f, -0.3100f, -0.2000f, 0.3000f, 0.5100f, 0f, 0f, 0f, 0f, false), // 加长段_木杆_00b
            new HandleGeometry.HBox(-23.8000f, -0.4100f, -0.2000f, -16.0000f, 0.4100f, 0.4000f, 0f, 0f, 0f, 0f, false), // 加长段_木杆_01a
            new HandleGeometry.HBox(-23.8000f, -0.3000f, -0.3100f, -16.0000f, 0.3000f, 0.5100f, 0f, 0f, 0f, 0f, false), // 加长段_木杆_01b
        };

        /// <summary>1 格长柄（16 体素 = 1 格）。</summary>
        public static readonly HandleGeometry.HandleDef Long = new HandleGeometry.HandleDef
        {
            Kind = "long",
            Boxes = LongBoxes,
            BareBoxes = Array.Empty<HandleGeometry.HBox>(),
            Scale = 1f,
            Length = 16f,
            HalfY = 0.47f,
            HalfZ = 0.57f,
            MouthHalfY = 0.47f,
            MouthHalfZ = 0.57f,
            MouthCenterZ = 0.10f,
            DefaultX = 1f,
            BodyRgb = 0x967E5D,
            WrapRgb = 0xFFFFFF
        };

        /// <summary>1.5 格加长柄（24 体素 = 1.5 格）。</summary>
        public static readonly HandleGeometry.HandleDef Long2 = new HandleGeometry.HandleDef
        {
            Kind = "long2",
            Boxes = Long2Boxes,
            BareBoxes = Array.Empty<HandleGeometry.HBox>(),
            Scale = 1f,
            Length = 24f,
            HalfY = 0.47f,
            HalfZ = 0.57f,
            MouthHalfY = 0.47f,
            MouthHalfZ = 0.57f,
            MouthCenterZ = 0.10f,
            DefaultX = 1f,
            BodyRgb = 0x967E5D,
            WrapRgb = 0xFFFFFF
        };
    }
}
