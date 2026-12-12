using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Freeforge;

public static class ForgeDemoClient
{
	private static GuiDialogWeaponName currentDialog;

	private static GuiDialogRefine refineDialog;

	private static GuiDialogSwingPick swingDialog;

	private static int swingOpenRetry;

	private static GuiDialogThinPick thinDialog;

	private static int thinOpenRetry;

	/// <summary>用新数据把精修面板重新打开（撤销历史靠静态栈留着）。</summary>
	private static bool reopenRefine;

	/// <summary>切完一刀要原地重开面板（数据同步回来之后再开）。</summary>
	public static void RequestRefineReopen()
	{
		reopenRefine = true;
	}

	public static bool ConsumeRefineReopen()
	{
		bool result = reopenRefine;
		reopenRefine = false;
		return result;
	}

	/// <summary>用新数据把精修面板重新打开（撤销历史靠静态栈留着）。</summary>
	public static void ReopenRefine(ICoreClientAPI capi)
	{
		try
		{
			if (refineDialog != null && ((GuiDialog)refineDialog).IsOpened())
			{
				((GuiDialog)refineDialog).TryClose();
			}
			refineDialog = null;
			((IEventAPI)capi.Event).RegisterCallback((Action<float>)((float dt) =>
			{
				OpenRefineUi(capi);
			}), 60);
		}
		catch (Exception ex)
		{
			((ICoreAPI)capi).Logger.Warning("[freeforge] 精修面板重开失败: " + ex.Message);
		}
	}

	/// <summary>打开精修面板；手上不是胚料、或者没有体素就直接提示。</summary>
	public static void OpenRefineUi(ICoreClientAPI capi)
	{
		IClientWorldAccessor world = capi.World;
		object obj;
		if (world == null)
		{
			obj = null;
		}
		else
		{
			IClientPlayer player = world.Player;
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
		if (val == null || !WeaponMeshBuilder.IsBillet(val))
		{
			capi.ShowChatMessage(Loc.L("err-refine-billet"));
		}
		else if (WeaponMeshBuilder.VoxelsOf(val) == null)
		{
			capi.ShowChatMessage(Loc.L("err-refine-novoxels"));
		}
		else if (ForgeDemo.GetStage(val) > 2)
		{
			capi.ShowChatMessage(Loc.L("err-refine-stage"));
		}
		else if (val.Collectible.GetTemperature((IWorldAccessor)(object)capi.World, val) > 40f)
		{
			capi.ShowChatMessage(Loc.L("err-refine-hot", val.Collectible.GetTemperature((IWorldAccessor)(object)capi.World, val), 40f));
		}
		else if (refineDialog == null || !((GuiDialog)refineDialog).IsOpened())
		{
			try
			{
				refineDialog = new GuiDialogRefine(capi, val);
				((GuiDialog)refineDialog).TryOpen();
				refineDialog.RefreshStat();
			}
			catch (Exception ex)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 精修面板打开失败: " + ex);
				capi.ShowChatMessage("精修面板打开失败：" + ex.Message);
			}
		}
	}

	public static void OpenNamingDialog(ICoreClientAPI capi, string initial)
	{
		if (currentDialog == null || !((GuiDialog)currentDialog).IsOpened())
		{
			currentDialog = new GuiDialogWeaponName(capi, initial, (string name) =>
			{
				capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponNameMessage>(new WeaponNameMessage
				{
					Name = name
				});
			});
			((GuiDialog)currentDialog).TryOpen();
		}
	}

	/// <summary>打开挥砍动作选择框；刚换完武器时手上可能还是旧的胚料，等一下重试。</summary>
	public static void OpenSwingPicker(ICoreClientAPI capi)
	{
		swingOpenRetry = 6;
		TryOpenSwingPicker(capi);
	}

	private static void TryOpenSwingPicker(ICoreClientAPI capi)
	{
		IClientWorldAccessor world = capi.World;
		object obj;
		if (world == null)
		{
			obj = null;
		}
		else
		{
			IClientPlayer player = world.Player;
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
		if (((val != null) ? val.Collectible : null) == null || !(val.Collectible is ItemForgedWeapon))
		{
			if (swingOpenRetry-- > 0)
			{
				((IEventAPI)capi.Event).RegisterCallback((Action<float>)((float dt) =>
				{
					TryOpenSwingPicker(capi);
				}), 150);
			}
			else
			{
				capi.ShowChatMessage(Loc.L("err-hold-weapon"));
			}
		}
		else
		{
			if (swingDialog != null && ((GuiDialog)swingDialog).IsOpened())
			{
				return;
			}
			try
			{
				swingDialog = new GuiDialogSwingPick(capi, val, (string id) =>
				{
					capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponSwingMessage>(new WeaponSwingMessage
					{
						Set = id
					});
				});
				((GuiDialog)swingDialog).TryOpen();
			}
			catch (Exception ex)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 动作选择框打开失败: " + ex);
				capi.ShowChatMessage("动作选择框打开失败：" + ex.Message);
			}
		}
	}

	/// <summary>打开"整体敲薄"厚度选择框；手上得是胚料，同步慢的时候等一下重试。</summary>
	public static void OpenThinPicker(ICoreClientAPI capi, float current)
	{
		thinOpenRetry = 6;
		TryOpenThinPicker(capi, current);
	}

	private static void TryOpenThinPicker(ICoreClientAPI capi, float current)
	{
		IClientWorldAccessor world = capi.World;
		object obj;
		if (world == null)
		{
			obj = null;
		}
		else
		{
			IClientPlayer player = world.Player;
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
		if (((val != null) ? val.Collectible : null) == null || !ForgeDemo.IsBillet(val))
		{
			if (thinOpenRetry-- > 0)
			{
				((IEventAPI)capi.Event).RegisterCallback((Action<float>)((float dt) =>
				{
					TryOpenThinPicker(capi, current);
				}), 150);
			}
			else
			{
				capi.ShowChatMessage(Loc.L("err-thin-billet"));
			}
		}
		else
		{
			if (thinDialog != null && ((GuiDialog)thinDialog).IsOpened())
			{
				return;
			}
			try
			{
				thinDialog = new GuiDialogThinPick(capi, current, (float thin) =>
				{
					capi.Network.GetChannel("freeforgeforge").SendPacket<WeaponThinMessage>(new WeaponThinMessage
					{
						Thin = thin
					});
				});
				((GuiDialog)thinDialog).TryOpen();
			}
			catch (Exception ex)
			{
				((ICoreAPI)capi).Logger.Warning("[freeforge] 敲薄选择框打开失败: " + ex);
			}
		}
	}
}
