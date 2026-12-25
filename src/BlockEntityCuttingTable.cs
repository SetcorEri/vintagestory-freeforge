using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge
{
    /// <summary>
    /// 切割台的方块实体：工作台上的工件、在桌面上的位移/朝向、进行中的折线、撤销快照。
    ///   WorkItemStack = 工件本体（体素/掩码/刀口/打磨进度全跟着这叠物品的属性走）
    ///   Slide / SlideZ = 工件相对方块中心的位移（跟钢桩砧同一套，±0.75 格）
    ///   Up / Yaw       = 工件朝向（哪一个局部面朝上 + 绕竖轴转了几个 90°）
    ///   Pts            = 正在用刻刀划的折线（打包子格坐标 x/z 交替）
    ///   UndoAttrs / UndoPts = 撤销栈（只存内存，不写进方块 NBT）
    /// </summary>
    public class BlockEntityCuttingTable : BlockEntity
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
        public float[] Pts;

        public List<byte[]> UndoAttrs;
        public List<float[]> UndoPts;

        /// <summary>客户端上记的撤销步数（只用来判断"能不能撤销"的提示）。</summary>
        public int ClientUndoCount;

        public bool HasWorkItem => WorkItemStack != null;

        public void ClearUndo()
        {
            UndoAttrs?.Clear();
            UndoPts?.Clear();
            ClientUndoCount = 0;
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api?.Side == EnumAppSide.Client)
            {
                CuttingTableRenderer.Track(Pos);
            }
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            CuttingTableRenderer.Untrack(Pos);
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            CuttingTableRenderer.Untrack(Pos);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetItemstack(KWork, WorkItemStack);
            tree.SetFloat(KSlide, Slide);
            tree.SetFloat(KSlideZ, SlideZ);
            tree.SetInt(KUp, Up);
            tree.SetInt(KYaw, Yaw);
            if (Pts != null && Pts.Length > 0)
                tree[CuttingTable.KPts] = new FloatArrayAttribute(Pts);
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
            Pts = (tree[CuttingTable.KPts] as FloatArrayAttribute)?.value;
            if (Pts != null && Pts.Length == 0) Pts = null;
            if (worldForResolving?.Side == EnumAppSide.Client)
            {
                CuttingTableRenderer.Track(Pos);
            }
        }
    }
}