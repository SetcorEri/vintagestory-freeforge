/// <summary>成品武器的摆位与手持变换：挂架、地面、书架三种姿态，以及舌具/柄的安装。</summary>

using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Freeforge;

public static class WeaponPose
{
	public const float HandXDefault = -0.5f;

	public const float HandYDefault = 0.3f;

	public const float HandZDefault = -0.04f;

	public const float HandRotXDefault = 0f;

	public const float HandRotYDefault = 0f;

	public const float HandRotZDefault = 0f;

	public const float TongXDefault = -0.9f;

	public const float TongYDefault = -0.74f;

	public const float TongZDefault = -0.39f;

	public const float TongRotXDefault = -102f;

	public const float TongRotYDefault = -109f;

	public const float TongRotZDefault = 16f;

	public const float RackXDefault = -1.5f;

	public const float RackYDefault = 0.8f;

	public const float RackZDefault = -0.65f;

	public const float RackScaleDefault = 1.66f;

	public const float GroundXDefault = -0.8f;

	public const float GroundYDefault = 0.2f;

	public const float GroundZDefault = -0.6f;

	public const float GroundOriginXDefault = 1.25f;

	public const float GroundRotXDefault = 41f;

	public const float GroundRotYDefault = 90f;

	public const float GroundRotZDefault = -87f;

	public const float GuiXDefault = -5f;

	public const float GuiYDefault = -33f;

	public const float GuiZDefault = 0f;

	public const float GuiScaleDefault = 1.5f;

	public const float ShelfXDefault = -1.5f;

	public const float ShelfYDefault = 0.8f;

	public const float ShelfZDefault = -0.65f;

	public const int LongLengthThresholdDefault = 16;

	public const float RackLongXDefault = -1.5f;

	public const float RackLongYDefault = 0.8f;

	public const float RackLongZDefault = -0.65f;

	public const float RackLongScaleDefault = 1.66f;

	public const float GroundLongXDefault = -0.5f;

	public const float GroundLongYDefault = 0.65f;

	public const float GroundLongZDefault = -0.5f;

	public const float GroundLongOriginXDefault = 1.25f;

	public const float GroundLongRotXDefault = 16f;

	public const float GroundLongRotYDefault = 150f;

	public const float GroundLongRotZDefault = -77f;

	public const float Step = 0.05f;

	/// <summary>角度调整的步长（度）。</summary>
	public const float RotStep = 5f;

	private const string ConfigFile = "freeforge-weaponpose.json";

	/// <summary>全局默认值，存在 ModConfig 目录。单把武器的微调不写这里，只写那把武器自己的属性。</summary>
	public static WeaponPoseConfig Cfg = new WeaponPoseConfig();

	private static bool defaultsWritten = false;

	private static readonly HashSet<string> tongApplied = new HashSet<string>();

	public static void Load(ICoreClientAPI capi)
	{
		WeaponPoseConfig weaponPoseConfig = ((ICoreAPICommon)capi).LoadModConfig<WeaponPoseConfig>("freeforge-weaponpose.json");
		if (weaponPoseConfig != null)
		{
			Cfg = weaponPoseConfig;
		}
		defaultsWritten = false;
	}

	public static void Save(ICoreClientAPI capi)
	{
		((ICoreAPICommon)capi).StoreModConfig<WeaponPoseConfig>(Cfg, "freeforge-weaponpose.json");
	}

	/// <summary>这一把武器在某一套姿态里，某个轴当前实际用的是多少（没有自己的值就取默认）。</summary>
	public static float CurrentValue(ItemStack stack, WeaponPoseKind kind, int axis)
	{
		if (kind == WeaponPoseKind.Tong)
		{
			return axis switch
			{
				0 => Cfg.TongX, 
				1 => Cfg.TongY, 
				2 => Cfg.TongZ, 
				3 => Cfg.TongRotX, 
				4 => Cfg.TongRotY, 
				_ => Cfg.TongRotZ, 
			};
		}
		if (axis >= 3)
		{
			if (kind == WeaponPoseKind.Hand)
			{
				return axis switch
				{
					4 => A(stack, "handRotY", Cfg.HandRotY), 
					3 => A(stack, "handRotX", Cfg.HandRotX), 
					_ => A(stack, "handRotZ", Cfg.HandRotZ), 
				};
			}
			return axis switch
			{
				4 => A(stack, "groundRotY", Cfg.GroundRotY), 
				3 => A(stack, "groundRotX", Cfg.GroundRotX), 
				_ => A(stack, "groundRotZ", Cfg.GroundRotZ), 
			};
		}
		return kind switch
		{
			WeaponPoseKind.Hand => axis switch
			{
				1 => A(stack, "handY", Cfg.HandY), 
				0 => A(stack, "handX", Cfg.HandX), 
				_ => A(stack, "handZ", Cfg.HandZ), 
			}, 
			WeaponPoseKind.Rack => axis switch
			{
				1 => A(stack, "rackY", Cfg.RackY), 
				0 => A(stack, "rackX", Cfg.RackX), 
				_ => A(stack, "rackZ", Cfg.RackZ), 
			}, 
			WeaponPoseKind.Shelf => axis switch
			{
				1 => A(stack, "shelfY", Cfg.ShelfY), 
				0 => A(stack, "shelfX", Cfg.ShelfX), 
				_ => A(stack, "shelfZ", Cfg.ShelfZ), 
			}, 
			_ => axis switch
			{
				1 => A(stack, "groundY", Cfg.GroundY), 
				0 => A(stack, "groundX", Cfg.GroundX), 
				_ => A(stack, "groundZ", Cfg.GroundZ), 
			}, 
		};
	}

	/// <summary>把某个轴的数值写进这一把武器自己的属性里（只影响这一个物品堆叠）。</summary>
	public static void SetValue(ItemStack stack, WeaponPoseKind kind, int axis, float value)
	{
		if (kind == WeaponPoseKind.Tong)
		{
			switch (axis)
			{
			case 0:
				Cfg.TongX = value;
				break;
			case 1:
				Cfg.TongY = value;
				break;
			case 2:
				Cfg.TongZ = value;
				break;
			case 3:
				Cfg.TongRotX = value;
				break;
			case 4:
				Cfg.TongRotY = value;
				break;
			default:
				Cfg.TongRotZ = value;
				break;
			}
			Cfg.TongCustom = true;
		}
		else
		{
			if (((stack != null) ? stack.Attributes : null) == null)
			{
				return;
			}
			if (axis >= 3)
			{
				if (kind == WeaponPoseKind.Hand)
				{
					stack.Attributes.SetFloat(axis switch
					{
						4 => "handRotY", 
						3 => "handRotX", 
						_ => "handRotZ", 
					}, value);
				}
				else
				{
					stack.Attributes.SetFloat(axis switch
					{
						4 => "groundRotY", 
						3 => "groundRotX", 
						_ => "groundRotZ", 
					}, value);
				}
				return;
			}
			switch (kind)
			{
			case WeaponPoseKind.Hand:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "handY", 
					0 => "handX", 
					_ => "handZ", 
				}, value);
				break;
			case WeaponPoseKind.Rack:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "rackY", 
					0 => "rackX", 
					_ => "rackZ", 
				}, value);
				break;
			case WeaponPoseKind.Shelf:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "shelfY", 
					0 => "shelfX", 
					_ => "shelfZ", 
				}, value);
				break;
			default:
				stack.Attributes.SetFloat(axis switch
				{
					1 => "groundY", 
					0 => "groundX", 
					_ => "groundZ", 
				}, value);
				break;
			}
		}
	}

	/// <summary>
	/// 钳子夹持的变换：原版渲染器在渲染被钳子夹着的东西时，会直接用
	/// 物品模板属性里的 onTongTransform 覆盖 renderinfo.Transform（我们改 renderinfo 没用），
	/// 所以只能把调好的数值写回模板属性。
	/// </summary>
	public static void EnsureTongTransform(ItemStack stack)
	{
		if (Cfg.TongCustom)
		{
			CollectibleObject val = ((stack != null) ? stack.Collectible : null);
			string text = ((object)val?.Code)?.ToString();
			if (text != null && tongApplied.Add(text))
			{
				ApplyTongTo(val);
			}
		}
	}

	/// <summary>调过钳子姿态后，把所有锻造物品模板都刷一遍（清掉"已写"标记）。</summary>
	public static void ApplyTongToAll(ICoreClientAPI capi)
	{
		tongApplied.Clear();
		object obj;
		if (capi == null)
		{
			obj = null;
		}
		else
		{
			IClientWorldAccessor world = capi.World;
			obj = ((world != null) ? ((IWorldAccessor)world).Items : null);
		}
		if (obj == null)
		{
			return;
		}
		foreach (Item item in ((IWorldAccessor)capi.World).Items)
		{
			object obj2;
			if (item == null)
			{
				obj2 = null;
			}
			else
			{
				AssetLocation code = ((RegistryObject)item).Code;
				obj2 = ((code != null) ? code.Path : null);
			}
			string text = (string)obj2;
			if (text != null && !(((RegistryObject)item).Code.Domain != "freeforge") && (item is ItemForgedWeapon || text.StartsWith("rawweapon") || text.StartsWith("workitem-billet")))
			{
				ApplyTongTo((CollectibleObject)(object)item);
				tongApplied.Add(((object)((RegistryObject)item).Code).ToString());
			}
		}
	}

	private static void ApplyTongTo(CollectibleObject obj)
	{
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			JsonObject attributes = obj.Attributes;
			obj2 = ((attributes != null) ? attributes.Token : null);
		}
		JObject val = (JObject)((obj2 is JObject) ? obj2 : null);
		if (val != null)
		{
			JToken val2 = (val["onTongTransform"] = JToken.Parse("{\"translation\":{\"x\":" + F(Cfg.TongX) + ",\"y\":" + F(Cfg.TongY) + ",\"z\":" + F(Cfg.TongZ) + "},\"rotation\":{\"x\":" + F(Cfg.TongRotX) + ",\"y\":" + F(Cfg.TongRotY) + ",\"z\":" + F(Cfg.TongRotZ) + "},\"origin\":{\"x\":0.5,\"y\":0.5,\"z\":0.5},\"scale\":1}"));
			val["onMetalTongTransform"] = val2.DeepClone();
		}
	}

	private static float A(ItemStack stack, string key, float fallback)
	{
		if (((stack != null) ? stack.Attributes : null) != null)
		{
			return stack.Attributes.GetFloat(key, fallback);
		}
		return fallback;
	}

	/// <summary>
	/// 物品模板上的四个摆放变换键全部改写成单位变换：具体姿态改成在网格里烘进去，
	/// 这样每把武器各管各的，模板层面不再有任何共享数值，原版物品更不会被牵动。
	/// </summary>
	public static void Apply(ICoreClientAPI capi)
	{
		if (defaultsWritten)
		{
			return;
		}
		defaultsWritten = true;
		string text = "{\"translation\":{\"x\":0,\"y\":0,\"z\":0},\"rotation\":{\"x\":0,\"y\":0,\"z\":0},\"origin\":{\"x\":0.5,\"y\":0.5,\"z\":0.5},\"scaleXYZ\":{\"x\":1,\"y\":1,\"z\":1}}";
		int num = 0;
		foreach (Item item in ((IWorldAccessor)capi.World).Items)
		{
			if (item?.Code != null && item is ItemForgedWeapon)
			{
				JsonObject attributes = ((CollectibleObject)item).Attributes;
				JToken obj = ((attributes != null) ? attributes.Token : null);
				JObject val = (JObject)(object)((obj is JObject) ? obj : null);
				if (val != null)
				{
					val["toolrackTransform"] = JToken.Parse(text);
					val["onshelfTransform"] = JToken.Parse(text);
					val["groundStorageTransform"] = JToken.Parse(text);
					val["onDisplayTransform"] = JToken.Parse(text);
					num++;
				}
			}
		}
		if (num > 0)
		{
			((ICoreAPI)capi).Logger.Notification("[freeforge] 摆放变换已改为单位变换，姿态由每把武器自身决定（{0} 个物品）", new object[1] { num });
		}
		else
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 没找到成品武器物品");
		}
		((ICoreAPI)capi).Logger.Notification("[freeforge] 诊断·apply：姿态默认值已应用完毕");
	}

	public static void OnMessage(ICoreClientAPI capi, WeaponPoseMessage msg)
	{
		//IL_0055: Unknown result type (might be due to invalid IL or missing references)
		//IL_005f: Expected Obj, but got Unknown
		switch (msg.Target)
		{
		case 3:
			PrintValues(capi);
			break;
		case 5:
			WeaponPoseClient.OpenForLooking(capi);
			break;
		case 6:
			RefreshAt(capi, new BlockPos((int)msg.X, (int)msg.Y, (int)msg.Z));
			break;
		case 7:
			if (msg.X == 1f)
			{
				Cfg.Debug = true;
			}
			else if (msg.X == 2f)
			{
				Cfg.Debug = false;
			}
			else
			{
				Cfg.Debug = !Cfg.Debug;
			}
			Save(capi);
			capi.ShowChatMessage("[freeforge] " + Loc.L("dbg-debug", Loc.L(Cfg.Debug ? "state-on" : "state-off")));
			if (Cfg.Debug)
			{
				PrintValues(capi);
			}
			break;
		case 8:
			Cfg.GuiX = msg.X;
			Cfg.GuiY = msg.Y;
			Cfg.GuiZ = msg.Z;
			Cfg.GuiScale = msg.A;
			Save(capi);
			capi.ShowChatMessage("[freeforge] " + Loc.L("msg-icon-values", F(Cfg.GuiX), F(Cfg.GuiY), F(Cfg.GuiZ), F(Cfg.GuiScale)));
			break;
		case 9:
			capi.ShowChatMessage("[freeforge] " + Loc.L("msg-icon-values", F(Cfg.GuiX), F(Cfg.GuiY), F(Cfg.GuiZ), F(Cfg.GuiScale)));
			break;
		case 10:
		{
			IClientPlayer player = capi.World.Player;
			object obj;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
			ItemStack val = (ItemStack)obj;
			if (val == null || !WeaponMeshBuilder.IsForgeItem(val))
			{
				capi.ShowChatMessage("[freeforge] " + Loc.L("err-hold-geom"));
				break;
			}
			Cfg.HandX = val.Attributes.GetFloat("handX", Cfg.HandX);
			Cfg.HandY = val.Attributes.GetFloat("handY", Cfg.HandY);
			Cfg.HandZ = val.Attributes.GetFloat("handZ", Cfg.HandZ);
			Cfg.HandRotX = val.Attributes.GetFloat("handRotX", Cfg.HandRotX);
			Cfg.HandRotY = val.Attributes.GetFloat("handRotY", Cfg.HandRotY);
			Cfg.HandRotZ = val.Attributes.GetFloat("handRotZ", Cfg.HandRotZ);
			Save(capi);
			capi.ShowChatMessage("[freeforge] " + Loc.L("msg-posedef", F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ), F(Cfg.HandRotX), F(Cfg.HandRotY), F(Cfg.HandRotZ)));
			break;
		}
		case 4:
			break;
		}
	}

	/// <summary>把这一套姿态的当前数值打印出来（优先看正对着的那把，其次手上那把）。</summary>
	public static void PrintValues(ICoreClientAPI capi)
	{
		string text = Loc.L("dbg-default", F(Cfg.HandX), F(Cfg.HandY), F(Cfg.HandZ), F(Cfg.RackX), F(Cfg.RackY), F(Cfg.RackZ), F(Cfg.RackScale), F(Cfg.GroundX), F(Cfg.GroundY), F(Cfg.GroundZ), F(Cfg.GroundOriginX), F(Cfg.ShelfX), F(Cfg.ShelfY), F(Cfg.ShelfZ));
		capi.ShowChatMessage("[freeforge] " + text);
		((ICoreAPI)capi).Logger.Notification("[freeforge] 姿态默认 hand={0},{1},{2} rack={3},{4},{5},{6} ground={7},{8},{9},{10} shelf={11},{12},{13}", new object[14]
		{
			F(Cfg.HandX),
			F(Cfg.HandY),
			F(Cfg.HandZ),
			F(Cfg.RackX),
			F(Cfg.RackY),
			F(Cfg.RackZ),
			F(Cfg.RackScale),
			F(Cfg.GroundX),
			F(Cfg.GroundY),
			F(Cfg.GroundZ),
			F(Cfg.GroundOriginX),
			F(Cfg.ShelfX),
			F(Cfg.ShelfY),
			F(Cfg.ShelfZ)
		});
		((ICoreAPI)capi).Logger.Notification("[freeforge] 长武器默认(>{0}) rack={1},{2},{3},{4} ground={5},{6},{7},{8} rot={9},{10},{11}", new object[12]
		{
			Cfg.LongLengthThreshold,
			F(Cfg.RackLongX),
			F(Cfg.RackLongY),
			F(Cfg.RackLongZ),
			F(Cfg.RackLongScale),
			F(Cfg.GroundLongX),
			F(Cfg.GroundLongY),
			F(Cfg.GroundLongZ),
			F(Cfg.GroundLongOriginX),
			F(Cfg.GroundLongRotX),
			F(Cfg.GroundLongRotY),
			F(Cfg.GroundLongRotZ)
		});
		object obj = LookedAtWeapon(capi);
		if (obj == null)
		{
			IClientPlayer player = capi.World.Player;
			if (player == null)
			{
				obj = null;
			}
			else
			{
				IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
				if (inventoryManager == null)
				{
					obj = null;
				}
				else
				{
					ItemSlot activeHotbarSlot = inventoryManager.ActiveHotbarSlot;
					obj = ((activeHotbarSlot != null) ? activeHotbarSlot.Itemstack : null);
				}
			}
		}
		ItemStack val = (ItemStack)obj;
		if (val != null && WeaponMeshBuilder.IsForgeItem(val))
		{
			string text2 = Loc.L("dbg-this", F(val.Attributes.GetFloat("handX", Cfg.HandX)), F(val.Attributes.GetFloat("handY", Cfg.HandY)), F(val.Attributes.GetFloat("handZ", Cfg.HandZ)), F(val.Attributes.GetFloat("rackX", Cfg.RackX)), F(val.Attributes.GetFloat("rackY", Cfg.RackY)), F(val.Attributes.GetFloat("rackZ", Cfg.RackZ)), F(val.Attributes.GetFloat("rackScale", Cfg.RackScale)), F(val.Attributes.GetFloat("groundX", Cfg.GroundX)), F(val.Attributes.GetFloat("groundY", Cfg.GroundY)), F(val.Attributes.GetFloat("groundZ", Cfg.GroundZ)), F(val.Attributes.GetFloat("groundOx", Cfg.GroundOriginX)), F(val.Attributes.GetFloat("shelfX", Cfg.ShelfX)), F(val.Attributes.GetFloat("shelfY", Cfg.ShelfY)), F(val.Attributes.GetFloat("shelfZ", Cfg.ShelfZ)));
			capi.ShowChatMessage("[freeforge] " + text2);
			((ICoreAPI)capi).Logger.Notification("[freeforge] 姿态这把 hand={0},{1},{2} rack={3},{4},{5},{6} ground={7},{8},{9},{10} rot={11},{12},{13} shelf={14},{15},{16} pivot={17},{18},{19}", new object[20]
			{
				F(val.Attributes.GetFloat("handX", Cfg.HandX)),
				F(val.Attributes.GetFloat("handY", Cfg.HandY)),
				F(val.Attributes.GetFloat("handZ", Cfg.HandZ)),
				F(val.Attributes.GetFloat("rackX", Cfg.RackX)),
				F(val.Attributes.GetFloat("rackY", Cfg.RackY)),
				F(val.Attributes.GetFloat("rackZ", Cfg.RackZ)),
				F(val.Attributes.GetFloat("rackScale", Cfg.RackScale)),
				F(val.Attributes.GetFloat("groundX", Cfg.GroundX)),
				F(val.Attributes.GetFloat("groundY", Cfg.GroundY)),
				F(val.Attributes.GetFloat("groundZ", Cfg.GroundZ)),
				F(val.Attributes.GetFloat("groundOx", Cfg.GroundOriginX)),
				F(val.Attributes.GetFloat("groundRotX", Cfg.GroundRotX)),
				F(val.Attributes.GetFloat("groundRotY", Cfg.GroundRotY)),
				F(val.Attributes.GetFloat("groundRotZ", Cfg.GroundRotZ)),
				F(val.Attributes.GetFloat("shelfX", Cfg.ShelfX)),
				F(val.Attributes.GetFloat("shelfY", Cfg.ShelfY)),
				F(val.Attributes.GetFloat("shelfZ", Cfg.ShelfZ)),
				F(val.Attributes.GetFloat("pivotX", 0f)),
				F(val.Attributes.GetFloat("pivotY", 0f)),
				F(val.Attributes.GetFloat("pivotZ", 0f))
			});
		}
		else
		{
			((ICoreAPI)capi).Logger.Notification("[freeforge] 姿态这把：准星没对着武器，手上也没有");
		}
	}

	public static ItemStack LookedAtWeapon(ICoreClientAPI capi)
	{
		IClientPlayer player = capi.World.Player;
		BlockSelection val = ((player != null) ? ((IPlayer)player).CurrentBlockSelection : null);
		if (val == null)
		{
			return null;
		}
		BlockEntity blockEntity = ((IWorldAccessor)capi.World).BlockAccessor.GetBlockEntity(val.Position);
		BlockEntityDisplay val2 = (BlockEntityDisplay)(object)((blockEntity is BlockEntityDisplay) ? blockEntity : null);
		if (val2 != null)
		{
			foreach (ItemSlot item in ((BlockEntityContainer)val2).Inventory)
			{
				object obj;
				if (item == null)
				{
					obj = null;
				}
				else
				{
					ItemStack itemstack = item.Itemstack;
					obj = ((itemstack != null) ? itemstack.Collectible : null);
				}
				if (obj is ItemForgedWeapon)
				{
					return item.Itemstack;
				}
			}
		}
		else if (blockEntity is BlockEntityToolrack)
		{
			object? obj2 = ((object)blockEntity).GetType().GetField("inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(blockEntity);
			IInventory val3 = (IInventory)((obj2 is IInventory) ? obj2 : null);
			if (val3 != null)
			{
				foreach (ItemSlot item2 in (IEnumerable<ItemSlot>)val3)
				{
					object obj3;
					if (item2 == null)
					{
						obj3 = null;
					}
					else
					{
						ItemStack itemstack2 = item2.Itemstack;
						obj3 = ((itemstack2 != null) ? itemstack2.Collectible : null);
					}
					if (obj3 is ItemForgedWeapon)
					{
						return item2.Itemstack;
					}
				}
			}
		}
		return null;
	}

	/// <summary>调完立刻让眼前这个方块重新生成网格，不然看到的是缓存的老姿态。</summary>
	public static void RefreshAt(ICoreClientAPI capi, BlockPos pos)
	{
		if (!(pos == (BlockPos)null))
		{
			BlockEntity blockEntity = ((IWorldAccessor)capi.World).BlockAccessor.GetBlockEntity(pos);
			BlockEntityDisplay val = (BlockEntityDisplay)(object)((blockEntity is BlockEntityDisplay) ? blockEntity : null);
			if (val != null)
			{
				val.MarkMeshesDirty();
			}
			else if (blockEntity is BlockEntityToolrack)
			{
				((object)blockEntity).GetType().GetField("meshesDirty", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(blockEntity, true);
				((IWorldAccessor)capi.World).BlockAccessor.MarkBlockDirty(pos, (IPlayer)null);
			}
		}
	}

	private static string F(float v)
	{
		return v.ToString("0.###", CultureInfo.InvariantCulture);
	}
}
