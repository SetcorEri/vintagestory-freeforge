using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace Freeforge;

public class CoreModSystem : ModSystem
{
	[Serializable]
	[CompilerGenerated]
	private sealed class _003C_003Ec
	{
		public static readonly _003C_003Ec _003C_003E9 = new _003C_003Ec();

		public static OnCommandDelegate _003C_003E9__5_0;

		internal TextCommandResult _003CStartServerSide_003Eb__5_0(TextCommandCallingArgs args)
		{
			IPlayer player = args.Caller.Player;
			IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
			if (val != null)
			{
				ForgeDemo.SendOpenRefineUi(val);
			}
			return TextCommandResult.Success("", (object)null);
		}
	}

	public static readonly List<string> LoadedFeatures = new List<string>();

	private static readonly string[] PoseAttrs = new string[17]
	{
		"handX", "handY", "handZ", "handRotX", "handRotY", "handRotZ", "rackX", "rackY", "rackZ", "rackScale",
		"shelfX", "shelfY", "shelfZ", "groundX", "groundY", "groundZ", "groundOx"
	};

	public override void Start(ICoreAPI api)
	{
		((ICoreAPICommon)api).RegisterItemClass("ItemForgedWeapon", typeof(ItemForgedWeapon));
		LocalizeModInfo(api);
		ICoreClientAPI val = (ICoreClientAPI)(object)((api is ICoreClientAPI) ? api : null);
		if (val != null)
		{
			AnvilFarPick.Api = val;
		}
	}

	public override void AssetsLoaded(ICoreAPI api)
	{
		WeaponBalance.Load(api);
	}

	private static void LocalizeModInfo(ICoreAPI api)
	{
		try
		{
			Mod mod = api.ModLoader.GetMod("freeforge");
			ModInfo val = ((mod != null) ? mod.Info : null);
			if (val != null)
			{
				bool flag = (Lang.CurrentLocale ?? "").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
				val.Name = (flag ? "自由锻造" : "Free Forge");
				val.Description = (flag ? "在武器砧上自由锻打，胚料形状就是你敲出来的形状；打磨开刃、组装手柄、命名、淬火成刀。成品保留体素外形，可挂工具架、摆地面、上书架。" : "Free-form forging on the weapon anvil: the billet keeps the exact shape you hammered. Then sharpen, add a handle, name it and quench it into a weapon that stays voxel-shaped and can hang on a tool rack, lie on the ground or sit on a shelf.");
			}
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[freeforge] 本地化 mod 名称失败: " + ex.Message);
		}
	}

	public override void StartClientSide(ICoreClientAPI api)
	{
		//IL_0048: Unknown result type (might be due to invalid IL or missing references)
		//IL_0052: Expected Obj, but got Unknown
		AnvilFarPick.Api = api;
		((ICoreAPI)api).ChatCommands.Create("freeforgeobj").WithDescription("把手上这件导出成 .obj").RequiresPrivilege(Privilege.chat)
			.HandleWith((OnCommandDelegate)((TextCommandCallingArgs a) =>
			{
				IClientPlayer player = api.World.Player;
				object obj;
				if (player == null)
				{
					obj = null;
				}
				else
				{
					IPlayerInventoryManager inventoryManager = ((IPlayer)player).InventoryManager;
					obj = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
				}
				ItemSlot val = (ItemSlot)obj;
				string text;
				try
				{
					text = ObjExport.Export(api, (val != null) ? val.Itemstack : null);
				}
				catch (Exception ex)
				{
					text = "导出失败：" + ex.Message;
				}
				return TextCommandResult.Success(text, (object)null);
			}));
	}

	public override void StartServerSide(ICoreServerAPI api)
	{
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Expected Obj, but got Unknown
		//IL_015e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0168: Expected Obj, but got Unknown
		//IL_021c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0226: Expected Obj, but got Unknown
		//IL_02da: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e4: Expected Obj, but got Unknown
		//IL_0327: Unknown result type (might be due to invalid IL or missing references)
		//IL_0331: Expected Obj, but got Unknown
		//IL_0374: Unknown result type (might be due to invalid IL or missing references)
		//IL_037e: Expected Obj, but got Unknown
		//IL_0454: Unknown result type (might be due to invalid IL or missing references)
		//IL_045e: Expected Obj, but got Unknown
		//IL_0534: Unknown result type (might be due to invalid IL or missing references)
		//IL_053e: Expected Obj, but got Unknown
		//IL_05f2: Unknown result type (might be due to invalid IL or missing references)
		//IL_05fc: Expected Obj, but got Unknown
		//IL_066c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0676: Expected Obj, but got Unknown
		//IL_06b9: Unknown result type (might be due to invalid IL or missing references)
		//IL_06c3: Expected Obj, but got Unknown
		//IL_07ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_07b7: Expected Obj, but got Unknown
		//IL_07fa: Unknown result type (might be due to invalid IL or missing references)
		//IL_0804: Expected Obj, but got Unknown
		//IL_0847: Unknown result type (might be due to invalid IL or missing references)
		//IL_0851: Expected Obj, but got Unknown
		//IL_0894: Unknown result type (might be due to invalid IL or missing references)
		//IL_089e: Expected Obj, but got Unknown
		//IL_08c3: Unknown result type (might be due to invalid IL or missing references)
		//IL_08cd: Expected Obj, but got Unknown
		//IL_0933: Unknown result type (might be due to invalid IL or missing references)
		//IL_093d: Expected Obj, but got Unknown
		//IL_09a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_09ac: Expected Obj, but got Unknown
		//IL_09ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_09f9: Expected Obj, but got Unknown
		//IL_0a5f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0a69: Expected Obj, but got Unknown
		//IL_0ad9: Unknown result type (might be due to invalid IL or missing references)
		//IL_0ae3: Expected Obj, but got Unknown
		//IL_0aef: Unknown result type (might be due to invalid IL or missing references)
		//IL_0af9: Expected Obj, but got Unknown
		//IL_0067: Unknown result type (might be due to invalid IL or missing references)
		//IL_006c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0072: Expected Obj, but got Unknown
		AnvilFreeforge.Init((ICoreAPI)(object)api);
		LoadedFeatures.Add("feature-forging");
		ForgeDemo.InitServer(api);
		LoadedFeatures.Add("feature-demo");
		IChatCommand val = ((ICoreAPI)api).ChatCommands.Create("refineui").WithDescription("打开精修面板（手持胚料时）").RequiresPrivilege(Privilege.chat)
			.RequiresPlayer();
		OnCommandDelegate val2 = _003C_003Ec._003C_003E9__5_0;
		if (val2 == null)
		{
			OnCommandDelegate val3 = (TextCommandCallingArgs args) =>
			{
				IPlayer player = args.Caller.Player;
				IServerPlayer val4 = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
				if (val4 != null)
				{
					ForgeDemo.SendOpenRefineUi(val4);
				}
				return TextCommandResult.Success("", (object)null);
			};
			_003C_003Ec._003C_003E9__5_0 = val3;
			val2 = val3;
		}
		val.HandleWith(val2);
		((ICoreAPI)api).ChatCommands.Create("freeforge").WithDescription(Loc.L("cmd-desc")).WithAdditionalInformation(Loc.L("cmd-desc-info"))
			.RequiresPrivilege(Privilege.chat)
			.BeginSubCommand("flip")
			.WithDescription(Loc.L("cmd-flip-desc"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnFlip)
			.EndSubCommand()
			.BeginSubCommand("size")
			.WithDescription(Loc.L("cmd-size-desc"))
			.WithAdditionalInformation(Loc.L("cmd-size-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-factor")) })
			.HandleWith((OnCommandDelegate)OnSize)
			.EndSubCommand()
			.BeginSubCommand("hand")
			.WithDescription(Loc.L("cmd-hand-desc"))
			.WithAdditionalInformation(Loc.L("cmd-hand-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[3]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z"))
			})
			.HandleWith((OnCommandDelegate)OnHand)
			.EndSubCommand()
			.BeginSubCommand("handrot")
			.WithDescription(Loc.L("cmd-handrot-desc"))
			.WithAdditionalInformation(Loc.L("cmd-handrot-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[3]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z"))
			})
			.HandleWith((OnCommandDelegate)OnHandRot)
			.EndSubCommand()
			.BeginSubCommand("handflip")
			.WithDescription(Loc.L("cmd-handflip-desc"))
			.WithAdditionalInformation(Loc.L("cmd-handflip-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnHandFlip)
			.EndSubCommand()
			.BeginSubCommand("posedef")
			.WithDescription(Loc.L("cmd-posedef-desc"))
			.WithAdditionalInformation(Loc.L("cmd-posedef-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnPoseDef)
			.EndSubCommand()
			.BeginSubCommand("rack")
			.WithDescription(Loc.L("cmd-rack-desc"))
			.WithAdditionalInformation(Loc.L("cmd-rack-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[4]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-scale"))
			})
			.HandleWith((OnCommandDelegate)OnRack)
			.EndSubCommand()
			.BeginSubCommand("ground")
			.WithDescription(Loc.L("cmd-ground-desc"))
			.WithAdditionalInformation(Loc.L("cmd-ground-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[4]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-pivotx"))
			})
			.HandleWith((OnCommandDelegate)OnGround)
			.EndSubCommand()
			.BeginSubCommand("shelf")
			.WithDescription(Loc.L("cmd-shelf-desc"))
			.WithAdditionalInformation(Loc.L("cmd-shelf-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[3]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-x")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-y")),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.Float(Loc.L("arg-z"))
			})
			.HandleWith((OnCommandDelegate)OnShelf)
			.EndSubCommand()
			.BeginSubCommand("debug")
			.WithDescription(Loc.L("cmd-debug-desc"))
			.WithAdditionalInformation(Loc.L("cmd-debug-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord(Loc.L("arg-toggle")) })
			.HandleWith((OnCommandDelegate)OnDebug)
			.EndSubCommand()
			.BeginSubCommand("ui")
			.WithDescription(Loc.L("cmd-ui-desc"))
			.WithAdditionalInformation(Loc.L("cmd-ui-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnUi)
			.EndSubCommand()
			.BeginSubCommand("gui")
			.WithDescription(Loc.L("cmd-gui-desc"))
			.WithAdditionalInformation(Loc.L("cmd-gui-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[4]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-x"), 0f),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-y"), 0f),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-z"), 0f),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat(Loc.L("arg-scale"), 0f)
			})
			.HandleWith((OnCommandDelegate)OnGui)
			.EndSubCommand()
			.BeginSubCommand("reset")
			.WithDescription(Loc.L("cmd-reset-desc"))
			.WithAdditionalInformation(Loc.L("cmd-reset-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnReset)
			.EndSubCommand()
			.BeginSubCommand("stats")
			.WithDescription(Loc.L("cmd-stats-desc"))
			.WithAdditionalInformation(Loc.L("cmd-stats-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnStats)
			.EndSubCommand()
			.BeginSubCommand("recalc")
			.WithDescription(Loc.L("cmd-recalc-desc"))
			.WithAdditionalInformation(Loc.L("cmd-recalc-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnRecalc)
			.EndSubCommand()
			.BeginSubCommand("mask")
			.WithDescription("导出手上这件料的体素轮廓与精修掩码到文本，方便核对形状")
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnMask)
			.EndSubCommand()
			.BeginSubCommand("geom")
			.WithDescription(Loc.L("cmd-geom-desc"))
			.WithAdditionalInformation(Loc.L("cmd-geom-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord("mode") })
			.HandleWith((OnCommandDelegate)OnGeom)
			.EndSubCommand()
			.BeginSubCommand("edge")
			.WithDescription("刃口参数：不带参数看全部，edge <键> <值> 就地调")
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[2]
			{
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord("key"),
				(ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalFloat("value", 0f)
			})
			.HandleWith((OnCommandDelegate)OnEdge)
			.EndSubCommand()
			.BeginSubCommand("pose")
			.WithDescription(Loc.L("cmd-pose-desc"))
			.WithAdditionalInformation(Loc.L("cmd-pose-info"))
			.RequiresPlayer()
			.HandleWith((OnCommandDelegate)OnPose)
			.EndSubCommand()
			.BeginSubCommand("refine")
			.WithDescription(Loc.L("cmd-refine-desc"))
			.WithAdditionalInformation(Loc.L("cmd-refine-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord("points") })
			.HandleWith((OnCommandDelegate)OnRefine)
			.EndSubCommand()
			.BeginSubCommand("anim")
			.WithDescription(Loc.L("cmd-anim-desc"))
			.WithAdditionalInformation(Loc.L("cmd-anim-info"))
			.RequiresPlayer()
			.WithArgs(new ICommandArgumentParser[1] { (ICommandArgumentParser)((ICoreAPI)api).ChatCommands.Parsers.OptionalWord(Loc.L("arg-animset")) })
			.HandleWith((OnCommandDelegate)OnAnim)
			.EndSubCommand()
			.HandleWith((OnCommandDelegate)OnStatus);
	}

	private static ItemSlot HeldWeapon(TextCommandCallingArgs args, out TextCommandResult error)
	{
		error = null;
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !(val.Itemstack.Collectible is ItemForgedWeapon))
		{
			error = TextCommandResult.Error(Loc.L("err-hold-weapon"), "");
			return null;
		}
		return val;
	}

	private static ItemSlot HeldForgeItem(TextCommandCallingArgs args, out TextCommandResult error)
	{
		error = null;
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !WeaponMeshBuilder.IsForgeItem(val.Itemstack))
		{
			error = TextCommandResult.Error(Loc.L("err-hold-geom"), "");
			return null;
		}
		return val;
	}

	private TextCommandResult SetHeldPose(TextCommandCallingArgs args, WeaponPoseKind kind)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, kind, 0, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, kind, 1, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, kind, 2, (float)args[2]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-pose-set", args[0], args[1], args[2]), (object)null);
	}

	private TextCommandResult OnHand(TextCommandCallingArgs args)
	{
		return SetHeldPose(args, WeaponPoseKind.Hand);
	}

	private TextCommandResult OnHandRot(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Hand, 3, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Hand, 4, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Hand, 5, (float)args[2]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-handrot-set", args[0], args[1], args[2]), (object)null);
	}

	private TextCommandResult OnPoseDef(TextCommandCallingArgs args)
	{
		HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 10
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success("", (object)null);
	}

	private TextCommandResult OnHandFlip(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		int num = ((!WeaponGeometry.EffectiveMirror(val.Itemstack)) ? 1 : 0);
		val.Itemstack.Attributes.SetInt("ffMirrorZ", num);
		WeaponMeshBuilder.BumpGeometryRevision(val.Itemstack, val);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-handflip", num), (object)null);
	}

	private TextCommandResult OnShelf(TextCommandCallingArgs args)
	{
		return SetHeldPose(args, WeaponPoseKind.Shelf);
	}

	private TextCommandResult OnPose(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 3
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success("", (object)null);
	}

	private TextCommandResult OnUi(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 5
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success(Loc.L("msg-ui-opened"), (object)null);
	}

	private TextCommandResult OnGui(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		object obj = args[0];
		object obj2 = args[1];
		object obj3 = args[2];
		object obj4 = args[3];
		if (obj == null)
		{
			ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
			{
				Target = 9
			}, new IServerPlayer[1] { val });
			return TextCommandResult.Success(Loc.L("msg-icon-printed"), (object)null);
		}
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 8,
			X = ((obj is float num) ? num : 0f),
			Y = ((obj2 is float num2) ? num2 : 0f),
			Z = ((obj3 is float num3) ? num3 : 0f),
			A = ((obj4 is float num4) ? num4 : 1f)
		}, new IServerPlayer[1] { val });
		return TextCommandResult.Success(Loc.L("msg-icon-updated"), (object)null);
	}

	private TextCommandResult OnReset(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		string[] poseAttrs = PoseAttrs;
		foreach (string text in poseAttrs)
		{
			val.Itemstack.Attributes.RemoveAttribute(text);
		}
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-reset"), (object)null);
	}

	private TextCommandResult OnDebug(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		float num;
		switch ((args[0] is string text) ? text.Trim().ToLowerInvariant() : "")
		{
		default:
			num = 0f;
			break;
		case "off":
		case "关":
		case "0":
			num = 2f;
			break;
		case "on":
		case "开":
		case "1":
			num = 1f;
			break;
		}
		float num2 = num;
		ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<WeaponPoseMessage>(new WeaponPoseMessage
		{
			Target = 7,
			X = num2
		}, new IServerPlayer[1] { val });
		string key;
		if (num2 == 1f)
		{
			key = "msg-debug-on";
		}
		else
		{
			key = ((num2 == 2f) ? "msg-debug-off" : "msg-debug-toggle");
		}
		return TextCommandResult.Success(Loc.L(key), (object)null);
	}

	private TextCommandResult OnRack(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Rack, 0, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Rack, 1, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Rack, 2, (float)args[2]);
		val.Itemstack.Attributes.SetFloat("rackScale", (float)args[3]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-rack-set", args[0], args[1], args[2], args[3]), (object)null);
	}

	private TextCommandResult OnGround(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Ground, 0, (float)args[0]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Ground, 1, (float)args[1]);
		WeaponPose.SetValue(val.Itemstack, WeaponPoseKind.Ground, 2, (float)args[2]);
		val.Itemstack.Attributes.SetFloat("groundOx", (float)args[3]);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-ground-set", args[0], args[1], args[2], args[3]), (object)null);
	}

	private TextCommandResult OnSize(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !(val.Itemstack.Collectible is ItemForgedWeapon))
		{
			return TextCommandResult.Error(Loc.L("err-hold-weapon"), "");
		}
		float num = (float)args[0];
		if (num < 0.3f || num > 3f)
		{
			return TextCommandResult.Error(Loc.L("err-size-range"), "");
		}
		val.Itemstack.Attributes.SetFloat("forgeSize", num);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-size-set", num.ToString("0.###", CultureInfo.InvariantCulture)), (object)null);
	}

	private TextCommandResult OnFlip(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IPlayer obj = ((player is IServerPlayer) ? player : null);
		object obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			IPlayerInventoryManager inventoryManager = obj.InventoryManager;
			obj2 = ((inventoryManager != null) ? inventoryManager.ActiveHotbarSlot : null);
		}
		ItemSlot val = (ItemSlot)obj2;
		object obj3;
		if (val == null)
		{
			obj3 = null;
		}
		else
		{
			ItemStack itemstack = val.Itemstack;
			obj3 = ((itemstack != null) ? itemstack.Collectible : null);
		}
		if (obj3 == null || !(val.Itemstack.Collectible is ItemForgedWeapon))
		{
			return TextCommandResult.Error(Loc.L("err-hold-weapon"), "");
		}
		int num = val.Itemstack.Attributes.GetInt("forgeFlip", 0);
		val.Itemstack.Attributes.SetInt("forgeFlip", (num == 0) ? 1 : 0);
		val.MarkDirty();
		return TextCommandResult.Success(Loc.L("msg-flip"), (object)null);
	}

	private TextCommandResult OnRecalc(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		ItemForgedWeapon.RecomputeStats(val.Itemstack);
		val.MarkDirty();
		return TextCommandResult.Success(ItemForgedWeapon.Describe(val.Itemstack), (object)null);
	}

	private TextCommandResult OnStats(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		return TextCommandResult.Success(ItemForgedWeapon.Describe(val.Itemstack), (object)null);
	}

	private TextCommandResult OnMask(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		ItemStack itemstack = val.Itemstack;
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(itemstack);
		if (array == null)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, itemstack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(itemstack));
		if (!p.Valid)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		StringBuilder stringBuilder = new StringBuilder();
		InlineArray8<object> buffer = default;
		buffer[0] = p.Len;
		buffer[1] = p.Wid;
		buffer[2] = p.Thk;
		buffer[3] = p.MinY;
		buffer[4] = p.MaxY;
		buffer[5] = p.Size;
		buffer[6] = ForgeDemo.GetStage(itemstack);
		buffer[7] = WeaponMeshBuilder.ModeOf(itemstack);
		stringBuilder.AppendLine(string.Format("# len={0} wid={1} thk={2} minY={3} maxY={4} size={5} stage={6} mode={7}", (ReadOnlySpan<object?>)buffer));
		stringBuilder.AppendLine("# voxels：一格一个字符，数字=该列厚度方向有几格料，. = 空（上=宽度大端）");
		for (int num = p.Wid - 1; num >= 0; num--)
		{
			for (int i = 0; i < p.Len; i++)
			{
				int num2 = 0;
				for (int j = 0; j < p.DimY; j++)
				{
					if (p.Voxels[i, j, num] != 0)
					{
						num2++;
					}
				}
				stringBuilder.Append((num2 <= 0) ? '.' : ((char)(48 + Math.Min(num2, 9))));
			}
			stringBuilder.AppendLine();
		}
		WeaponGeometry.Mask2D mask2D = WeaponRefine.LoadMask(itemstack, array, p);
		if (mask2D != null)
		{
			stringBuilder.AppendLine($"# refined mask {mask2D.W}x{mask2D.H}（1/4 体素，# = 有料，o = 已磨掉）");
			for (int num3 = mask2D.H - 1; num3 >= 0; num3--)
			{
				for (int k = 0; k < mask2D.W; k++)
				{
					stringBuilder.Append(mask2D.Get(k, num3) ? '#' : 'o');
				}
				stringBuilder.AppendLine();
			}
		}
		else
		{
			stringBuilder.AppendLine("# 没有精修掩码（属性里没存）");
		}
		string text = GamePaths.DataPath + "/FreeforgeExport";
		Directory.CreateDirectory(text);
		string text2 = text + "/mask-" + DateTime.Now.ToString("MMdd-HHmmss") + ".txt";
		File.WriteAllText(text2, stringBuilder.ToString());
		InlineArray4<object> buffer2 = default;
		buffer2[0] = text2;
		buffer2[1] = p.Len;
		buffer2[2] = p.Wid;
		buffer2[3] = p.Thk;
		return TextCommandResult.Success(string.Format("已导出 {0}（长 {1} × 宽 {2} × 厚 {3} 体素）", (ReadOnlySpan<object?>)buffer2), (object)null);
	}

	private TextCommandResult OnGeom(TextCommandCallingArgs args)
	{
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		string text = args[0] as string;
		if (!string.IsNullOrEmpty(text))
		{
			text = text.ToLowerInvariant();
			if (text != "voxel" && text != "smooth")
			{
				return TextCommandResult.Error(Loc.L("err-geom-mode"), "");
			}
			val.Itemstack.Attributes.SetString("ffRenderMode", text);
			val.MarkDirty();
			return TextCommandResult.Success(Loc.L("msg-geom-mode", text), (object)null);
		}
		byte[,,] array = WeaponMeshBuilder.VoxelsOf(val.Itemstack);
		if (array == null)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		WeaponGeometry.Packed p = WeaponGeometry.Pack(array, val.Itemstack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(val.Itemstack));
		if (!p.Valid)
		{
			return TextCommandResult.Error(Loc.L("err-hold-geom"), "");
		}
		WeaponGeometry.Mask2D mask2D = WeaponGeometry.Mask2D.FromPacked(p);
		string text2 = val.Itemstack.Attributes.GetString("ffRenderMode", (string)null) ?? WeaponBalance.Cfg?.geometry?.renderMode ?? "voxel";
		return TextCommandResult.Success(Loc.L("msg-geom", p.Len, p.Wid, p.Thk, p.VoxelCount, mask2D.Count, p.Len * 4, p.Wid * 4, WeaponGeometry.Hash(p, text2), text2, WeaponMeshBuilder.RevOf(val.Itemstack)), (object)null);
	}

	private TextCommandResult OnEdge(TextCommandCallingArgs args)
	{
		//IL_007e: Unknown result type (might be due to invalid IL or missing references)
		RefineBalance refineBalance = WeaponBalance.Cfg?.refine;
		if (refineBalance == null)
		{
			return TextCommandResult.Error("[freeforge] 数值表还没载入", "");
		}
		string text = (args[0] as string)?.Trim();
		if (string.IsNullOrEmpty(text))
		{
			return TextCommandResult.Success(EdgeDump(refineBalance), (object)null);
		}
		if (text.Equals("save", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				ICoreAPI api = WeaponBalance.Api;
				JObject val = ((api != null) ? ((ICoreAPICommon)api).LoadModConfig<JObject>("freeforge-weaponbalance.json") : null) ?? new JObject();
				val["refine"] = (JToken)(object)JObject.FromObject((object)refineBalance);
				ICoreAPI api2 = WeaponBalance.Api;
				if (api2 != null)
				{
					((ICoreAPICommon)api2).StoreModConfig<JObject>(val, "freeforge-weaponbalance.json");
				}
				return TextCommandResult.Success("[freeforge] 刃口参数已存入 freeforge-weaponbalance.json", (object)null);
			}
			catch (Exception ex)
			{
				return TextCommandResult.Error("[freeforge] 保存失败: " + ex.Message, "");
			}
		}
		FieldInfo field = typeof(RefineBalance).GetField(text, BindingFlags.Instance | BindingFlags.Public);
		if (field == null)
		{
			return TextCommandResult.Error("[freeforge] 没有这个参数：" + text + "\n" + EdgeDump(refineBalance), "");
		}
		float? num = args[1] as float?;
		if (!num.HasValue)
		{
			return TextCommandResult.Error("[freeforge] 用法：/freeforge edge " + text + " <数值>\n" + EdgeDump(refineBalance), "");
		}
		if (field.FieldType == typeof(float))
		{
			field.SetValue(refineBalance, num.Value);
		}
		else
		{
			if (!(field.FieldType == typeof(int)))
			{
				return TextCommandResult.Error("[freeforge] " + text + " 不是数值参数", "");
			}
			field.SetValue(refineBalance, (int)Math.Round(num.Value));
		}
		ItemSlot val2 = HeldForgeItem(args, out var _);
		if (((val2 != null) ? val2.Itemstack : null) != null)
		{
			WeaponMeshBuilder.BumpGeometryRevision(val2.Itemstack, val2);
		}
		return TextCommandResult.Success("[freeforge] " + text + " = " + field.GetValue(refineBalance)?.ToString() + "\n" + EdgeDump(refineBalance), (object)null);
	}

	private static string EdgeDump(RefineBalance rb)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("[freeforge] 刃口参数（/freeforge edge <键> <值> 调，edge save 存档）");
		FieldInfo[] fields = typeof(RefineBalance).GetFields(BindingFlags.Instance | BindingFlags.Public);
		foreach (FieldInfo fieldInfo in fields)
		{
			stringBuilder.Append("\n  ").Append(fieldInfo.Name).Append(" = ")
				.Append(fieldInfo.GetValue(rb));
		}
		return stringBuilder.ToString();
	}

	private TextCommandResult OnAnim(TextCommandCallingArgs args)
	{
		IPlayer player = args.Caller.Player;
		IServerPlayer val = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val == null)
		{
			return TextCommandResult.Error(Loc.L("err-ingame-only"), "");
		}
		ItemSlot slot = HeldWeapon(args, out var error);
		if (error != null)
		{
			return error;
		}
		string text = ((args[0] is string text2) ? text2.Trim() : null);
		if (string.IsNullOrEmpty(text))
		{
			ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<OpenSwingPickerMessage>(new OpenSwingPickerMessage(), new IServerPlayer[1] { val });
			return TextCommandResult.Success("", (object)null);
		}
		if (!SwingAnimationSets.Apply(slot, text, out var displayName))
		{
			return TextCommandResult.Error(Loc.L("err-anim-set"), "");
		}
		return TextCommandResult.Success(Loc.L("msg-anim-set", displayName), (object)null);
	}

	private TextCommandResult OnRefine(TextCommandCallingArgs args)
	{
		//IL_02f7: Unknown result type (might be due to invalid IL or missing references)
		ItemSlot val = HeldForgeItem(args, out var error);
		if (error != null)
		{
			return error;
		}
		ItemStack itemstack = val.Itemstack;
		string text = args[0] as string;
		if (string.IsNullOrEmpty(text))
		{
			WeaponRefine.Outcome outcome = WeaponRefine.Measure(itemstack);
			if (!outcome.Ok)
			{
				return TextCommandResult.Error(Loc.L(outcome.ErrorKey), "");
			}
			WeaponGeometry.Packed packed = WeaponGeometry.Pack(WeaponMeshBuilder.VoxelsOf(itemstack), itemstack.Attributes.GetInt("forgeFlip", 0), WeaponMeshBuilder.SizeFor(itemstack));
			int num = itemstack.Attributes.GetInt("ffRefineBaseSub", 0);
			if (num <= 0)
			{
				num = outcome.BeforeSub;
			}
			return TextCommandResult.Success(Loc.L("msg-refine-info", packed.Len, packed.Wid, outcome.GridW, outcome.GridH, outcome.BeforeVoxels, outcome.BeforeSub, num, outcome.AllowanceSub), (object)null);
		}
		string[] array = text.Split(';');
		if (array.Length < 4)
		{
			return TextCommandResult.Error(Loc.L("err-refine-points"), "");
		}
		if (!TryPoint(array[0], out var x, out var z))
		{
			return TextCommandResult.Error(Loc.L("err-refine-points"), "");
		}
		int num2 = array.Length - 1;
		int[] array2 = new int[num2];
		int[] array3 = new int[num2];
		for (int i = 0; i < num2; i++)
		{
			if (!TryPoint(array[i + 1], out array2[i], out array3[i]))
			{
				return TextCommandResult.Error(Loc.L("err-refine-points"), "");
			}
		}
		WeaponRefine.Outcome outcome2 = WeaponRefine.Apply(itemstack, array2, array3, x, z);
		if (!outcome2.Ok)
		{
			if (outcome2.ErrorKey == "err-refine-limit")
			{
				val.MarkDirty();
				return TextCommandResult.Error(Loc.L("err-refine-limit", outcome2.AllowanceSub), "");
			}
			return TextCommandResult.Error(Loc.L(outcome2.ErrorKey, outcome2.GridW, outcome2.GridH), "");
		}
		val.MarkDirty();
		ICoreServerAPI serverApi = ForgeDemo.ServerApi;
		if (serverApi != null)
		{
			ILogger logger = ((ICoreAPI)serverApi).Logger;
			if (logger != null)
			{
				logger.Notification("[freeforge] 精修写完：磨掉 {0} 子格，掩码已写入物品属性（网格 {1}×{2}）", new object[3] { outcome2.RemovedSub, outcome2.GridW, outcome2.GridH });
			}
		}
		IPlayer player = args.Caller.Player;
		IServerPlayer val2 = (IServerPlayer)(object)((player is IServerPlayer) ? player : null);
		if (val2 != null && ForgeDemo.ServerApi != null)
		{
			byte[] data = ((TreeAttribute)itemstack.Attributes).ToBytes();
			ForgeDemo.ServerApi.Network.GetChannel("freeforgeforge").SendPacket<RefineSyncMessage>(new RefineSyncMessage
			{
				Data = data
			}, new IServerPlayer[1] { val2 });
		}
		return TextCommandResult.Success(Loc.L("msg-refine", outcome2.RemovedSub, ((float)outcome2.RemovedSub / 4f).ToString("0.##"), outcome2.BeforeSub, outcome2.AfterSub, outcome2.AllowanceSub), (object)null);
	}

	private static bool TryPoint(string text, out int x, out int z)
	{
		x = (z = 0);
		string[] array = text.Trim().Split(',');
		if (array.Length == 2 && int.TryParse(array[0], out x))
		{
			return int.TryParse(array[1], out z);
		}
		return false;
	}

	private TextCommandResult OnStatus(TextCommandCallingArgs args)
	{
		string text;
		if (LoadedFeatures.Count == 0)
		{
			text = Loc.L("feature-none");
		}
		else
		{
			string value = Loc.L("feature-sep");
			StringBuilder stringBuilder = new StringBuilder();
			for (int i = 0; i < LoadedFeatures.Count; i++)
			{
				if (i > 0)
				{
					stringBuilder.Append(value);
				}
				stringBuilder.Append(Loc.L(LoadedFeatures[i]));
			}
			text = stringBuilder.ToString();
		}
		return TextCommandResult.Success(Loc.L("status-line", ((ModSystem)this).Mod.Info.Version, text), (object)null);
	}
}
