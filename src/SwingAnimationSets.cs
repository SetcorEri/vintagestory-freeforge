/// <summary>挥砍动作组：按武器类型/伤害模式挑动画。</summary>

using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Freeforge;

public static class SwingAnimationSets
{
	public sealed class SwingSet
	{
		public string Id;

		public string NameKey;

		public HeldAttackDamageMode Slash;

		public HeldAttackDamageMode Pierce;

		private string[] codes;

		public string[] Codes => codes;

		public HeldAttackDamageMode For(EnumDamageType type)
		{
			//IL_0000: Unknown result type (might be due to invalid IL or missing references)
			//IL_0002: Invalid comparison between Unknown and I4
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_000d: Invalid comparison between Unknown and I4
			if ((int)type == 3)
			{
				return Slash;
			}
			if ((int)type == 4)
			{
				return Pierce;
			}
			return null;
		}

		public bool Matches(string anim)
		{
			if (string.IsNullOrEmpty(anim) || codes == null)
			{
				return false;
			}
			for (int i = 0; i < codes.Length; i++)
			{
				if (anim.StartsWith(codes[i], StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
			return false;
		}

		internal void BuildCodes()
		{
			List<string> list = new List<string>();
			Collect(Slash, list);
			Collect(Pierce, list);
			codes = list.ToArray();
		}

		private static void Collect(HeldAttackDamageMode mode, List<string> into)
		{
			if (mode != null)
			{
				Add(mode.HeldTpHitAnimation, into);
				Add(mode.HeldTpHitCombo, into);
				Add(mode.HeldTpHitComboHigh, into);
				Add(mode.HeldTpHitComboMid, into);
				Add(mode.HeldTpHitComboLow, into);
			}
		}

		private static void Add(string code, List<string> into)
		{
			if (string.IsNullOrEmpty(code))
			{
				return;
			}
			for (int i = 0; i < into.Count; i++)
			{
				if (into[i] == code)
				{
					return;
				}
			}
			into.Add(code);
		}

		private static void Add(string[] codes, List<string> into)
		{
			if (codes != null)
			{
				for (int i = 0; i < codes.Length; i++)
				{
					Add(codes[i], into);
				}
			}
		}
	}

	/// <summary>武器属性键：选中的动作组 id。</summary>
	public const string Attr = "ffSwingSet";

	public const string DefaultId = "default";

	private static readonly string[] SwordHigh = Combo("onehandthreehit", 3, "high");

	private static readonly string[] SwordMid = Combo("onehandthreehit", 3, "mid");

	private static readonly string[] SwordLow = Combo("onehandthreehit", 3, "low");

	private static readonly string[] StabHigh = Combo("onehandedstab", 3, "high");

	private static readonly string[] StabMid = Combo("onehandedstab", 3, "mid");

	private static readonly string[] StabLow = Combo("onehandedstab", 3, "low");

	private static readonly string[] TwoHigh = Combo("onehandtwohit", 2, "high");

	private static readonly string[] TwoMid = Combo("onehandtwohit", 2, "mid");

	private static readonly string[] TwoLow = Combo("onehandtwohit", 2, "low");

	private static readonly string[] KnifeHigh = Combo("knifethreestab", 3, "high");

	private static readonly string[] KnifeMid = Combo("knifethreestab", 3, "mid");

	private static readonly string[] KnifeLow = Combo("knifethreestab", 3, "low");

	private static readonly string[] FalxHigh = Combo("falxcut", 2, "high");

	private static readonly string[] FalxMid = Combo("falxcut", 2, "mid");

	private static readonly string[] FalxLow = Combo("falxcut", 2, "low");

	private static readonly HeldAttackDamageMode DefaultSlash = Mode((EnumDamageType)3, "weaponready", null, SwordHigh, SwordMid, SwordLow);

	private static readonly HeldAttackDamageMode DefaultPierce = Mode((EnumDamageType)4, "helditemreadyslant", null, StabHigh, StabMid, StabLow);

	public static readonly List<SwingSet> All = new List<SwingSet>
	{
		Set("sword", "swingset-sword", Mode((EnumDamageType)3, "weaponready", null, SwordHigh, SwordMid, SwordLow), Mode((EnumDamageType)4, "helditemreadyslant", null, StabHigh, StabMid, StabLow)),
		Set("falx", "swingset-falx", Mode((EnumDamageType)3, "weaponready", "falx", FalxHigh, FalxMid, FalxLow), null),
		Set("axe", "swingset-axe", Mode((EnumDamageType)3, "weaponready", "axechop", TwoHigh, TwoMid, TwoLow), null),
		Set("club", "swingset-club", Mode((EnumDamageType)3, "clubready", "breaktool", null, null, null), null),
		Set("knife", "swingset-knife", Mode((EnumDamageType)3, "bladeready", "knifecut", null, null, null), Mode((EnumDamageType)4, "bladeready", null, KnifeHigh, KnifeMid, KnifeLow)),
		Set("spear", "swingset-spear", null, Mode((EnumDamageType)4, "spearidle", "spearhit", null, null, null))
	};

	private static readonly Dictionary<string, SwingSet> ById = BuildIndex();

	private static readonly string[] DefaultCodes = BuildDefaultCodes();

	private static string[] Combo(string prefix, int count, string aim)
	{
		string[] array = new string[count];
		for (int i = 0; i < count; i++)
		{
			array[i] = prefix + (i + 1) + aim;
		}
		return array;
	}

	private static HeldAttackDamageMode Mode(EnumDamageType type, string ready, string single, string[] high, string[] mid, string[] low)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0009: Unknown result type (might be due to invalid IL or missing references)
		//IL_000f: Expected Obj, but got Unknown
		return new HeldAttackDamageMode(type, ready, single, (string[])null, high, mid, low);
	}

	private static SwingSet Set(string id, string nameKey, HeldAttackDamageMode slash, HeldAttackDamageMode pierce)
	{
		SwingSet swingSet = new SwingSet();
		swingSet.Id = id;
		swingSet.NameKey = nameKey;
		swingSet.Slash = slash;
		swingSet.Pierce = pierce;
		swingSet.BuildCodes();
		return swingSet;
	}

	private static Dictionary<string, SwingSet> BuildIndex()
	{
		Dictionary<string, SwingSet> dictionary = new Dictionary<string, SwingSet>(StringComparer.OrdinalIgnoreCase);
		foreach (SwingSet item in All)
		{
			dictionary[item.Id] = item;
		}
		return dictionary;
	}

	private static string[] BuildDefaultCodes()
	{
		List<string> list = new List<string>();
		SwingSet swingSet = Set("default", "swingset-default", DefaultSlash, DefaultPierce);
		for (int i = 0; i < swingSet.Codes.Length; i++)
		{
			list.Add(swingSet.Codes[i]);
		}
		return list.ToArray();
	}

	/// <summary>这把武器选的动作组；没选（或失效）返回 null。</summary>
	public static SwingSet Get(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetString("ffSwingSet", (string)null) : null);
		}
		string text = (string)obj;
		if (string.IsNullOrEmpty(text) || text == "default")
		{
			return null;
		}
		if (!ById.TryGetValue(text, out var value))
		{
			return null;
		}
		return value;
	}

	public static string CurrentId(ItemStack stack)
	{
		object obj;
		if (stack == null)
		{
			obj = null;
		}
		else
		{
			ITreeAttribute attributes = stack.Attributes;
			obj = ((attributes != null) ? attributes.GetString("ffSwingSet", (string)null) : null);
		}
		string text = (string)obj;
		if (string.IsNullOrEmpty(text))
		{
			return "default";
		}
		if (Get(stack) == null)
		{
			return "default";
		}
		return text;
	}

	/// <summary>物品面板显示用；没选返回 null。</summary>
	public static string CurrentName(ItemStack stack)
	{
		SwingSet swingSet = Get(stack);
		if (swingSet != null)
		{
			return Loc.L(swingSet.NameKey);
		}
		return null;
	}

	public static string NameOf(string id)
	{
		if (string.IsNullOrEmpty(id) || id == "default")
		{
			return Loc.L("swingset-default");
		}
		if (!ById.TryGetValue(id, out var value))
		{
			return id;
		}
		return Loc.L(value.NameKey);
	}

	public static bool Exists(string id)
	{
		if (!string.IsNullOrEmpty(id))
		{
			if (!(id == "default"))
			{
				return ById.ContainsKey(id);
			}
			return true;
		}
		return false;
	}

	/// <summary>当前模式该用的动作组；没选或该模式没配返回 null，调用方保持原样。</summary>
	public static HeldAttackDamageMode Resolve(ItemStack stack, EnumDamageType type)
	{
		//IL_000b: Unknown result type (might be due to invalid IL or missing references)
		return Get(stack)?.For(type);
	}

	/// <summary>这条动画是不是这把武器该缩放的挥砍片段。</summary>
	public static bool IsSwingAnim(ItemStack stack, string anim)
	{
		if (string.IsNullOrEmpty(anim))
		{
			return false;
		}
		SwingSet swingSet = Get(stack);
		if (swingSet != null && swingSet.Matches(anim))
		{
			return true;
		}
		for (int i = 0; i < DefaultCodes.Length; i++)
		{
			if (anim.StartsWith(DefaultCodes[i], StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>把选择写进手上这一把；返回 false 表示 id 不认识。</summary>
	public static bool Apply(ItemSlot slot, string id, out string displayName)
	{
		displayName = null;
		ItemStack val = ((slot != null) ? slot.Itemstack : null);
		if (!(((val != null) ? val.Collectible : null) is ItemForgedWeapon))
		{
			return false;
		}
		if (string.IsNullOrEmpty(id) || id == "default")
		{
			val.Attributes.RemoveAttribute("ffSwingSet");
			displayName = Loc.L("swingset-default");
			slot.MarkDirty();
			return true;
		}
		if (!ById.TryGetValue(id, out var value))
		{
			return false;
		}
		val.Attributes.SetString("ffSwingSet", value.Id);
		displayName = Loc.L(value.NameKey);
		slot.MarkDirty();
		return true;
	}
}
