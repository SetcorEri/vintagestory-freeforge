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
	private sealed class SwingState
	{
		public HashSet<string> Before;

		public readonly List<string> Owned = new List<string>();

		public readonly Dictionary<string, float> BaseSpeed = new Dictionary<string, float>();
	}

	public const string FlipAttr = "forgeFlip";

	public const string SizeAttr = "forgeSize";

	public const float DefaultSizeFactor = 1.5f;

	public const string HandXAttr = "handX";

	public const string HandYAttr = "handY";

	public const string HandZAttr = "handZ";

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

	public const string GroundRotXAttr = "groundRotX";

	public const string GroundRotYAttr = "groundRotY";

	public const string GroundRotZAttr = "groundRotZ";

	public const float DefaultHandX = -0.5f;

	public const float DefaultHandY = 0.3f;

	public const float DefaultHandZ = -0.04f;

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

	public static ICoreClientAPI ClientApi;

	public const string AtkPowerAttr = "ffAtkPower";

	public const string AtkRangeAttr = "ffAtkRange";

	public const string AnimSpeedAttr = "ffAnimSpeed";

	public const string BodyLenAttr = "ffLength";

	public const string BodyVolAttr = "ffSolid";

	public const string DescAttr = "ffDesc";

	private static readonly Dictionary<long, SwingState> swings = new Dictionary<long, SwingState>();

	private static FieldInfo hitFreezeField;

	private static int hitFreezeBase = -1;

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

	public override float GetAttackPower(ItemStack itemstack)
	{
		if (!Stats(itemstack, out var power, out var _, out var _))
		{
			return ((CollectibleObject)this).GetAttackPower(itemstack);
		}
		return power;
	}

	public override float GetAttackRange(IItemStack withItemStack)
	{
		ItemStack val = (ItemStack)(object)((withItemStack is ItemStack) ? withItemStack : null);
		if (val != null && Stats(val, out var _, out var range, out var _))
		{
			return range;
		}
		return ((CollectibleObject)this).GetAttackRange(withItemStack);
	}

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
