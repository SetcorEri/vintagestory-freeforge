using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Freeforge;

public static class ForgeDemo
{
	public const string RawPrefix = "rawweapon-";

	public const string BilletPrefix = "workitem-billet-";

	public const string WeaponPrefix = "weapon-";

	public const string ChannelName = "freeforgeforge";

	/// <summary>砂轮上要磨几下才算开刃完成。</summary>
	public const int GrindHits = 10;

	/// <summary>胚料温度低于这个值才算冷却好，可以开刃。</summary>
	public const float CoolEnough = 40f;

	/// <summary>
	/// 原版 "太烫不能碰" 的门槛是 250 度（GlobalConstants.TooHotToTouchTemperature）。
	/// 低于这个温度原版不会走冷却，所以真正可用淬火范围的下限由 metal.json 的 quenchMinTemp 决定（铁/钢是 815）。
	/// </summary>
	public const float TooHotGate = 250f;

	public const string KStage = "forgeStage";

	public const string KGrind = "forgeGrind";

	public const string KName = "forgeName";

	/// <summary>这次淬火是否在有效温度区间内开始的，冷却到水温才换武器。</summary>
	public const string KQuenchArm = "forgeQuenchArmed";

	public const int StageRaw = 0;

	public const int StageShaped = 1;

	public const int StageSharp = 2;

	public const int StageQuenched = 3;

	public const int StageHandled = 4;

	public const int StageDone = 5;

	internal static ICoreServerAPI ServerApi;

	/// <summary>当前这一侧的 API，冷却介质要拿它取 World。</summary>
	internal static ICoreAPI Api;

	/// <summary>可锻温度兜底值，取不到物品属性时用（和原版工件一个量级）。</summary>
	public const float WorkableTemp = 550f;

	private static ItemStack lastGrindStack;

	private static long lastGrindTick;

	public static bool IsBillet(ItemStack stack)
	{
		AssetLocation val = stack?.Collectible?.Code;
		if (val == (AssetLocation)null)
		{
			return false;
		}
		if (!string.Equals(val.Domain, "freeforge", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (!val.Path.StartsWith("workitem-billet-", StringComparison.OrdinalIgnoreCase))
		{
			return val.Path.StartsWith("rawweapon-", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	/// <summary>
	/// 早期锻出来的是 rawweapon-* 胚料，代码第一段不是 workitem，
	/// 原版熔炉渲染器不认、只会画个空壳。这里把它原地换成 workitem-billet-*，
	/// 属性树整棵搬过去，阶段/名字/体素/温度都不丢。
	/// </summary>
	public static ItemStack UpgradeLegacyBillet(IWorldAccessor world, ItemStack stack)
	{
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0075: Expected Obj, but got Unknown
		//IL_0082: Unknown result type (might be due to invalid IL or missing references)
		//IL_0088: Expected Obj, but got Unknown
		AssetLocation val = stack?.Collectible?.Code;
		if (val == (AssetLocation)null)
		{
			return null;
		}
		if (!string.Equals(val.Domain, "freeforge", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (!val.Path.StartsWith("rawweapon-", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string metal = AnvilFreeforge.GetMetal(stack);
		if (string.IsNullOrEmpty(metal))
		{
			return null;
		}
		Item item = world.GetItem(new AssetLocation("freeforge:workitem-billet-" + metal));
		if (item == null)
		{
			return null;
		}
		ItemStack val2 = new ItemStack(item, stack.StackSize);
		if (stack.Attributes != null)
		{
			val2.Attributes.MergeTree(stack.Attributes.Clone());
		}
		return val2;
	}

	public static bool IsDemoWeapon(ItemStack stack)
	{
		AssetLocation val = stack?.Collectible?.Code;
		if (val != (AssetLocation)null && string.Equals(val.Domain, "freeforge", StringComparison.OrdinalIgnoreCase))
		{
			return val.Path.StartsWith("weapon-", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	public static int GetStage(ItemStack stack)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			return stack.Attributes.GetInt("forgeStage", 0);
		}
		return 0;
	}

	public static void SetStage(ItemStack stack, int stage)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			stack.Attributes.SetInt("forgeStage", stage);
		}
	}

	private static void Tell(IPlayer player, string text)
	{
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val != null && ServerApi != null)
		{
			ServerApi.SendIngameError(val, "freeforge-forge", text, Array.Empty<object>());
		}
	}

	/// <summary>
	/// 手持胚料的右键入口。返回 true 表示这次右键被本功能接管。
	/// </summary>
	public static bool OnInteractStart(ICoreAPI api, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel)
	{
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Invalid comparison between Unknown and I4
		ItemStack stack = ((slot != null) ? slot.Itemstack : null);
		if (!IsBillet(stack))
		{
			return false;
		}
		EntityPlayer val = (EntityPlayer)(object)((byEntity is EntityPlayer) ? byEntity : null);
		if (((val != null) ? val.Player : null) == null)
		{
			return false;
		}
		if ((int)api.Side == 1)
		{
			ItemStack val2 = UpgradeLegacyBillet(api.World, stack);
			if (val2 != null)
			{
				slot.Itemstack = val2;
				slot.MarkDirty();
				stack = val2;
			}
		}
		Block val3 = blockSel?.Block;
		if (val3 == null && blockSel?.Position != (BlockPos)null)
		{
			IWorldAccessor world = api.World;
			if (((world != null) ? world.BlockAccessor : null) != null)
			{
				val3 = api.World.BlockAccessor.GetBlock(blockSel.Position);
			}
		}
		if (val3 != null && blockSel != null)
		{
			blockSel.Block = val3;
		}
		if (IsGrindingWheel(val3))
		{
			return OnGrind(api, slot, stack, val.Player);
		}
		if (val3 is BlockAnvil && IsWeaponAnvilAt(api, blockSel?.Position))
		{
			IPlayer player = val.Player;
			bool? flag;
			if (player == null)
			{
				flag = null;
			}
			else
			{
				EntityPlayer entity = player.Entity;
				if (entity == null)
				{
					flag = null;
				}
				else
				{
					EntityControls controls = ((EntityAgent)entity).Controls;
					flag = ((controls != null) ? new bool?(controls.Sneak) : ((bool?)null));
				}
			}
			bool? flag2 = flag;
			if (flag2 == true)
			{
				return OnThinStart(api, stack, val.Player);
			}
		}
		ICoolingMedium val4 = FindCoolingMedium(api, blockSel, out var found);
		if (val4 != null)
		{
			return TryQuenchStart(api, stack, val.Player, val4, found);
		}
		if (blockSel == null)
		{
			return OnRightClickAir(api, slot, stack, val.Player);
		}
		return false;
	}

	/// <summary>
	/// 这个坐标上是不是武器砧（自由锻造用的那种）。敲薄只认武器砧，普通金属砧保持原版。
	/// </summary>
	public static bool IsWeaponAnvilAt(ICoreAPI api, BlockPos pos)
	{
		object obj;
		if (api == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = api.World;
			obj = ((world != null) ? world.BlockAccessor : null);
		}
		if (obj == null || pos == (BlockPos)null)
		{
			return false;
		}
		BlockEntity blockEntity = api.World.BlockAccessor.GetBlockEntity(pos);
		BlockEntityAnvil val = (BlockEntityAnvil)(object)((blockEntity is BlockEntityAnvil) ? blockEntity : null);
		if (val != null)
		{
			return AnvilFreeforge.IsWeaponAnvil(val);
		}
		return false;
	}

	/// <summary>
	/// 整体敲薄：这块料得是烧热的（低于可锻温度敲不动，和砧上锤料一个道理），
	/// 满足条件就让客户端弹厚度选择框；具体写值在 OnThinMessage 里做。
	/// </summary>
	private static bool OnThinStart(ICoreAPI api, ItemStack stack, IPlayer player)
	{
		//IL_0061: Unknown result type (might be due to invalid IL or missing references)
		//IL_0067: Invalid comparison between Unknown and I4
		//IL_0041: Unknown result type (might be due to invalid IL or missing references)
		//IL_0047: Invalid comparison between Unknown and I4
		float temperature = stack.Collectible.GetTemperature(api.World, stack);
		JsonObject attributes = stack.Collectible.Attributes;
		float num = ((attributes != null) ? attributes["workableTemperature"].AsFloat(550f) : 550f);
		if (temperature < num)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("err-thin-cold"));
			}
			return true;
		}
		if ((int)api.Side == 1)
		{
			IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
			if (val != null && ServerApi != null)
			{
				ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenThinPickerMessage>(new OpenThinPickerMessage
				{
					Current = WeaponGeometry.ThinTargetOf(stack)
				}, new IServerPlayer[1] { val });
			}
		}
		return true;
	}

	/// <summary>客户端选完厚度：写进这块料自己的属性，顺手切平滑外观并重建网格。</summary>
	private static void OnThinMessage(IServerPlayer player, WeaponThinMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		ItemSlot activeHotbarSlot = ((IPlayer)player).InventoryManager.ActiveHotbarSlot;
		ItemStack val = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		if (((val != null) ? val.Collectible : null) == null || !IsBillet(val))
		{
			Reply(player, Loc.L("err-thin-billet"));
			return;
		}
		float temperature = val.Collectible.GetTemperature((IWorldAccessor)(object)ServerApi.World, val);
		JsonObject attributes = val.Collectible.Attributes;
		float num = ((attributes != null) ? attributes["workableTemperature"].AsFloat(550f) : 550f);
		if (temperature < num)
		{
			Reply(player, Loc.L("err-thin-cold"));
			return;
		}
		float num2 = WeaponGeometry.ClampThinTarget(msg?.Thin ?? 0f);
		if (num2 <= 0f)
		{
			val.Attributes.RemoveAttribute("ffThinVox");
		}
		else
		{
			val.Attributes.SetFloat("ffThinVox", num2);
		}
		if (!string.Equals(WeaponMeshBuilder.ModeOf(val), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			val.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(val, activeHotbarSlot);
		Reply(player, (num2 <= 0f) ? Loc.L("msg-thin-restored") : Loc.L("msg-thin-done", num2.ToString("0.##")));
	}

	/// <summary>
	/// 客户端摆好的分区形变：写成这块料自己的属性并重建网格。
	/// 已经是成品武器也允许改（不再要求温度），因为这是"形状"不是"锻打"。
	/// </summary>
	private static void OnSectionMessage(IServerPlayer player, WeaponSectionMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		ItemSlot activeHotbarSlot = ((IPlayer)player).InventoryManager.ActiveHotbarSlot;
		ItemStack val = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		if (((val != null) ? val.Collectible : null) == null)
		{
			Reply(player, Loc.L("err-thin-billet"));
			return;
		}
		float[] array = msg?.Data;
		List<WeaponSections.Sec> list = new List<WeaponSections.Sec>();
		if (array != null && array.Length != 0)
		{
			int num = 8;
			if (array.Length % 8 != 0)
			{
				num = ((array.Length % 7 == 0) ? 7 : 5);
			}
			for (int i = 0; i + 4 < array.Length; i += num)
			{
				list.Add(new WeaponSections.Sec
				{
					X0 = (int)Math.Round(array[i]),
					X1 = (int)Math.Round(array[i + 1]),
					Z0 = (int)Math.Round(array[i + 2]),
					Z1 = (int)Math.Round(array[i + 3]),
					Angle = array[i + 4],
					OffX = ((num >= 7 && i + 5 < array.Length) ? array[i + 5] : 0f),
					OffZ = ((num >= 7 && i + 6 < array.Length) ? array[i + 6] : 0f),
					Parent = ((num >= 8 && i + 7 < array.Length) ? ((int)Math.Round(array[i + 7])) : (-1))
				});
			}
		}
		WeaponSections.Save(val, list);
		if (list.Count > 0 && !string.Equals(WeaponMeshBuilder.ModeOf(val), "smooth", StringComparison.OrdinalIgnoreCase))
		{
			val.Attributes.SetString("ffRenderMode", "smooth");
		}
		WeaponMeshBuilder.BumpGeometryRevision(val, activeHotbarSlot);
		Reply(player, (list.Count > 0) ? Loc.L("msg-section-done", list.Count) : Loc.L("msg-section-cleared"));
	}

	/// <summary>
	/// 砂轮有「空砂轮 / 装了磨石 / 装了传动轴变成 grindingwheelassembly」几种状态，
	/// 方块类也跟着换，所以一律按方块代码判断，不看类型。
	/// </summary>
	public static bool IsGrindingWheel(Block block)
	{
		object obj;
		if (block == null)
		{
			obj = null;
		}
		else
		{
			AssetLocation code = ((RegistryObject)block).Code;
			obj = ((code != null) ? code.Path : null);
		}
		return ((string)obj)?.StartsWith("grindingwheel", StringComparison.OrdinalIgnoreCase) ?? false;
	}

	private static bool IsWater(Block block)
	{
		return IsWaterBlock(block);
	}

	public static bool IsWaterBlock(Block block)
	{
		object obj;
		if (block == null)
		{
			obj = null;
		}
		else
		{
			AssetLocation code = ((RegistryObject)block).Code;
			obj = ((code != null) ? code.Path : null);
		}
		string text = (string)obj;
		if (text == null)
		{
			return false;
		}
		string text2 = text.Split('-')[0];
		if (!(text2 == "water"))
		{
			return text2 == "saltwater";
		}
		return true;
	}

	/// <summary>
	/// 水方块没有选择框，点水时 BlockSelection 里的 Block 是空的，但坐标是有的。
	/// 原版 getCoolingMedium 就是拿这个坐标去取液体层（layer 2）的方块，这里照做。
	/// </summary>
	public static Block GetWaterAt(ICoreAPI api, BlockSelection blockSel)
	{
		object obj;
		if (api == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = api.World;
			obj = ((world != null) ? world.BlockAccessor : null);
		}
		if (obj == null || blockSel?.Position == (BlockPos)null)
		{
			return null;
		}
		Block block = api.World.BlockAccessor.GetBlock(blockSel.Position, 2);
		if (IsWaterBlock(block))
		{
			return block;
		}
		Block block2 = api.World.BlockAccessor.GetBlock(blockSel.Position);
		if (!IsWaterBlock(block2))
		{
			return null;
		}
		return block2;
	}

	private static bool OnGrind(ICoreAPI api, ItemSlot slot, ItemStack stack, IPlayer player)
	{
		//IL_0031: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Invalid comparison between Unknown and I4
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Invalid comparison between Unknown and I4
		//IL_00da: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e0: Invalid comparison between Unknown and I4
		//IL_00a3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Invalid comparison between Unknown and I4
		long elapsedMilliseconds = api.World.ElapsedMilliseconds;
		if (stack == lastGrindStack && elapsedMilliseconds - lastGrindTick < 150)
		{
			return true;
		}
		int stage = GetStage(stack);
		if (stage < 1)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-need-first", Loc.L("demo-step-shape")));
			}
			return true;
		}
		if (stage >= 2)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-already-sharp"));
			}
			return true;
		}
		float temperature = stack.Collectible.GetTemperature(api.World, stack);
		if (temperature > 40f)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-too-hot", temperature, 40f));
			}
			return true;
		}
		if ((int)api.Side != 1)
		{
			return true;
		}
		lastGrindStack = stack;
		lastGrindTick = elapsedMilliseconds;
		int num = stack.Attributes.GetInt("forgeGrind", 0) + 1;
		stack.Attributes.SetInt("forgeGrind", num);
		if (num >= 10)
		{
			SetStage(stack, 2);
			stack.Attributes.SetInt("forgeGrind", 0);
			Tell(player, Loc.L("demo-sharp-done"));
		}
		else
		{
			Tell(player, Loc.L("demo-grinding", num, 10));
		}
		slot.MarkDirty();
		return true;
	}

	private static bool OnRightClickAir(ICoreAPI api, ItemSlot slot, ItemStack stack, IPlayer player)
	{
		//IL_013b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Invalid comparison between Unknown and I4
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_010a: Invalid comparison between Unknown and I4
		//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b1: Invalid comparison between Unknown and I4
		//IL_008b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Invalid comparison between Unknown and I4
		int stage = GetStage(stack);
		switch (stage)
		{
		case 3:
		{
			IPlayerInventoryManager inventoryManager = player.InventoryManager;
			ItemSlot val = ((inventoryManager != null) ? inventoryManager.OffhandHotbarSlot : null);
			ItemStack val2 = ((val != null) ? val.Itemstack : null);
			if (val2 != null)
			{
				CollectibleObject collectible = val2.Collectible;
				object a;
				if (collectible == null)
				{
					a = null;
				}
				else
				{
					AssetLocation code = ((RegistryObject)collectible).Code;
					a = ((code != null) ? code.Domain : null);
				}
				if (string.Equals((string?)a, "game", StringComparison.OrdinalIgnoreCase))
				{
					CollectibleObject collectible2 = val2.Collectible;
					object a2;
					if (collectible2 == null)
					{
						a2 = null;
					}
					else
					{
						AssetLocation code2 = ((RegistryObject)collectible2).Code;
						a2 = ((code2 != null) ? code2.Path : null);
					}
					if (string.Equals((string?)a2, "stick", StringComparison.OrdinalIgnoreCase))
					{
						if ((int)api.Side != 1)
						{
							return true;
						}
						int stackSize = val2.StackSize;
						val2.StackSize = stackSize - 1;
						if (val2.StackSize <= 0)
						{
							val.Itemstack = null;
						}
						val.MarkDirty();
						SetStage(stack, 4);
						slot.MarkDirty();
						Tell(player, Loc.L("demo-handle-done"));
						return true;
					}
				}
			}
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-need-stick"));
			}
			return true;
		}
		case 4:
			if ((int)api.Side == 2)
			{
				ICoreClientAPI val3 = (ICoreClientAPI)(object)((api is ICoreClientAPI) ? api : null);
				if (val3 != null)
				{
					string initial = stack.Attributes.GetString("forgeName", "");
					ForgeDemoClient.OpenNamingDialog(val3, initial);
				}
			}
			return true;
		default:
			if ((int)api.Side == 1)
			{
				string text;
				if (stage < 1)
				{
					text = Loc.L("demo-step-shape");
				}
				else
				{
					text = ((stage == 1) ? Loc.L("demo-step-grind") : Loc.L("demo-step-quench"));
				}
				Tell(player, Loc.L("demo-need-first", text));
			}
			return true;
		}
	}

	/// <summary>
	/// 淬火入口。热胚料 + 原版冷却介质（水 / 装水的桶），这里负责校验温度和阶段、打标记并按住降温。
	/// 降温本身走原版 ICoolingMedium.CoolNow → CollectibleBehaviorQuenchable.CoolToTemperature，
	/// 凉到目标温度后由服务端巡检换成武器。
	/// </summary>
	private static bool TryQuenchStart(ICoreAPI api, ItemStack stack, IPlayer player, ICoolingMedium medium, BlockPos coolPos)
	{
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Invalid comparison between Unknown and I4
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Invalid comparison between Unknown and I4
		//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ad: Invalid comparison between Unknown and I4
		//IL_00e9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ef: Invalid comparison between Unknown and I4
		int stage = GetStage(stack);
		if (stage >= 3)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-already-quenched"));
			}
			return true;
		}
		if (stage < 2)
		{
			if ((int)api.Side == 1)
			{
				string text = ((stage < 1) ? Loc.L("demo-step-shape") : Loc.L("demo-step-grind"));
				Tell(player, Loc.L("demo-need-first", text));
			}
			return true;
		}
		string metal = AnvilFreeforge.GetMetal(stack);
		MetalQuenchTable.Get(api, metal, out var min, out var max);
		float temperature = stack.Collectible.GetTemperature(api.World, stack);
		if (temperature < min)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-too-cool", temperature, Loc.Metal(metal), min));
			}
			return true;
		}
		if (temperature > max)
		{
			if ((int)api.Side == 1)
			{
				Tell(player, Loc.L("demo-overheat", temperature, Loc.Metal(metal), max));
			}
			return true;
		}
		stack.Attributes.SetInt("forgeQuenchArmed", 1);
		return true;
	}

	/// <summary>按住水时的每步降温，节奏和原版一致：0.02 → 200*0.02 = 4 度/次。</summary>
	public static void CoolOneStep(ICoreAPI api, ItemSlot slot, BlockPos pos, ICoolingMedium medium, float step)
	{
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Invalid comparison between Unknown and I4
		//IL_005d: Unknown result type (might be due to invalid IL or missing references)
		//IL_006a: Expected Obj, but got Unknown
		if (((api != null) ? api.World : null) == null || medium == null || pos == (BlockPos)null)
		{
			return;
		}
		bool flag = (int)api.Side != 1;
		try
		{
			medium.CoolNow(slot, new Vec3d((double)pos.X + 0.5, (double)pos.Y + 0.5, (double)pos.Z + 0.5), step, flag);
		}
		catch (Exception ex)
		{
			api.Logger.Debug("[freeforge] 冷却调用异常（已忽略）：{0}", new object[1] { ex.Message });
		}
	}

	/// <summary>
	/// 找光标指向的原版冷却介质：水方块（BlockForFluidsLayer 自带 ICoolingMedium）、
	/// 装水的木桶/水缸（BlockEntityBarrel），统一按方块接口取，不再自己造介质。
	/// 水没有选择框，点到水面时坐标可能落在水面上方的空气里，所以往下、往上各试一格。
	/// </summary>
	public static ICoolingMedium FindCoolingMedium(ICoreAPI api, BlockSelection blockSel, out BlockPos found)
	{
		found = null;
		object obj;
		if (api == null)
		{
			obj = null;
		}
		else
		{
			IWorldAccessor world = api.World;
			obj = ((world != null) ? world.BlockAccessor : null);
		}
		if (obj == null || blockSel?.Position == (BlockPos)null)
		{
			return null;
		}
		BlockPos[] array = new BlockPos[3]
		{
			blockSel.Position,
			blockSel.Position.AddCopy(0, 1, 0),
			blockSel.Position.AddCopy(0, -1, 0)
		};
		foreach (BlockPos val in array)
		{
			Block block = api.World.BlockAccessor.GetBlock(val, 2);
			ICoolingMedium val2 = ((block != null) ? block.GetInterface<ICoolingMedium>(api.World, val) : null);
			if (val2 != null)
			{
				found = val;
				return val2;
			}
			Block block2 = api.World.BlockAccessor.GetBlock(val);
			if (block2 != null && block2 != block)
			{
				val2 = block2.GetInterface<ICoolingMedium>(api.World, val);
				if (val2 != null)
				{
					found = val;
					return val2;
				}
			}
		}
		return null;
	}

	/// <summary>把胚料换成武器物品，保留体素形状、名字和材质。</summary>
	public static ItemStack CreateWeapon(IWorldAccessor world, ItemStack billet)
	{
		//IL_001d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Expected Obj, but got Unknown
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0035: Expected Obj, but got Unknown
		string metal = AnvilFreeforge.GetMetal(billet);
		if (string.IsNullOrEmpty(metal))
		{
			return null;
		}
		Item item = world.GetItem(new AssetLocation("freeforge:weapon-" + metal));
		if (item == null)
		{
			return null;
		}
		ItemStack val = new ItemStack(item, 1);
		byte[] bytes = billet.Attributes.GetBytes("voxels", (byte[])null);
		if (bytes != null && bytes.Length != 0)
		{
			val.Attributes.SetBytes("voxels", bytes);
		}
		string[] array = new string[9] { "ffCutHist", "ffCutPts", "ffMask", "ffRefineBaseSub", "ffEdge", "ffRenderMode", "ffThinVox", "forgeFlip", "ffPlanes" };
		foreach (string text in array)
		{
			IAttribute val2 = billet.Attributes[text];
			if (val2 != null)
			{
				val.Attributes[text] = val2.Clone();
			}
		}
		if (!val.Attributes.HasAttribute("ffRenderMode") && (val.Attributes.HasAttribute("ffEdge") || val.Attributes.HasAttribute("ffMask") || val.Attributes.HasAttribute("ffCutPts") || val.Attributes.HasAttribute("ffPlanes")))
		{
			val.Attributes.SetString("ffRenderMode", "smooth");
		}
		string text2 = billet.Attributes.GetString("forgeName", (string)null);
		if (!string.IsNullOrEmpty(text2))
		{
			val.Attributes.SetString("customName", text2);
		}
		val.Attributes.SetString("weaponMetal", metal);
		val.Attributes.SetInt("quenched", 1);
		((CollectibleObject)item).SetTemperature(world, val, 20f, true);
		ItemForgedWeapon.RecomputeStats(val);
		return val;
	}

	/// <summary>把服务端这一份物品属性打包推给客户端（精修后客户端那份不会自己跟着变）。</summary>
	public static void SendRefineSync(IServerPlayer player, ItemStack stack)
	{
		//IL_001f: Unknown result type (might be due to invalid IL or missing references)
		if (player != null && ((stack != null) ? stack.Attributes : null) != null && ServerApi != null)
		{
			byte[] data = ((TreeAttribute)stack.Attributes).ToBytes();
			ServerApi.Network.GetChannel("freeforgeforge").SendPacket<RefineSyncMessage>(new RefineSyncMessage
			{
				Data = data
			}, new IServerPlayer[1] { player });
		}
	}

	/// <summary>
	/// 面板提交的一刀：先核对面板看到的体素哈希，再走与命令完全相同的 Apply。
	/// </summary>
	private static void OnRefineStrokeMessage(IServerPlayer player, RefineStrokeMessage msg)
	{
		if (player == null || msg == null || (!msg.PlaneCut && (msg.Xs == null || msg.Zs == null)))
		{
			return;
		}
		IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
		ItemSlot val = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		ItemStack val2 = ((val != null) ? val.Itemstack : null);
		if (val2 == null || !WeaponMeshBuilder.IsBillet(val2))
		{
			Reply(player, Loc.L("err-refine-billet"));
			return;
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(val2);
		if (array == null)
		{
			Reply(player, Loc.L("err-refine-novoxels"));
			return;
		}
		if (WeaponMeshBuilder.Hash(array) != msg.ExpectHash)
		{
			Reply(player, Loc.L("err-refine-stale"));
			SendRefineSync(player, val2);
			return;
		}
		if (msg.ClearEdge)
		{
			WeaponRefine.ClearEdges(val2);
			val.MarkDirty();
			SendRefineSync(player, val2);
			Reply(player, Loc.L("msg-edge-clear"));
			return;
		}
		WeaponRefine.Outcome outcome;
		if (msg.PlaneCut)
		{
			if (!PlaneCut.TryRead(new float[4] { msg.PlaneNx, msg.PlaneNy, msg.PlaneNz, msg.PlaneD }, out var plane))
			{
				Reply(player, Loc.L("err-refine-line"));
				return;
			}
			outcome = WeaponRefine.ApplyPlaneCut(val2, plane.Nx, plane.Ny, plane.Nz, plane.D);
			if (!outcome.Ok)
			{
				string text;
				if (outcome.ErrorKey == "err-refine-limit")
				{
					text = Loc.L("err-refine-limit", outcome.PercentRemain);
				}
				else
				{
					text = ((outcome.ErrorKey == "err-refine-empty-paint" || outcome.ErrorKey == "err-refine-line") ? Loc.L(outcome.ErrorKey) : Loc.L(outcome.ErrorKey, outcome.GridW, outcome.GridH));
				}
				ICoreServerAPI serverApi = ServerApi;
				if (serverApi != null)
				{
					serverApi.SendIngameError(player, outcome.ErrorKey, text, Array.Empty<object>());
				}
				SendRefineSync(player, val2);
			}
			else
			{
				val.MarkDirty();
				SendRefineSync(player, val2);
				Reply(player, Loc.L("msg-refine", outcome.RemovedSub, ((float)outcome.RemovedSub / 4f).ToString("0.##"), outcome.BeforeSub, outcome.AfterSub, outcome.AllowanceSub));
			}
			return;
		}
		if (msg.Edge)
		{
			if (msg.Brush)
			{
				outcome = WeaponRefine.ApplyEdgeBrush(val2, msg.Xs, msg.Zs);
			}
			else
			{
				if (msg.Xs.Length < 2 || msg.Zs.Length < 2)
				{
					Reply(player, Loc.L("err-refine-line"));
					return;
				}
				outcome = WeaponRefine.ApplyEdge(val2, msg.Xs, msg.Zs);
			}
			if (!outcome.Ok)
			{
				ICoreServerAPI serverApi = ServerApi;
				if (serverApi != null)
				{
					serverApi.SendIngameError(player, outcome.ErrorKey, Loc.L(outcome.ErrorKey), Array.Empty<object>());
				}
				SendRefineSync(player, val2);
			}
			else
			{
				val.MarkDirty();
				SendRefineSync(player, val2);
				List<float[]> list = WeaponRefine.LoadEdgesRaw(val2);
				float num = WeaponRefine.EdgeLengthSub(list);
				Reply(player, Loc.L("msg-edge", list.Count, (num / 4f).ToString("0.#")));
			}
			return;
		}
		if (!msg.Line)
		{
			outcome = ((!msg.Brush) ? WeaponRefine.Apply(val2, msg.Xs, msg.Zs, msg.KeepX, msg.KeepZ, msg.Closed) : WeaponRefine.ApplyBrush(val2, msg.Xs, msg.Zs));
		}
		else
		{
			if (msg.Xs.Length < 2 || msg.Zs.Length < 2)
			{
				Reply(player, Loc.L("err-refine-line"));
				return;
			}
			outcome = WeaponRefine.ApplyCut(val2, msg.Xs, msg.Zs, msg.Side, msg.Extend);
			ICoreServerAPI serverApi2 = ServerApi;
			if (serverApi2 != null)
			{
				ILogger logger = ((ICoreAPI)serverApi2).Logger;
				if (logger != null)
				{
					logger.Notification("[freeforge] 裁切：点 {0}→{1} 侧={2} ok={3} 错误={4} 磨掉={5} 保留={6} 刀口数={7} 掩码={8}", new object[9]
					{
						msg.Xs[0] + "," + msg.Zs[0],
						msg.Xs[msg.Xs.Length - 1] + "," + msg.Zs[msg.Zs.Length - 1],
						msg.Side,
						outcome.Ok,
						outcome.ErrorKey ?? "-",
						outcome.RemovedSub,
						outcome.AfterSub,
						WeaponRefine.LoadCuts(val2).Count,
						(WeaponRefine.LoadMask(val2, WeaponMeshBuilder.VoxelsOf(val2), WeaponGeometry.Pack(WeaponMeshBuilder.VoxelsOf(val2), val2.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(val2))) != null) ? "有" : "无"
					});
				}
			}
		}
		if (!outcome.Ok)
		{
			string text;
			if (outcome.ErrorKey == "err-refine-limit")
			{
				text = Loc.L("err-refine-limit", outcome.PercentRemain);
			}
			else
			{
				text = ((outcome.ErrorKey == "err-refine-empty-paint" || outcome.ErrorKey == "err-refine-line") ? Loc.L(outcome.ErrorKey) : Loc.L(outcome.ErrorKey, outcome.GridW, outcome.GridH));
			}
			ICoreServerAPI serverApi3 = ServerApi;
			if (serverApi3 != null)
			{
				serverApi3.SendIngameError(player, outcome.ErrorKey, text, Array.Empty<object>());
			}
			SendRefineSync(player, val2);
		}
		else
		{
			val.MarkDirty();
			SendRefineSync(player, val2);
			Reply(player, Loc.L("msg-refine", outcome.RemovedSub, ((float)outcome.RemovedSub / 4f).ToString("0.##"), outcome.BeforeSub, outcome.AfterSub, outcome.AllowanceSub));
		}
	}

	private static void Reply(IServerPlayer player, string text)
	{
		ICoreServerAPI serverApi = ServerApi;
		if (serverApi != null)
		{
			serverApi.SendMessage((IPlayer)(object)player, GlobalConstants.GeneralChatGroup, text, (EnumChatType)4, (string)null);
		}
	}

	public static void InitServer(ICoreServerAPI api)
	{
		ServerApi = api;
		Api = (ICoreAPI)(object)api;
		api.Network.RegisterChannel("freeforgeforge").RegisterMessageType(typeof(WeaponNameMessage)).RegisterMessageType(typeof(WeaponPoseMessage))
			.RegisterMessageType(typeof(WeaponPoseAdjustMessage))
			.RegisterMessageType(typeof(RefineSyncMessage))
			.RegisterMessageType(typeof(RefineStrokeMessage))
			.RegisterMessageType(typeof(WeaponSwingMessage))
			.RegisterMessageType(typeof(OpenSwingPickerMessage))
			.RegisterMessageType(typeof(WeaponThinMessage))
			.RegisterMessageType(typeof(OpenThinPickerMessage))
			.RegisterMessageType(typeof(WeaponSectionMessage))
			.RegisterMessageType(typeof(OpenRefineUiMessage))
			.SetMessageHandler<WeaponNameMessage>((NetworkClientMessageHandler<WeaponNameMessage>)OnNameMessage)
			.SetMessageHandler<RefineStrokeMessage>((NetworkClientMessageHandler<RefineStrokeMessage>)OnRefineStrokeMessage)
			.SetMessageHandler<WeaponSwingMessage>((NetworkClientMessageHandler<WeaponSwingMessage>)OnSwingMessage)
			.SetMessageHandler<WeaponThinMessage>((NetworkClientMessageHandler<WeaponThinMessage>)OnThinMessage)
			.SetMessageHandler<WeaponSectionMessage>((NetworkClientMessageHandler<WeaponSectionMessage>)OnSectionMessage)
			.SetMessageHandler<WeaponPoseAdjustMessage>((NetworkClientMessageHandler<WeaponPoseAdjustMessage>)OnPoseAdjustMessage);
		((IEventAPI)api.Event).RegisterGameTickListener((Action<float>)QuenchCheckTick, 100, 0);
	}

	/// <summary>
	/// UI 的一次微调：客户端只报“目标绝对值”，服务端把它写进那一把武器自己的属性里。
	/// 属性跟着物品堆叠走，所以别的武器、原版物品都不会被牵动。
	/// </summary>
	private static void OnPoseAdjustMessage(IServerPlayer player, WeaponPoseAdjustMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		WeaponPoseKind kind = (WeaponPoseKind)msg.Kind;
		ItemSlot val = ((kind == WeaponPoseKind.Hand) ? ((IPlayer)player).InventoryManager.ActiveHotbarSlot : FindPoseSlot(player, msg));
		object obj;
		if (val == null)
		{
			obj = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj != null && WeaponMeshBuilder.IsForgeItem(val.Itemstack))
		{
			WeaponPose.SetValue(val.Itemstack, kind, msg.Axis, msg.Value);
			val.MarkDirty();
			if (kind != WeaponPoseKind.Hand)
			{
				ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
				{
					Target = 6,
					X = msg.Bx,
					Y = msg.By,
					Z = msg.Bz
				}, new IServerPlayer[1] { player });
			}
		}
	}

	private static ItemSlot FindPoseSlot(IServerPlayer player, WeaponPoseAdjustMessage msg)
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Expected Obj, but got Unknown
		BlockPos val = new BlockPos(msg.Bx, msg.By, msg.Bz);
		BlockEntity blockEntity = ((IWorldAccessor)ServerApi.World).BlockAccessor.GetBlockEntity(val);
		if (blockEntity == null)
		{
			return null;
		}
		IInventory val2 = null;
		IBlockEntityContainer val3 = (IBlockEntityContainer)(object)((blockEntity is IBlockEntityContainer) ? blockEntity : null);
		if (val3 != null)
		{
			val2 = val3.Inventory;
		}
		else
		{
			object? obj = ((object)blockEntity).GetType().GetField("inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(blockEntity);
			val2 = (IInventory)((obj is IInventory) ? obj : null);
		}
		if (val2 == null)
		{
			return null;
		}
		if (msg.SelIndex >= 0 && msg.SelIndex < ((IReadOnlyCollection<ItemSlot>)val2).Count)
		{
			ItemSlot val4 = val2[msg.SelIndex];
			object obj2;
			if (val4 == null)
			{
				obj2 = null;
			}
			else
			{
				ItemStack itemstack = val4.Itemstack;
				obj2 = ((itemstack != null) ? itemstack.Collectible : null);
			}
			if (obj2 is ItemForgedWeapon)
			{
				return val4;
			}
		}
		foreach (ItemSlot item in (IEnumerable<ItemSlot>)val2)
		{
			object obj3;
			if (item == null)
			{
				obj3 = null;
			}
			else
			{
				ItemStack itemstack2 = item.Itemstack;
				obj3 = ((itemstack2 != null) ? itemstack2.Collectible : null);
			}
			if (obj3 is ItemForgedWeapon)
			{
				return item;
			}
		}
		return null;
	}

	private static void QuenchCheckTick(float dt)
	{
		ICoreServerAPI serverApi = ServerApi;
		object obj;
		if (serverApi == null)
		{
			obj = null;
		}
		else
		{
			IServerWorldAccessor world = serverApi.World;
			obj = ((world != null) ? ((IWorldAccessor)world).AllOnlinePlayers : null);
		}
		if (obj == null)
		{
			return;
		}
		IPlayer[] allOnlinePlayers = ((IWorldAccessor)ServerApi.World).AllOnlinePlayers;
		foreach (IPlayer val in allOnlinePlayers)
		{
			if (((val != null) ? val.InventoryManager : null) != null)
			{
				TryFinishQuench(val, val.InventoryManager.ActiveHotbarSlot);
				TryFinishQuench(val, val.InventoryManager.OffhandHotbarSlot);
			}
		}
	}

	private static void TryFinishQuench(IPlayer player, ItemSlot slot)
	{
		ItemStack val = ((slot != null) ? slot.Itemstack : null);
		if (IsBillet(val) && val.Attributes.GetInt("forgeQuenchArmed", 0) > 0 && GetStage(val) == 2 && !(val.Collectible.GetTemperature((IWorldAccessor)(object)ServerApi.World, val) > 21f))
		{
			val.Attributes.SetInt("forgeQuenchArmed", 0);
			SetStage(val, 3);
			slot.MarkDirty();
			((ICoreAPI)ServerApi).Logger.Notification("[freeforge] 淬火完成：{0} 金属={1}", new object[2]
			{
				((RegistryObject)val.Collectible).Code,
				AnvilFreeforge.GetMetal(val)
			});
			IServerPlayer val2 = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
			if (val2 != null)
			{
				ServerApi.SendIngameError(val2, "freeforge-forge", Loc.L("demo-quench-done"), Array.Empty<object>());
			}
		}
	}

	private static void OnNameMessage(IServerPlayer player, WeaponNameMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) == null)
		{
			return;
		}
		ItemSlot activeHotbarSlot = ((IPlayer)player).InventoryManager.ActiveHotbarSlot;
		ItemStack val = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
		if (!IsBillet(val) || GetStage(val) != 4)
		{
			return;
		}
		string text = (msg?.Name ?? "").Trim();
		if (text.Length != 0)
		{
			if (text.Length > 24)
			{
				text = text.Substring(0, 24);
			}
			val.Attributes.SetString("forgeName", text);
			ItemStack val2 = CreateWeapon((IWorldAccessor)(object)ServerApi.World, val);
			if (val2 == null)
			{
				((ICoreAPI)ServerApi).Logger.Warning("[freeforge] 取名后换武器失败：金属={0}", new object[1] { AnvilFreeforge.GetMetal(val) });
				activeHotbarSlot.MarkDirty();
				return;
			}
			val2.Attributes.SetString("forgeName", text);
			activeHotbarSlot.Itemstack = val2;
			activeHotbarSlot.MarkDirty();
			Tell((IPlayer)(object)player, Loc.L("demo-named-done", text));
			ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenSwingPickerMessage>(new OpenSwingPickerMessage(), new IServerPlayer[1] { player });
		}
	}

	/// <summary>让客户端把精修面板打开（/refineui 与热键都走这里）。</summary>
	public static void SendOpenRefineUi(IServerPlayer player)
	{
		if (player != null && ServerApi != null)
		{
			ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenRefineUiMessage>(new OpenRefineUiMessage(), new IServerPlayer[1] { player });
		}
	}

	/// <summary>客户端选完动作组：只写手上这一把的属性。</summary>
	private static void OnSwingMessage(IServerPlayer player, WeaponSwingMessage msg)
	{
		if (((player != null) ? ((IPlayer)player).InventoryManager : null) != null)
		{
			if (!SwingAnimationSets.Apply(((IPlayer)player).InventoryManager.ActiveHotbarSlot, msg?.Set, out var displayName))
			{
				Reply(player, Loc.L("err-anim-set"));
				return;
			}
			Reply(player, Loc.L("msg-anim-set", displayName));
		}
	}
}
