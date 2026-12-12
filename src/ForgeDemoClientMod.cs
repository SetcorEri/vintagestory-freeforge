/// <summary>客户端 Mod 系统：注册精修热键、处理服务端发来的精修同步消息。</summary>

using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge;

public class ForgeDemoClientMod : ModSystem
{
	public const string RefineHotkeyCode = "freeforge-refine";

	public override void StartClientSide(ICoreClientAPI api)
	{
		//IL_0159: Unknown result type (might be due to invalid IL or missing references)
		//IL_0163: Expected Obj, but got Unknown
		ForgeDemo.Api = (ICoreAPI)(object)api;
		ItemForgedWeapon.ClientApi = api;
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
			.SetMessageHandler<WeaponPoseMessage>((NetworkServerMessageHandler<WeaponPoseMessage>)((WeaponPoseMessage msg) =>
			{
				WeaponPose.OnMessage(api, msg);
			}))
			.SetMessageHandler<RefineSyncMessage>((NetworkServerMessageHandler<RefineSyncMessage>)((RefineSyncMessage msg) =>
			{
				OnRefineSync(api, msg);
			}))
			.SetMessageHandler<OpenSwingPickerMessage>((NetworkServerMessageHandler<OpenSwingPickerMessage>)((OpenSwingPickerMessage msg) =>
			{
				ForgeDemoClient.OpenSwingPicker(api);
			}))
			.SetMessageHandler<OpenRefineUiMessage>((NetworkServerMessageHandler<OpenRefineUiMessage>)((OpenRefineUiMessage msg) =>
			{
				ForgeDemoClient.OpenRefineUi(api);
			}))
			.SetMessageHandler<OpenThinPickerMessage>((NetworkServerMessageHandler<OpenThinPickerMessage>)((OpenThinPickerMessage msg) =>
			{
				ForgeDemoClient.OpenThinPicker(api, msg?.Current ?? 1f);
			}));
		((ICoreAPI)api).ChatCommands.Create("refineui").WithDescription("打开精修面板（手持胚料时）").HandleWith((OnCommandDelegate)((TextCommandCallingArgs _) =>
		{
			ForgeDemoClient.OpenRefineUi(api);
			return TextCommandResult.Success("", (object)null);
		}));
		RegisterRefineHotkey(api);
		WeaponPose.Load(api);
		api.Event.LevelFinalize += () =>
		{
			WeaponPose.Load(api);
			WeaponPose.Apply(api);
			if (WeaponPose.Cfg.TongCustom)
			{
				WeaponPose.ApplyTongToAll(api);
			}
		};
		WeaponPoseClient.Hook(api);
	}

	private static void RegisterRefineHotkey(ICoreClientAPI api)
	{
		api.Input.RegisterHotKey("freeforge-refine", Loc.L("ui-refine-title"), (GlKeys)129, (HotkeyType)2, false, false, false);
		api.Input.SetHotKeyHandler("freeforge-refine", (ActionConsumable<KeyCombination>)((KeyCombination _) =>
		{
			ForgeDemoClient.OpenRefineUi(api);
			return true;
		}));
	}

	private static void OnRefineSync(ICoreClientAPI api, RefineSyncMessage msg)
	{
		try
		{
			IClientWorldAccessor world = api.World;
			IPlayer val = (IPlayer)(object)((world != null) ? world.Player : null);
			if (((val != null) ? val.InventoryManager : null) == null || msg?.Data == null)
			{
				return;
			}
			EntityPlayer entity = val.Entity;
			ItemSlot val2 = ((entity != null) ? ((EntityAgent)entity).RightHandItemSlot : null);
			ItemSlot activeHotbarSlot = val.InventoryManager.ActiveHotbarSlot;
			ItemSlot[] array = new ItemSlot[2] { val2, activeHotbarSlot };
			foreach (ItemSlot val3 in array)
			{
				if (((val3 != null) ? val3.Itemstack : null) != null)
				{
					val3.Itemstack.Attributes = (ITreeAttribute)(object)TreeAttribute.CreateFromBytes((ReadOnlySpan<byte>)msg.Data.AsSpan());
					val3.MarkDirty();
				}
			}
			if (ForgeDemoClient.ConsumeRefineReopen())
			{
				ForgeDemoClient.ReopenRefine(api);
			}
		}
		catch (Exception ex)
		{
			((ICoreAPI)api).Logger.Warning("[freeforge] 精修同步失败: " + ex.Message);
		}
	}
}
