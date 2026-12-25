using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge
{
    /// <summary>
    /// 钢桩砧的方块实体：存放到桩上的工件（胚料 ItemStack）以及它在砧上的姿态。
    ///   WorkItemStack = 工件本体（体素/温度/弯折全都跟着这叠物品的属性走）
    ///   Slide         = 工件沿世界 X（砧梁方向 / 工件长度方向）相对方块中心的位移（方块单位）
    ///   Up / Yaw      = 工件 24 种朝向（哪一个局部面朝上 + 绕竖轴转了几个 90°）
    /// </summary>
    public class BlockEntityForgeStake : BlockEntity
    {
        public const string KWork = "workItem";
        public const string KSlide = "slide";
        public const string KSlideZ = "slideZ";
        public const string KUp = "up";
        public const string KYaw = "yaw";

        public ItemStack WorkItemStack;
        public float Slide;
        public float SlideZ;
        public int Up;
        public int Yaw;

        public bool HasWorkItem => WorkItemStack != null;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api?.Side == EnumAppSide.Client)
            {
                StakeRenderer.Track(Pos);
                StakeAnvil.TrackClientBe(Pos, this);
            }
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            StakeRenderer.Untrack(Pos);
            StakeAnvil.UntrackClientBe(Pos);
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            StakeRenderer.Untrack(Pos);
            StakeAnvil.UntrackClientBe(Pos);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetItemstack(KWork, WorkItemStack);
            tree.SetFloat(KSlide, Slide);
            tree.SetFloat(KSlideZ, SlideZ);
            tree.SetInt(KUp, Up);
            tree.SetInt(KYaw, Yaw);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            WorkItemStack = tree.GetItemstack(KWork);
            if (WorkItemStack != null && worldForResolving != null)
            {
                try { WorkItemStack.ResolveBlockOrItem(worldForResolving); }
                catch { }
            }
            Slide = tree.GetFloat(KSlide, 0f);
            SlideZ = tree.GetFloat(KSlideZ, 0f);
            Up = tree.GetInt(KUp, 0);
            Yaw = tree.GetInt(KYaw, 0);
            if (worldForResolving?.Side == EnumAppSide.Client)
            {
                StakeRenderer.Track(Pos);
                StakeAnvil.TrackClientBe(Pos, this);
            }
        }
    }
}