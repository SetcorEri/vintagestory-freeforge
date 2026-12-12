using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

public class ItemForgedWeapon : Item, IContainedMeshSource
{
	/// <summary>
	/// 攻速靠动画播放倍率实现：原版没有攻速字段，挥砍节奏由动画片段长度决定。
	/// 实测：原版在 OnHeldAttackStart 里并不起挥砍动画（差分永远是 0 条），
	/// 动画要到后续帧才进 ActiveAnimationsByAnimCode，
	/// 所以改为在 OnHeldAttackStep 里用"起手快照"做差分，抓到新起的动画再改速度。
	/// 赋值而不是累乘：同一份元数据会被复用，累乘会一路放大。
	/// </summary>
	private sealed class SwingState
	{
		public HashSet<string> Before;

		public readonly List<string> Owned = new List<string>();

		public readonly Dictionary<string, float> BaseSpeed = new Dictionary<string, float>();
	}

	/// <summary>刀柄端判反时用 /freeforge flip 就地翻转，不用重编译。</summary>
	public const string FlipAttr = "forgeFlip";

	/// <summary>整体大小，用 /freeforge size 0.8 这类命令就地调，不用重编译。</summary>
	public const string SizeAttr = "forgeSize";

	/// <summary>
	/// 整体大小。1 体素 = 1/16 格，锻多少格就多长，size 只是整体倍率。
	/// 默认 1.5：满格（16 体素）锻出来的刀约 1.5 格，和原版短剑 1.53 格基本一致；
	/// 锻得短的刀自然就短，不再被归一化拉成同一个长度。
	/// </summary>
	public const float DefaultSizeFactor = 1.5f;

	/// <summary>手持时额外的手部偏移（在手上空间里的位移），/freeforge hand 调。</summary>
	public const string HandXAttr = "handX";

	public const string HandYAttr = "handY";

	public const string HandZAttr = "handZ";

	/// <summary>手持姿态的额外旋转（度），叠加在固定的 90° 基础倾角上，/freeforge handrot 或姿态面板调。</summary>
	public const string HandRotXAttr = "handRotX";

	public const string HandRotYAttr = "handRotY";

	public const string HandRotZAttr = "handRotZ";

	public const string RackXAttr = "rackX";

	public const string RackYAttr = "rackY";

	public const string RackZAttr = "rackZ";

	public const string RackScaleAttr = "rackScale";

	public const string ShelfXAttr = "shelfX";

	public const string ShelfYAttr = "shelfY";

	public const string ShelfZAttr = "shelfZ";

	public const string GroundXAttr = "groundX";

	public const string GroundYAttr = "groundY";

	public const string GroundZAttr = "groundZ";

	public const string GroundOriginAttr = "groundOx";

	/// <summary>地面摆放的倾斜角（度），UI 里调，每把武器各自记。</summary>
	public const string GroundRotXAttr = "groundRotX";

	public const string GroundRotYAttr = "groundRotY";

	public const string GroundRotZAttr = "groundRotZ";

	/// <summary>实测调好的手持偏移，作为新武器的默认值（在 /freeforge hand 基础上等于默认 0）。</summary>
	public const float DefaultHandX = -0.5f;

	public const float DefaultHandY = 0.3f;

	public const float DefaultHandZ = -0.04f;

	/// <summary>旋转枢轴（网格坐标），把枢轴放到刀柄端，挥砍就会绕握点转，/freeforge pivot 调。</summary>
	public const string PivotXAttr = "pivotX";

	public const string PivotYAttr = "pivotY";

	public const string PivotZAttr = "pivotZ";

	private const float TargetXMin = -0.5f;

	private const float TargetYMin = -3f / 64f;

	private const float TargetYMax = 0.115625f;

	private const float TargetZMin = -3f / 32f;

	private const float TargetZMax = 11f / 32f;

	private const float TargetYC = 0.034375f;

	private const float TargetZC = 0.125f;

	/// <summary>客户端 API，供 IContainedMeshSource 使用（由 ForgeDemoClient 赋值）。</summary>
	public static ICoreClientAPI ClientApi;

	/// <summary>基础伤害，淬火时算好写进这一把自己的属性。</summary>
	public const string AtkPowerAttr = "ffAtkPower";

	/// <summary>攻击范围（格）。</summary>
	public const string AtkRangeAttr = "ffAtkRange";

	/// <summary>动画播放倍率，1.0 = 原版节奏。</summary>
	public const string AnimSpeedAttr = "ffAnimSpeed";

	/// <summary>长度（体素），只用于 /freeforge stats 核对，不参与战斗。</summary>
	public const string BodyLenAttr = "ffLength";

	/// <summary>体积（实心格数），同上。</summary>
	public const string BodyVolAttr = "ffSolid";

	/// <summary>玩家自定义描述用的属性键。写这个键，物品面板就会多一行；不写就不显示。</summary>
	public const string DescAttr = "ffDesc";

	private static readonly Dictionary<long, SwingState> swings = new Dictionary<long, SwingState>();

	/// <summary>原版动画行为里的命中冻结字段（CollectibleBehaviorAnimationAuthoritative.HitFreezeMs，public int）。</summary>
	private static FieldInfo hitFreezeField;

	/// <summary>冻结时间的原值，只记一次，之后都拿它当基准，避免越改越小。</summary>
	private static int hitFreezeBase = -1;

	/// <summary>明显不是挥砍的动画前缀，抓到了也不改，免得把飞行/走路/待机搞乱。</summary>
	private static readonly string[] skipAnims = new string[12]
	{
		"creative", "idle", "walk", "run", "sprint", "sneak", "swim", "climb", "sit", "sleep",
		"eat", "sleep"
	};

	public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0002: Invalid comparison between Unknown and I4
		//IL_0071: Unknown result type (might be due to invalid IL or missing references)
		//IL_0086: Unknown result type (might be due to invalid IL or missing references)
		//IL_008d: Expected Obj, but got Unknown
		//IL_00d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_0132: Unknown result type (might be due to invalid IL or missing references)
		//IL_0181: Unknown result type (might be due to invalid IL or missing references)
		//IL_01df: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if ((int)target == 2)
			{
				Diag.Log(capi, "weapon-hand", "成品武器手持首帧");
				if (WeaponPose.Cfg.TongPose && WeaponMeshBuilder.IsTonged(capi, itemstack))
				{
					byte[,,] array = WeaponMeshBuilder.VoxelsOf(itemstack);
					if (array != null)
					{
						MultiTextureMeshRef renderRef = WeaponMeshBuilder.GetRenderRef(capi, itemstack, array, 1f, anchorToHand: false);
						if (renderRef != null)
						{
							renderinfo.ModelRef = renderRef;
						}
					}
					((CollectibleObject)this).OnBeforeRender(capi, itemstack, target, ref renderinfo);
					return;
				}
				renderinfo.Transform = HandTransform(itemstack);
			}
			else if ((int)target == 0)
			{
				ModelTransform transform = renderinfo.Transform;
				if (transform != null)
				{
					ModelTransform val = new ModelTransform();
					((ModelTransformNoDefaults)val).Translation.Set(((ModelTransformNoDefaults)transform).Translation.X + WeaponPose.Cfg.GuiX, ((ModelTransformNoDefaults)transform).Translation.Y + WeaponPose.Cfg.GuiY, ((ModelTransformNoDefaults)transform).Translation.Z + WeaponPose.Cfg.GuiZ);
					((ModelTransformNoDefaults)val).Rotation.Set(((ModelTransformNoDefaults)transform).Rotation.X, ((ModelTransformNoDefaults)transform).Rotation.Y, ((ModelTransformNoDefaults)transform).Rotation.Z);
					((ModelTransformNoDefaults)val).Origin.Set(((ModelTransformNoDefaults)transform).Origin.X, ((ModelTransformNoDefaults)transform).Origin.Y, ((ModelTransformNoDefaults)transform).Origin.Z);
					((ModelTransformNoDefaults)val).ScaleXYZ.Set(((ModelTransformNoDefaults)transform).ScaleXYZ.X * WeaponPose.Cfg.GuiScale, ((ModelTransformNoDefaults)transform).ScaleXYZ.Y * WeaponPose.Cfg.GuiScale, ((ModelTransformNoDefaults)transform).ScaleXYZ.Z * WeaponPose.Cfg.GuiScale);
					renderinfo.Transform = val;
				}
			}
			byte[,,] array2 = WeaponMeshBuilder.VoxelsOf(itemstack);
			if (array2 != null)
			{
				MultiTextureMeshRef renderRef2 = WeaponMeshBuilder.GetRenderRef(capi, itemstack, array2);
				if (renderRef2 != null)
				{
					renderinfo.ModelRef = renderRef2;
				}
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 成品武器网格生成失败: " + ex);
		}
		((CollectibleObject)this).OnBeforeRender(capi, itemstack, target, ref renderinfo);
	}

	/// <summary>手持变换：读这把武器自己的 handX/Y/Z 与 handRotX/Y/Z，没有就用默认值。</summary>
	public static ModelTransform HandTransform(ItemStack stack)
	{
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fb: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		float num = stack.Attributes.GetFloat("handX", WeaponPose.Cfg.HandX);
		float num2 = stack.Attributes.GetFloat("handY", WeaponPose.Cfg.HandY);
		float num3 = stack.Attributes.GetFloat("handZ", WeaponPose.Cfg.HandZ);
		float num4 = stack.Attributes.GetFloat("handRotX", WeaponPose.Cfg.HandRotX);
		float num5 = stack.Attributes.GetFloat("handRotY", WeaponPose.Cfg.HandRotY);
		float num6 = stack.Attributes.GetFloat("handRotZ", WeaponPose.Cfg.HandRotZ);
		ModelTransform val = new ModelTransform().EnsureDefaultValues();
		((ModelTransformNoDefaults)val).Translation.Set(-0.93f + num, 0.03f + num2, -0.5f + num3);
		((ModelTransformNoDefaults)val).Rotation.Set(90f + num4, num5, num6);
		((ModelTransformNoDefaults)val).Origin.Set(0.5f, 0f, 0.5f);
		((ModelTransformNoDefaults)val).ScaleXYZ.Set(1f, 1f, 1f);
		return val;
	}

	/// <summary>
	/// 摆放变换：每把武器自己的属性优先，没有就回到全局默认值。
	/// <paramref name="lenVoxels"/> 是这把刀的体素长度：超过分界的按"长武器"那一套默认，
	/// 长刀摆地上要靠倾斜躲穿模，短刀用同一套会斜得不自然。
	/// </summary>
	public static ModelTransform PoseTransform(ItemStack stack, WeaponPoseKind kind, int lenVoxels = 0)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_0182: Unknown result type (might be due to invalid IL or missing references)
		//IL_019d: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ac: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_010e: Unknown result type (might be due to invalid IL or missing references)
		//IL_023b: Unknown result type (might be due to invalid IL or missing references)
		//IL_02aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e1: Unknown result type (might be due to invalid IL or missing references)
		//IL_02fc: Unknown result type (might be due to invalid IL or missing references)
		ModelTransform val = new ModelTransform().EnsureDefaultValues();
		WeaponPoseConfig cfg = WeaponPose.Cfg;
		bool flag = lenVoxels > ((cfg.LongLengthThreshold > 0) ? cfg.LongLengthThreshold : 16);
		float rackScale = cfg.RackScale;
		switch (kind)
		{
		case WeaponPoseKind.Rack:
			((ModelTransformNoDefaults)val).Translation.Set(stack.Attributes.GetFloat("rackX", flag ? cfg.RackLongX : cfg.RackX), stack.Attributes.GetFloat("rackY", flag ? cfg.RackLongY : cfg.RackY), stack.Attributes.GetFloat("rackZ", flag ? cfg.RackLongZ : cfg.RackZ));
			((ModelTransformNoDefaults)val).Rotation.Set(0f, 180f, 1f);
			rackScale = stack.Attributes.GetFloat("rackScale", flag ? cfg.RackLongScale : cfg.RackScale);
			((ModelTransformNoDefaults)val).ScaleXYZ.Set(rackScale, rackScale, rackScale);
			((ModelTransformNoDefaults)val).Origin.Set(0.5f, 0.5f, 0.5f);
			break;
		case WeaponPoseKind.Shelf:
			((ModelTransformNoDefaults)val).Translation.Set(stack.Attributes.GetFloat("shelfX", flag ? cfg.RackLongX : cfg.ShelfX), stack.Attributes.GetFloat("shelfY", flag ? cfg.RackLongY : cfg.ShelfY), stack.Attributes.GetFloat("shelfZ", flag ? cfg.RackLongZ : cfg.ShelfZ));
			((ModelTransformNoDefaults)val).Rotation.Set(0f, 180f, 1f);
			((ModelTransformNoDefaults)val).ScaleXYZ.Set(rackScale, rackScale, rackScale);
			((ModelTransformNoDefaults)val).Origin.Set(0.5f, 0.5f, 0.5f);
			break;
		default:
			((ModelTransformNoDefaults)val).Translation.Set(stack.Attributes.GetFloat("groundX", flag ? cfg.GroundLongX : cfg.GroundX), stack.Attributes.GetFloat("groundY", flag ? cfg.GroundLongY : cfg.GroundY), stack.Attributes.GetFloat("groundZ", flag ? cfg.GroundLongZ : cfg.GroundZ));
			((ModelTransformNoDefaults)val).Rotation.Set(stack.Attributes.GetFloat("groundRotX", flag ? cfg.GroundLongRotX : cfg.GroundRotX), stack.Attributes.GetFloat("groundRotY", flag ? cfg.GroundLongRotY : cfg.GroundRotY), stack.Attributes.GetFloat("groundRotZ", flag ? cfg.GroundLongRotZ : cfg.GroundRotZ));
			((ModelTransformNoDefaults)val).Origin.Set(stack.Attributes.GetFloat("groundOx", flag ? cfg.GroundLongOriginX : cfg.GroundOriginX), 0f, 0.5f);
			((ModelTransformNoDefaults)val).ScaleXYZ.Set(1f, 1f, 1f);
			break;
		}
		return val;
	}

	/// <summary>看这个坐标上是什么方块实体，决定该用哪一套摆放姿态。</summary>
	public static WeaponPoseKind KindAt(IClientWorldAccessor world, BlockPos pos)
	{
		if (pos == (BlockPos)null || ((world != null) ? ((IWorldAccessor)world).BlockAccessor : null) == null)
		{
			return WeaponPoseKind.Ground;
		}
		BlockEntity blockEntity = ((IWorldAccessor)world).BlockAccessor.GetBlockEntity(pos);
		if (blockEntity is BlockEntityToolrack)
		{
			return WeaponPoseKind.Rack;
		}
		if (blockEntity is BlockEntityBookshelf)
		{
			return WeaponPoseKind.Shelf;
		}
		return WeaponPoseKind.Ground;
	}

	private static bool DebugOn()
	{
		try
		{
			return WeaponPose.Cfg != null && WeaponPose.Cfg.Debug;
		}
		catch
		{
			return true;
		}
	}

	public MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
	{
		ICoreClientAPI clientApi = ClientApi;
		if (clientApi == null || ((slot != null) ? slot.Itemstack : null) == null)
		{
			return null;
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
		if (array == null)
		{
			return null;
		}
		return WeaponMeshBuilder.BuildContained(clientApi, slot.Itemstack, array, targetAtlas, atBlockPos);
	}

	public string GetMeshCacheKey(ItemSlot slot)
	{
		if (((slot != null) ? slot.Itemstack : null) == null)
		{
			return null;
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(slot.Itemstack);
		if (array == null)
		{
			return null;
		}
		return WeaponMeshBuilder.ContainedKey(slot.Itemstack, array);
	}

	/// <summary>命令用：从物品属性里取体素（双端都能调）。</summary>
	public static byte[,,] GetVoxelsForCommand(ItemStack stack)
	{
		if (stack != null)
		{
			return ItemWorkItem.GetVoxels(stack);
		}
		return null;
	}

	private static int[] Bounds(byte[,,] v)
	{
		int length = v.GetLength(0);
		int length2 = v.GetLength(1);
		int length3 = v.GetLength(2);
		int num = length;
		int num2 = -1;
		int num3 = length2;
		int num4 = -1;
		int num5 = length3;
		int num6 = -1;
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (v[i, j, k] != 0)
					{
						if (i < num)
						{
							num = i;
						}
						if (i > num2)
						{
							num2 = i;
						}
						if (j < num3)
						{
							num3 = j;
						}
						if (j > num4)
						{
							num4 = j;
						}
						if (k < num5)
						{
							num5 = k;
						}
						if (k > num6)
						{
							num6 = k;
						}
					}
				}
			}
		}
		return new int[6] { num, num2, num3, num4, num5, num6 };
	}

	/// <summary>沿长度轴统计两端两层的实体体素数量，用来判断哪一端是刀柄。</summary>
	private static int EndWeight(byte[,,] v, bool lengthZ, bool atMaxEnd, int minX, int maxX, int minZ, int maxZ)
	{
		int num = 0;
		int length = v.GetLength(1);
		if (lengthZ)
		{
			int num2 = (atMaxEnd ? Math.Max(minZ, maxZ - 1) : minZ);
			int num3 = (atMaxEnd ? maxZ : Math.Min(maxZ, minZ + 1));
			for (int i = num2; i <= num3; i++)
			{
				for (int j = minX; j <= maxX; j++)
				{
					for (int k = 0; k < length; k++)
					{
						if (v[j, k, i] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		else
		{
			int num4 = (atMaxEnd ? Math.Max(minX, maxX - 1) : minX);
			int num5 = (atMaxEnd ? maxX : Math.Min(maxX, minX + 1));
			for (int l = num4; l <= num5; l++)
			{
				for (int m = minZ; m <= maxZ; m++)
				{
					for (int n = 0; n < length; n++)
					{
						if (v[l, n, m] != 0)
						{
							num++;
						}
					}
				}
			}
		}
		return num;
	}

	private static string MetalOf(ItemStack stack)
	{
		return stack?.Collectible?.Variant?["metal"] ?? "iron";
	}

	/// <summary>
	/// 从体素重算三个数值并写进这一把自己的属性。
	/// 淬火生成成品时调一次；以后精修、包钢、回炉改了几何，也要再调一次。
	/// </summary>
	public static void RecomputeStats(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			WeaponShape weaponShape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
			if (!(weaponShape.SolidVoxels <= 0f))
			{
				string metal = MetalOf(stack);
				stack.Attributes.SetInt("ffLength", weaponShape.LengthVoxels);
				stack.Attributes.SetFloat("ffSolid", weaponShape.SolidVoxels);
				stack.Attributes.SetFloat("ffAtkPower", WeaponFormulas.BaseDamage(metal, weaponShape.SolidVoxels));
				stack.Attributes.SetFloat("ffAtkRange", WeaponFormulas.AttackRange(weaponShape.LengthVoxels));
				stack.Attributes.SetFloat("ffAnimSpeed", WeaponFormulas.AnimationSpeed(metal, weaponShape.SolidVoxels, weaponShape.LengthVoxels));
			}
		}
	}

	/// <summary>
	/// 取三个数值。属性里有就直接读（淬火时写好的）；
	/// 没有（0.2.0 及更早做的刀）就按当前体素现算，但不落盘。
	/// 返回 false 表示连体素都没有，调用方应该退回原版行为。
	/// </summary>
	public static bool Stats(ItemStack stack, out float power, out float range, out float animSpeed)
	{
		power = 0f;
		range = 0f;
		animSpeed = 1f;
		ITreeAttribute val = ((stack != null) ? stack.Attributes : null);
		if (val != null && val.HasAttribute("ffAtkPower"))
		{
			power = val.GetFloat("ffAtkPower", 0f);
			range = val.GetFloat("ffAtkRange", 0f);
			animSpeed = val.GetFloat("ffAnimSpeed", 1f);
			return true;
		}
		WeaponShape weaponShape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
		if (weaponShape.SolidVoxels <= 0f)
		{
			return false;
		}
		string metal = MetalOf(stack);
		power = WeaponFormulas.BaseDamage(metal, weaponShape.SolidVoxels);
		range = WeaponFormulas.AttackRange(weaponShape.LengthVoxels);
		animSpeed = WeaponFormulas.AnimationSpeed(metal, weaponShape.SolidVoxels, weaponShape.LengthVoxels);
		return true;
	}

	/// <summary>
	/// 物品面板：原版那几行（耐久 / 攻击力 / 等级 / 范围）之后补一条攻击速度。
	/// 描述不再写死在语言文件里，改读物品上的 ffDesc 属性，
	/// 这样以后做"自定义描述"的界面或命令时，只写属性就行，不用动代码。
	/// </summary>
	public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
	{
		((Item)this).GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
		if (Stats((inSlot != null) ? inSlot.Itemstack : null, out var _, out var _, out var animSpeed))
		{
			string text = animSpeed.ToString("0.00", CultureInfo.InvariantCulture);
			dsc.AppendLine(Loc.L("info-attackspeed", text));
		}
		string text2 = SwingAnimationSets.CurrentName((inSlot != null) ? inSlot.Itemstack : null);
		if (!string.IsNullOrEmpty(text2))
		{
			dsc.AppendLine(Loc.L("info-swingset", text2));
		}
		object obj;
		if (inSlot == null)
		{
			obj = null;
		}
		else
		{
			ItemStack itemstack = inSlot.Itemstack;
			if (itemstack == null)
			{
				obj = null;
			}
			else
			{
				ITreeAttribute attributes = itemstack.Attributes;
				obj = ((attributes != null) ? attributes.GetString("ffDesc", (string)null) : null);
			}
		}
		string value = (string)obj;
		if (!string.IsNullOrEmpty(value))
		{
			dsc.AppendLine(value);
		}
	}

	/// <summary>伤害：按这一把的几何算，不再用 itemtype 里的固定 attackpower。</summary>
	public override float GetAttackPower(ItemStack itemstack)
	{
		if (!Stats(itemstack, out var power, out var _, out var _))
		{
			return ((CollectibleObject)this).GetAttackPower(itemstack);
		}
		return power;
	}

	/// <summary>攻击范围：同样按这一把的长度算。</summary>
	public override float GetAttackRange(IItemStack withItemStack)
	{
		ItemStack val = (ItemStack)(object)((withItemStack is ItemStack) ? withItemStack : null);
		if (val != null && Stats(val, out var _, out var range, out var _))
		{
			return range;
		}
		return ((CollectibleObject)this).GetAttackRange(withItemStack);
	}

	/// <summary>异常留痕：只在出错时走 Warning，不是常规日志。</summary>
	private static void LogWarn(string fmt, params object[] args)
	{
		ICoreAPI api = WeaponBalance.Api;
		if (api != null)
		{
			api.Logger.Warning(fmt, args);
			return;
		}
		ICoreClientAPI clientApi = ClientApi;
		if (clientApi != null)
		{
			((ICoreAPI)clientApi).Logger.Warning(fmt, args);
		}
	}

	private static bool IsSwingAnim(string code, ItemStack stack)
	{
		if (string.IsNullOrEmpty(code))
		{
			return false;
		}
		if (SwingAnimationSets.Get(stack) != null)
		{
			return SwingAnimationSets.IsSwingAnim(stack, code);
		}
		string text = code.ToLowerInvariant();
		for (int i = 0; i < skipAnims.Length; i++)
		{
			if (text.StartsWith(skipAnims[i], StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}

	public override void OnHeldAttackStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref EnumHandHandling handling)
	{
		IAnimationManager val = ((byEntity != null) ? ((Entity)byEntity).AnimManager : null);
		if (byEntity != null)
		{
			if (!swings.TryGetValue(((Entity)byEntity).EntityId, out var value) || value == null)
			{
				value = new SwingState();
				swings[((Entity)byEntity).EntityId] = value;
			}
			if (((val != null) ? val.ActiveAnimationsByAnimCode : null) != null)
			{
				value.Before = new HashSet<string>(val.ActiveAnimationsByAnimCode.Keys);
			}
			if (value.Before != null)
			{
				for (int i = 0; i < value.Owned.Count; i++)
				{
					value.Before.Remove(value.Owned[i]);
				}
			}
		}
		((CollectibleObject)this).OnHeldAttackStart(slot, byEntity, blockSel, entitySel, ref handling);
		if (((val != null) ? val.ActiveAnimationsByAnimCode : null) != null && Stats((slot != null) ? slot.Itemstack : null, out var _, out var _, out var animSpeed))
		{
			ScaleHitFreeze(animSpeed);
		}
	}

	public override bool OnHeldAttackStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
	{
		bool result = ((CollectibleObject)this).OnHeldAttackStep(secondsUsed, slot, byEntity, blockSel, entitySel);
		ApplySwingSpeed((slot != null) ? slot.Itemstack : null, byEntity);
		return result;
	}

	public override void OnHeldAttackStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
	{
		((CollectibleObject)this).OnHeldAttackStop(secondsUsed, slot, byEntity, blockSel, entitySel);
	}

	/// <summary>
	/// 原版命中冻结（HitFreezeMs）是按真实时间算的，跟动画倍率无关。
	/// 快刀一刀本身只有 0.1~0.2 秒，150ms 的冻结会把间隔硬拉回去；
	/// 这里按倍率缩放冻结时长，下限 30ms，保留打击感。
	/// </summary>
	private void ScaleHitFreeze(float mul)
	{
		try
		{
			if (((CollectibleObject)this).CollectibleBehaviors == null)
			{
				return;
			}
			CollectibleBehavior[] collectibleBehaviors = ((CollectibleObject)this).CollectibleBehaviors;
			foreach (CollectibleBehavior val in collectibleBehaviors)
			{
				if (val == null)
				{
					continue;
				}
				Type type = ((object)val).GetType();
				if (hitFreezeField == null || hitFreezeField.DeclaringType != type)
				{
					hitFreezeField = type.GetField("HitFreezeMs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				}
				if (!(hitFreezeField == null) && !(hitFreezeField.FieldType != typeof(int)))
				{
					int num = (int)hitFreezeField.GetValue(val);
					if (hitFreezeBase < 0)
					{
						hitFreezeBase = ((num <= 0) ? 150 : num);
					}
					int num2 = (int)Math.Round((float)hitFreezeBase / Math.Max(1f, mul));
					if (num2 < 30)
					{
						num2 = 30;
					}
					if (num != num2)
					{
						hitFreezeField.SetValue(val, num2);
					}
					break;
				}
			}
		}
		catch (Exception ex)
		{
			LogWarn("[freeforge] 命中冻结缩放失败：{0}", ex.Message);
		}
	}

	private static void ApplySwingSpeed(ItemStack stack, EntityAgent byEntity)
	{
		if (byEntity == null)
		{
			return;
		}
		IAnimationManager animManager = ((Entity)byEntity).AnimManager;
		if (((animManager != null) ? animManager.ActiveAnimationsByAnimCode : null) == null || !Stats(stack, out var _, out var _, out var animSpeed))
		{
			return;
		}
		if (!swings.TryGetValue(((Entity)byEntity).EntityId, out var value) || value == null)
		{
			value = new SwingState();
			swings[((Entity)byEntity).EntityId] = value;
		}
		if (value.Before == null)
		{
			value.Before = new HashSet<string>(animManager.ActiveAnimationsByAnimCode.Keys);
			return;
		}
		foreach (KeyValuePair<string, AnimationMetaData> item in animManager.ActiveAnimationsByAnimCode)
		{
			if ((value.Before != null && value.Before.Contains(item.Key)) || item.Value == null || !IsSwingAnim(item.Key, stack))
			{
				continue;
			}
			if (!value.BaseSpeed.TryGetValue(item.Key, out var value2) || value2 <= 0f)
			{
				value2 = item.Value.AnimationSpeed;
				if (value2 <= 0f)
				{
					value2 = 1f;
				}
				value.BaseSpeed[item.Key] = value2;
			}
			if (!value.Owned.Contains(item.Key))
			{
				value.Owned.Add(item.Key);
			}
			float num = value2 * animSpeed;
			if (Math.Abs(item.Value.AnimationSpeed - num) > 0.001f)
			{
				item.Value.AnimationSpeed = num;
			}
		}
	}

	/// <summary>
	/// 命中前清掉目标的受击无敌帧。
	/// 原版 EntityBehaviorHealth 每次受伤都会给生物挂 500ms 的 "invulnerable"，
	/// 这期间 ReceiveDamage 直接 return false（连伤害数字都不出）；
	/// 本方法在 ReceiveDamage 之前被调用，正好用来把这段窗口关掉。
	/// 只对本 mod 的武器生效，普通原版武器不受影响。
	/// </summary>
	public override float GetDamageToEntity(float baseDamage, Entity entity, ItemStack itemStack, ref bool isCriticalHit)
	{
		float damageToEntity = ((CollectibleObject)this).GetDamageToEntity(baseDamage, entity, itemStack, ref isCriticalHit);
		if (entity != null && WeaponBalance.Cfg?.combat != null && WeaponBalance.Cfg.combat.ignoreInvFrames)
		{
			try
			{
				entity.SetActivityRunning("invulnerable", 0);
			}
			catch (Exception ex)
			{
				LogWarn("[freeforge] 清除无敌帧失败：{0}", ex.Message);
			}
		}
		return damageToEntity;
	}

	/// <summary>给 /freeforge stats 用的一行摘要。</summary>
	public static string Describe(ItemStack stack)
	{
		WeaponShape weaponShape = WeaponFormulas.Measure(ItemWorkItem.GetVoxels(stack));
		if (!Stats(stack, out var power, out var range, out var animSpeed))
		{
			return Loc.L("err-hold-weapon");
		}
		int num;
		if (stack == null)
		{
			num = 0;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((((attributes != null) ? new bool?(attributes.HasAttribute("ffAtkPower")) : ((bool?)null)) == true) ? 1 : 0);
		}
		bool flag = (byte)num != 0;
		return Loc.L("msg-stats", weaponShape.LengthVoxels, weaponShape.SolidVoxels, MetalOf(stack), range, power, animSpeed, weaponShape.WidthVoxels, weaponShape.ThicknessVoxels) + " " + Loc.L(flag ? "msg-stats-cached" : "msg-stats-live");
	}
}
