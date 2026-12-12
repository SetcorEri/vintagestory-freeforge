using System;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Freeforge;

public static class WeaponMeshBuilder
{
	/// <summary>几何修订号：精修/回炉/包钢改了几何就加一，缓存键跟着变。</summary>
	public const string RevAttr = "ffGeomRev";

	/// <summary>贴到手里时的目标包围盒（模型坐标），终端缩放对齐用。</summary>
	private const float TargetXMin = -0.5f;

	/// <summary>同上：y 下限（厚度方向底面）。</summary>
	private const float TargetYMin = -3f / 64f;

	/// <summary>同上：y 上限（厚度方向顶面）。</summary>
	private const float TargetYMax = 0.115625f;

	/// <summary>同上：z 下限（宽度方向）。</summary>
	private const float TargetZMin = -3f / 32f;

	/// <summary>同上：z 上限。</summary>
	private const float TargetZMax = 11f / 32f;

	/// <summary>同上：y 中心。</summary>
	private const float TargetYC = 0.034375f;

	/// <summary>同上：z 中心。</summary>
	private const float TargetZC = 0.125f;

	/// <summary>胚料的固定缩放：胚料一直是 1:1 的真实体素大小，没有 forgeSize 那套放大。</summary>
	public const float BilletSize = 1f;

	/// <summary>缺舌具/缺金属的告警只打一次，免得刷屏。</summary>
	private static bool tongWarned;

	/// <summary>
	/// 取这一把的体素。现在直接读物品属性；
	/// 精修接入后这里改成"L1 体素 + L2 掩码"的合成结果，上层不用动。
	/// </summary>
	public static byte[,,] VoxelsOf(ItemStack stack)
	{
		if (stack != null)
		{
			return ItemWorkItem.GetVoxels(stack);
		}
		return null;
	}

	/// <summary>这一把当前的渲染模式：物品属性优先，其次全局配置。</summary>
	public static string ModeOf(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetString("ffRenderMode", (string)null) : null);
		}
		if (obj == null)
		{
			obj = WeaponBalance.Cfg?.geometry?.renderMode ?? "voxel";
		}
		return (string)obj;
	}

	/// <summary>这件武器的几何版本号（改过形状就 +1），网格缓存靠它判断要不要重建。</summary>
	public static int RevOf(ItemStack stack)
	{
		int? num;
		if (stack == null)
		{
			num = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			num = ((attributes != null) ? new int?(attributes.GetInt("ffGeomRev", 0)) : ((int?)null));
		}
		int? num2 = num;
		return num2.GetValueOrDefault();
	}

	/// <summary>这把武器的体素长度（按打包后的长度轴算），用来决定摆放用哪一套默认姿态。</summary>
	public static int LengthOf(ItemStack stack, byte[,,] voxels)
	{
		if (stack == null || voxels == null)
		{
			return 0;
		}
		WeaponGeometry.Packed packed = WeaponGeometry.Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), SizeFor(stack));
		if (!packed.Valid)
		{
			return 0;
		}
		return packed.Len;
	}

	/// <summary>几何改了就加一，并让客户端立刻刷新这一把的网格。</summary>
	public static void BumpGeometryRevision(ItemStack stack, ItemSlot slot = null)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			stack.Attributes.SetInt("ffGeomRev", RevOf(stack) + 1);
			if (slot != null)
			{
				slot.MarkDirty();
			}
		}
	}

	/// <summary>是不是我们自己的胚料（`rawweapon-*` / `workitem-billet-*`）。</summary>
	public static bool IsBillet(ItemStack stack)
	{
		if (stack?.Collectible?.Code == (AssetLocation)null)
		{
			return false;
		}
		if (((RegistryObject)stack.Collectible).Code.Domain != "freeforge")
		{
			return false;
		}
		string path = ((RegistryObject)stack.Collectible).Code.Path;
		if (path != null)
		{
			if (!path.StartsWith("rawweapon"))
			{
				return path.StartsWith("workitem-billet");
			}
			return true;
		}
		return false;
	}

	/// <summary>是不是吃这一套几何的物品（胚料 + 成品武器）。</summary>
	public static bool IsForgeItem(ItemStack stack)
	{
		if (!(((stack != null) ? stack.Collectible : null) is ItemForgedWeapon))
		{
			return IsBillet(stack);
		}
		return true;
	}

	/// <summary>
	/// 这一件现在是不是"被钳子夹着"：副手持隔热工具（钳子）+ 手上这件烧到烫手。
	/// 原版 EntityPlayerShapeRenderer 正是按这两个条件走 onTongTransform 那条渲染分支：
	/// 渲染点改成左手附着点、变换改用物品属性里的 onTongTransform（渲染器直接在
	/// OnBeforeRender 之后覆盖 renderinfo.Transform），所以这条路上我们必须用
	/// "原版物品坐标"的网格，并且不能自己塞手持变换。
	/// </summary>
	public static bool IsTonged(ICoreClientAPI capi, ItemStack stack)
	{
		try
		{
			if (capi == null || ((stack != null) ? stack.Collectible : null) == null)
			{
				return false;
			}
			IClientWorldAccessor world = capi.World;
			IPlayer val = (IPlayer)(object)((world != null) ? world.Player : null);
			if (val == null)
			{
				return false;
			}
			IPlayerInventoryManager inventoryManager = val.InventoryManager;
			object obj;
			if (inventoryManager == null)
			{
				obj = null;
			}
			else
			{
				ItemSlot offhandHotbarSlot = inventoryManager.OffhandHotbarSlot;
				obj = ((offhandHotbarSlot != null) ? offhandHotbarSlot.Itemstack : null);
			}
			ItemStack val2 = (ItemStack)obj;
			if (val2 == null)
			{
				return false;
			}
			JsonObject itemAttributes = val2.ItemAttributes;
			if (itemAttributes == null || !itemAttributes.IsTrue("heatResistant"))
			{
				return false;
			}
			return stack.Collectible.GetTemperature((IWorldAccessor)(object)capi.World, stack) > (float)GlobalConstants.TooHotToTouchTemperature;
		}
		catch (Exception ex)
		{
			if (!tongWarned)
			{
				tongWarned = true;
				if (capi != null)
				{
					ILogger logger = ((ICoreAPI)capi).Logger;
					if (logger != null)
					{
						logger.Warning("[freeforge] 钳子判定失败，按普通手持处理: " + ex.Message);
					}
				}
			}
			return false;
		}
	}

	/// <summary>这个物品该用多大的缩放：胚料 1:1，武器读 forgeSize。</summary>
	public static float SizeFor(ItemStack stack)
	{
		if (!IsBillet(stack))
		{
			return WeaponGeometry.SizeOf(stack);
		}
		return 1f;
	}

	/// <summary>网格缓存键（不含缩放）。</summary>
	public static string Key(ItemStack stack, byte[,,] voxels)
	{
		return Key(stack, voxels, SizeFor(stack));
	}

	/// <summary>网格缓存键（含缩放和是否贴手）。</summary>
	public static string Key(ItemStack stack, byte[,,] voxels, float size, bool anchorToHand = true)
	{
		if (stack == null || voxels == null)
		{
			return null;
		}
		CollectibleObject collectible = stack.Collectible;
		object obj;
		if (collectible == null)
		{
			obj = null;
		}
		else
		{
			AssetLocation code = ((RegistryObject)collectible).Code;
			obj = ((code != null) ? code.Path : null);
		}
		if (obj == null)
		{
			obj = "item";
		}
		string text = (string)obj;
		string text2 = stack?.Collectible?.Variant?["metal"] ?? "unknown";
		int num = stack.Attributes.GetInt("forgeFlip", 0);
		int num2 = stack.Attributes.GetInt("ffMirrorZ", -1);
		InlineArray13<object> buffer = default;
		buffer[0] = text;
		buffer[1] = text2;
		buffer[2] = Hash(voxels);
		buffer[3] = num;
		buffer[4] = size;
		buffer[5] = ModeOf(stack);
		buffer[6] = RevOf(stack);
		buffer[7] = StrokeSig(stack);
		buffer[8] = EdgeSig(stack);
		buffer[9] = num2;
		buffer[10] = (anchorToHand ? 1 : 0);
		buffer[11] = WeaponGeometry.ThinTargetOf(stack);
		ref object reference = ref buffer[12];
		WeaponBalanceConfig cfg = WeaponBalance.Cfg;
		reference = ((cfg == null || cfg.refine?.cubeRender != false) ? 1 : 0);
		return string.Format("ffmesh-{0}-{1}-{2}-f{3}-s{4:0.###}-{5}-r{6}-{7}-{8}-m{9}-t{11:0.###}-a{10}-c{12}", (ReadOnlySpan<object?>)buffer);
	}

	/// <summary>
	/// 刃线签名。刃线只存属性、不改体素，光靠体素哈希 + 修订号在一些克隆路径上会撞键；
	/// 画完刃口必须换键，否则手上那把永远还是钝的。
	/// </summary>
	private static string EdgeSig(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes["ffEdge"] : null);
		}
		float[] array = ((ArrayAttribute<float>)((obj is FloatArrayAttribute) ? obj : null))?.value;
		if (array == null || array.Length == 0)
		{
			return "ed0";
		}
		long num = 1469598103934665603L;
		for (int i = 0; i < array.Length; i++)
		{
			num ^= (long)Math.Round((double)array[i] * 1000.0);
			num *= 1099511628211L;
		}
		return "ed" + array.Length / 2 + "-" + num;
	}

	/// <summary>
	/// 精修折线签名。光靠体素哈希 + 修订号会撞键：两块不同的胚料磨一刀之后
	/// 体素可能完全一致、修订号都是 r1，缓存就命中旧网格，永远不重建。折线必须进键。
	/// </summary>
	private static string StrokeSig(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetTreeAttribute("ffStrokes") : null);
		}
		ITreeAttribute val = (ITreeAttribute)obj;
		if (val == null)
		{
			return "st0";
		}
		int num = val.GetInt("n", 0);
		if (num <= 0)
		{
			return "st0";
		}
		long num2 = 1469598103934665603L;
		for (int i = 0; i < num; i++)
		{
			int num3 = val.GetInt("k" + i, -1);
			if (num3 < 0)
			{
				return "st0";
			}
			num2 ^= num3;
			num2 *= 1099511628211L;
			IAttribute val2 = val["s" + i];
			float[] array = ((ArrayAttribute<float>)(object)((val2 is FloatArrayAttribute) ? val2 : null))?.value;
			if (array == null || array.Length == 0)
			{
				return "st0";
			}
			for (int j = 0; j < array.Length; j++)
			{
				num2 ^= (long)Math.Round((double)array[j] * 1000.0);
				num2 *= 1099511628211L;
			}
		}
		return "st" + num + "-" + num2;
	}

	/// <summary>摆放缓存键：同键的刀姿态可能不同，必须再带上姿态数值。</summary>
	public static string ContainedKey(ItemStack stack, byte[,,] voxels)
	{
		string text = Key(stack, voxels);
		if (text == null)
		{
			return null;
		}
		return text + "-" + PoseKey(stack);
	}

	/// <summary>体素内容的哈希，用来判断形状有没有变。</summary>
	public static long Hash(byte[,,] voxels)
	{
		long num = 1469598103934665603L;
		for (int i = 0; i < voxels.GetLength(0); i++)
		{
			for (int j = 0; j < voxels.GetLength(1); j++)
			{
				for (int k = 0; k < voxels.GetLength(2); k++)
				{
					num ^= voxels[i, j, k];
					num *= 1099511628211L;
				}
			}
		}
		return num;
	}

	/// <summary>姿态数值签名（工具架/书架/地面的位移、缩放、转角）。</summary>
	public static string PoseKey(ItemStack stack)
	{
		if (stack == null)
		{
			return "nopose";
		}
		InlineArray14<object> buffer = default;
		buffer[0] = stack.Attributes.GetFloat("rackX", WeaponPose.Cfg.RackX);
		buffer[1] = stack.Attributes.GetFloat("rackY", WeaponPose.Cfg.RackY);
		buffer[2] = stack.Attributes.GetFloat("rackZ", WeaponPose.Cfg.RackZ);
		buffer[3] = stack.Attributes.GetFloat("rackScale", WeaponPose.Cfg.RackScale);
		buffer[4] = stack.Attributes.GetFloat("shelfX", WeaponPose.Cfg.ShelfX);
		buffer[5] = stack.Attributes.GetFloat("shelfY", WeaponPose.Cfg.ShelfY);
		buffer[6] = stack.Attributes.GetFloat("shelfZ", WeaponPose.Cfg.ShelfZ);
		buffer[7] = stack.Attributes.GetFloat("groundX", WeaponPose.Cfg.GroundX);
		buffer[8] = stack.Attributes.GetFloat("groundY", WeaponPose.Cfg.GroundY);
		buffer[9] = stack.Attributes.GetFloat("groundZ", WeaponPose.Cfg.GroundZ);
		buffer[10] = stack.Attributes.GetFloat("groundOx", WeaponPose.Cfg.GroundOriginX);
		buffer[11] = stack.Attributes.GetFloat("groundRotX", WeaponPose.Cfg.GroundRotX);
		buffer[12] = stack.Attributes.GetFloat("groundRotY", WeaponPose.Cfg.GroundRotY);
		buffer[13] = stack.Attributes.GetFloat("groundRotZ", WeaponPose.Cfg.GroundRotZ);
		return string.Format("r{0:0.###},{1:0.###},{2:0.###},{3:0.###}-s{4:0.###},{5:0.###},{6:0.###}-g{7:0.###},{8:0.###},{9:0.###},{10:0.###}-gr{11:0.###},{12:0.###},{13:0.###}", (ReadOnlySpan<object?>)buffer);
	}

	/// <summary>生成原始网格（胚料/半成品用），不缩放。</summary>
	public static MeshData BuildRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		return BuildRaw(capi, stack, voxels, SizeFor(stack), anchorToHand: true);
	}

	/// <summary>生成原始网格（胚料/半成品用），可指定缩放与是否贴手。</summary>
	public static MeshData BuildRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
	{
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Expected Obj, but got Unknown
		if (capi == null || stack == null || voxels == null)
		{
			return null;
		}
		WeaponGeometry.Packed packed = WeaponGeometry.Pack(voxels, stack.Attributes.GetInt("forgeFlip", 0), size);
		if (!packed.Valid)
		{
			return null;
		}
		MeshData val = WeaponGeometry.Build(capi, stack, voxels, ModeOf(stack), size);
		if (val == null)
		{
			return null;
		}
		if ((float)packed.Len / 16f <= 0.0001f)
		{
			return null;
		}
		val.Scale(new Vec3f(0f, 0f, 0f), size, size, size);
		if (!anchorToHand)
		{
			int[] array = WeaponGeometry.Bounds(voxels);
			bool flag = array[5] - array[4] >= array[1] - array[0];
			float num = (float)(flag ? array[4] : array[0]) / 16f;
			float num2 = (float)(flag ? array[0] : array[4]) / 16f;
			val.Translate(num * size, 0f, num2 * size);
			return val;
		}
		float num3 = 0.625f + (float)packed.MinY / 16f;
		float num4 = 0.625f + (float)(packed.MaxY + 1) / 16f;
		float num5 = 0f;
		float num6 = (float)packed.Wid / 16f;
		val.Translate(-0.5f, 0.034375f - (num3 + num4) * 0.5f * size, 0.125f - (num5 + num6) * 0.5f * size);
		return val;
	}

	/// <summary>手持/图标用：按 Key 缓存"未烘焙原始网格"，避免同造型重复算几何。</summary>
	public static MeshData GetRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		return GetRaw(capi, stack, voxels, SizeFor(stack), anchorToHand: true);
	}

	/// <summary>手持/图标用：按 Key 缓存"未烘焙原始网格"，避免同造型重复算几何。</summary>
	public static MeshData GetRaw(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
	{
		string text = Key(stack, voxels, size, anchorToHand);
		if (text == null)
		{
			return null;
		}
		return ObjectCacheUtil.GetOrCreate<MeshData>((ICoreAPI)(object)capi, text + "-data", (CreateCachableObjectDelegate<MeshData>)(() => BuildRaw(capi, stack, voxels, size, anchorToHand)));
	}

	/// <summary>手持/图标用：上传成 GPU 网格并按 Key 缓存。</summary>
	public static MultiTextureMeshRef GetRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels)
	{
		return GetRenderRef(capi, stack, voxels, SizeFor(stack), anchorToHand: true);
	}

	/// <summary>手持/图标用：上传成 GPU 网格并按 Key 缓存。</summary>
	public static MultiTextureMeshRef GetRenderRef(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, float size, bool anchorToHand)
	{
		string key = Key(stack, voxels, size, anchorToHand);
		if (key == null)
		{
			ICoreClientAPI capi2 = capi;
			ItemStack val = stack;
			object obj;
			if (val == null)
			{
				obj = null;
			}
			else
			{
				CollectibleObject collectible = val.Collectible;
				if (collectible == null)
				{
					obj = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)collectible).Code;
					obj = ((code != null) ? code.Path : null);
				}
			}
			if (obj == null)
			{
				obj = "?";
			}
			Diag.Log(capi2, "mesh-nokey-" + (string?)obj, "算不出网格键（体素无效），退回原版");
			return null;
		}
		return ObjectCacheUtil.GetOrCreate<MultiTextureMeshRef>((ICoreAPI)(object)capi, key + "-ref", (CreateCachableObjectDelegate<MultiTextureMeshRef>)(() =>
		{
			MeshData val2 = BuildRaw(capi, stack, voxels, size, anchorToHand);
			ICoreClientAPI capi3 = capi;
			string text = ((val2 == null) ? "fail" : "ok");
			ItemStack val3 = stack;
			object obj2;
			if (val3 == null)
			{
				obj2 = null;
			}
			else
			{
				CollectibleObject collectible2 = val3.Collectible;
				if (collectible2 == null)
				{
					obj2 = null;
				}
				else
				{
					AssetLocation code2 = ((RegistryObject)collectible2).Code;
					obj2 = ((code2 != null) ? code2.Path : null);
				}
			}
			if (obj2 == null)
			{
				obj2 = "?";
			}
			Diag.Log(capi3, "mesh-" + text + "-" + (string?)obj2, key + " verts=" + (val2?.VerticesCount ?? 0));
			return (val2 != null) ? capi.Render.UploadMultiTextureMesh(val2) : null;
		}));
	}

	/// <summary>
	/// 工具架 / 地面 / 书架用：克隆原始网格，补齐地形网格化需要的逐顶点数组，
	/// 再按所在方块实体烘焙摆放姿态。
	/// </summary>
	public static MeshData BuildContained(ICoreClientAPI capi, ItemStack stack, byte[,,] voxels, ITextureAtlasAPI targetAtlas, BlockPos atBlockPos)
	{
		//IL_0061: Unknown result type (might be due to invalid IL or missing references)
		//IL_006b: Expected Obj, but got Unknown
		if (capi == null || stack == null || voxels == null)
		{
			return null;
		}
		MeshData raw = GetRaw(capi, stack, voxels);
		if (raw == null)
		{
			return null;
		}
		MeshData val = raw.Clone();
		try
		{
			int num = -1;
			string text = stack?.Collectible?.Variant?["metal"] ?? "iron";
			TextureAtlasPosition val2 = ((targetAtlas != null) ? targetAtlas[new AssetLocation("game:block/metal/ingot/" + text)] : null);
			if (val2 != null)
			{
				num = val2.atlasTextureId;
			}
			else if (val.TextureIds != null && val.TextureIds.Length != 0)
			{
				num = val.TextureIds[0];
			}
			if (num >= 0)
			{
				if (val.TextureIds == null || val.TextureIds.Length == 0)
				{
					val.TextureIds = new int[1] { num };
					val.TextureIndices = new byte[val.VerticesCount];
					val.TextureIndicesCount = val.VerticesCount;
				}
				else if (val.TextureIndices == null || val.TextureIndices.Length < val.VerticesCount)
				{
					val.TextureIndices = new byte[val.VerticesCount];
					val.TextureIndicesCount = val.VerticesCount;
				}
			}
			int verticesCount = val.VerticesCount;
			if (val.ClimateColorMapIds == null || val.ClimateColorMapIds.Length < verticesCount)
			{
				val.ClimateColorMapIds = new byte[verticesCount];
			}
			if (val.SeasonColorMapIds == null || val.SeasonColorMapIds.Length < verticesCount)
			{
				val.SeasonColorMapIds = new byte[verticesCount];
			}
			if (val.FrostableBits == null || val.FrostableBits.Length < verticesCount)
			{
				val.FrostableBits = new bool[verticesCount];
			}
			if (val.RenderPassesAndExtraBits == null || val.RenderPassesAndExtraBits.Length < verticesCount)
			{
				val.RenderPassesAndExtraBits = new short[verticesCount];
			}
			if (val.Flags == null || val.Flags.Length < verticesCount)
			{
				val.Flags = new int[verticesCount];
			}
			if (val.Rgba == null || val.Rgba.Length < verticesCount * 4)
			{
				val.Rgba = new byte[verticesCount * 4];
				for (int i = 0; i < val.Rgba.Length; i++)
				{
					val.Rgba[i] = byte.MaxValue;
				}
			}
			WeaponPoseKind kind = ItemForgedWeapon.KindAt(capi.World, atBlockPos);
			int lenVoxels = LengthOf(stack, voxels);
			val.ModelTransform(ItemForgedWeapon.PoseTransform(stack, kind, lenVoxels));
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 摆放网格补齐失败: " + ex);
		}
		return val;
	}
}
