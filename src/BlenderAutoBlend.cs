using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

// Auto Blend
//
// Since game version 1.0.1 the blender has its own Auto Blend, switched with a right click,
// and blends each item as it arrives. For a box selection of a few hundred items that is
// seconds of freeze. This mod keeps only the shorter way for such a drop (see Batch); the
// switch, the tooltip and everything else are the game's.
//
// On a game without the blender's Auto Blend (0.46D) the mod puts on no patch at all.
namespace BlenderAutoBlend
{
	public class Mod : IMod
	{
		public static bool enabled;

		public void Init(ModManifest manifest)
		{
			if (!Game.HasAutoBlend) Debug.LogWarning("[Auto Blend] This game version has no Auto Blend on the blender; the mod does nothing. It needs game version 1.0.1 or later.");
		}

		public void OnEnable()
		{
			enabled = true;
		}

		public void OnDisable()
		{
			enabled = false;
		}
	}

	internal static class Game
	{
		// MachineBlender.IsAutoBlendOn exists from 1.0.1.
		public static readonly bool HasAutoBlend = AccessTools.Method(typeof(MachineBlender), "IsAutoBlendOn", new Type[] { typeof(GameItem) }) != null;
	}

	internal sealed class Blender
	{
		public GameItem machine;
		public GameGridInventory input;
		public GameSlotInventory container;
	}

	// Every blender built, by its machine item; an entry goes when the item does.
	internal static class Auto
	{
		static readonly ConditionalWeakTable<GameItem, Blender> blenders = new ConditionalWeakTable<GameItem, Blender>();

		public static Blender Find(GameItem machine)
		{
			Blender blender;
			return (machine != null && blenders.TryGetValue(machine, out blender)) ? blender : null;
		}

		public static void Attach(GameItem machine, GameGridInventory input, GameSlotInventory container)
		{
			blenders.Add(machine, new Blender { machine = machine, input = input, container = container });
		}
	}

	// Blending one item costs far more than the blending. The game adds each of its liquids
	// to the container in ten slices and redraws the container after every slice, and when
	// the blended item is destroyed inside the blender, everything that stands next to the
	// blender is redrawn as well. For a few hundred items dropped at once that is seconds.
	//
	// So while the game drops a box selection on a blender that is auto blending, two things
	// are different. They follow what Pen's QoL mod does for the Chem Finisher.
	//
	//  - The items do not go into the blender's own input grid but into a hidden grid that
	//    belongs to no machine, and are blended from there, each when the next one arrives.
	//    Destroying an item there redraws nothing.
	//  - The liquids are not written to the container slice by slice. The game's blending
	//    runs as always, but while it does, what it adds to this container is only added up
	//    here; the sums go into the container once, when the drop is over.
	//
	// The game still moves every item itself and still blends every item itself, so the rules
	// and the result are its own. Everything is finished before the game's drop routine
	// returns: nothing waits in the hidden grid or in the sums beyond that.
	internal static class Batch
	{
		// Inside ItemMultiSelectHandler.EndGroupDrag.
		static bool dropping;

		// The blender this drop is going into, once the first item has been sent its way.
		static Blender blender;
		static GameItem container;
		static bool blended;

		static PixelWindow window;
		static GameGridInventory staging;

		// What the game's blending has added to the container during this drop.
		static bool collecting;
		static readonly List<string> liquids = new List<string>();
		static readonly Dictionary<string, int> amounts = new Dictionary<string, int>();
		static long volume;

		public static void Begin()
		{
			dropping = true;
		}

		// Called for every slot the game finds in an item. A slot in the input grid of a
		// blender that would blend the item anyway is swapped for one in the hidden grid.
		public static SlotMarker Redirect(GameItem machine, GameItem item, SlotMarker found)
		{
			if (!dropping || !Mod.enabled || found == null || item == null) return found;
			Blender target = Auto.Find(machine);
			if (target == null || found.inventory != target.input) return found;
			if (blender != null && blender != target) return found;
			if (!item.IsTag("BLENDABLE_TAG") || !MachineBlender.IsAutoBlendOn(machine)) return found;
			GameItem liquid = target.container.childItem;
			if (liquid == null || (container != null && container != liquid) || IsFull(liquid)) return found;
			if (!Ready()) return found;
			SlotMarker slot = staging.TryFindOneValidInventorySlot(item);
			if (slot == null || slot.numTransfer < 1) return found;
			blender = target;
			container = liquid;
			return slot;
		}

		static bool Ready()
		{
			if (staging != null) return true;
			try
			{
				(PixelWindow, GameInventory) made = DirectoryUtils.CreateInventoryWindow(8, 8, false);
				window = made.Item1;
				staging = made.Item2 as GameGridInventory;
				if (staging == null)
				{
					Discard();
					return false;
				}
				staging.EnableTag("NO_HOPPER_INVENTORY_TAG");
				staging.onSlotAddItemEndFunc += (added, _, __) => BlendStaged(added);
				staging.Validate();
				window.Validate();
				window.Hide();
				return true;
			}
			catch (Exception e)
			{
				Debug.LogException(e);
				Discard();
				return false;
			}
		}

		// The container, counting what is still only added up here.
		static bool IsFull(GameItem liquid)
		{
			if (volume == 0 || liquid != container) return WaterHelper.IsFull(liquid);
			return WaterHelper.GetCurrentCapacityUL(liquid) + volume >= WaterHelper.GetTotalCapacity(liquid);
		}

		// Blends what is in the hidden grid, minus the item that is still on its way in.
		static void BlendStaged(GameItem except)
		{
			if (blender == null || collecting) return;
			collecting = true;
			try
			{
				foreach (GameItem item in new List<GameItem>(staging.childItems))
				{
					if (item == except) continue;
					if (IsFull(container)) break;
					ChemicalHelper.BlendInto(item, container, MachineBlender.GetLoss(blender.machine));
					blended = true;
				}
			}
			finally
			{
				collecting = false;
			}
		}

		// Stands in for WaterHelper.AddLiquid while this mod's own blending runs. True when
		// the amount was taken.
		public static bool Collect(GameItem liquid, string liquidId, int amount)
		{
			if (!collecting || liquid != container || liquidId == null) return false;
			if (amount <= 0) return true;
			int sum;
			if (!amounts.TryGetValue(liquidId, out sum)) liquids.Add(liquidId);
			amounts[liquidId] = sum + amount;
			volume += amount;
			return true;
		}

		static void Pour()
		{
			List<string> ids = new List<string>(liquids);
			Dictionary<string, int> sums = new Dictionary<string, int>(amounts);
			liquids.Clear();
			amounts.Clear();
			volume = 0;
			if (container == null || ids.Count == 0) return;
			foreach (string id in ids) WaterHelper.AddLiquid(container, id, sums[id]);
			WaterHelper.RemoveExcessLiquid(container);
		}

		// The drop is over: blend the last item in, pour, and leave nothing behind.
		public static void End()
		{
			dropping = false;
			if (blender == null)
			{
				Discard();
				return;
			}
			try
			{
				BlendStaged(null);
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
			try
			{
				Pour();
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
			try
			{
				// What the container had no room for waits where it always did.
				foreach (GameItem item in new List<GameItem>(staging.childItems)) PutBack(item);
				if (blended) AudioManager.Instance.Play3("blender");
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
			Discard();
		}

		// GraphUtils.TryAcceptAll returns what it could not place.
		static void PutBack(GameItem item)
		{
			if (GraphUtils.TryAcceptAll(blender.input, item) == 0) return;
			GameInventory around = blender.machine.parentInventory;
			if (around != null && GraphUtils.TryAcceptAll(around, item) == 0) return;
			GraphUtils.EmporiumTryAdd(item);
		}

		static void Discard()
		{
			PixelWindow old = window;
			window = null;
			staging = null;
			blender = null;
			container = null;
			blended = false;
			collecting = false;
			liquids.Clear();
			amounts.Clear();
			volume = 0;
			try
			{
				if (old != null) old.Destroy();
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
		}
	}


	[HarmonyPatch(typeof(ItemMultiSelectHandler), "EndGroupDrag")]
	internal static class DropPatch
	{
		static bool Prepare() => Game.HasAutoBlend;

		static void Prefix()
		{
			Batch.Begin();
		}

		static void Finalizer()
		{
			Batch.End();
		}
	}

	[HarmonyPatch(typeof(GameItem), nameof(GameItem.TryFindOneValidInventorySlot))]
	internal static class SlotPatch
	{
		static bool Prepare() => Game.HasAutoBlend;

		static void Postfix(GameItem __instance, GameItem item, ref SlotMarker __result)
		{
			__result = Batch.Redirect(__instance, item, __result);
		}
	}

	[HarmonyPatch(typeof(WaterHelper), nameof(WaterHelper.AddLiquid))]
	internal static class AddLiquidPatch
	{
		static bool Prepare() => Game.HasAutoBlend;

		static bool Prefix(GameItem waterContainer, string liquidId, int addAmount)
		{
			return !Batch.Collect(waterContainer, liquidId, addAmount);
		}
	}

	// The blender's input grid and container slot only exist as locals while the blender is
	// being built, so they are picked up from the two methods that set them up.
	internal static class Build
	{
		public static GameGridInventory input;
		public static GameSlotInventory container;
	}

	[HarmonyPatch(typeof(MachineBlender), "SetupInputGrid")]
	internal static class InputGridPatch
	{
		static bool Prepare() => Game.HasAutoBlend;

		static void Postfix(GameGridInventory inputGrid)
		{
			Build.input = inputGrid;
		}
	}

	[HarmonyPatch(typeof(MachineBlender), "SetupWaterSlot")]
	internal static class ContainerSlotPatch
	{
		static bool Prepare() => Game.HasAutoBlend;

		static void Postfix(GameSlotInventory waterSlot)
		{
			Build.container = waterSlot;
		}
	}

	[HarmonyPatch(typeof(MachineBlender), nameof(MachineBlender.Blender))]
	internal static class BlenderPatch
	{
		static bool Prepare() => Game.HasAutoBlend;

		static void Prefix()
		{
			Build.input = null;
			Build.container = null;
		}

		static void Postfix(GameItem __result)
		{
			GameGridInventory input = Build.input;
			GameSlotInventory container = Build.container;
			Build.input = null;
			Build.container = null;
			if (__result == null) return;
			if (input == null || container == null)
			{
				Debug.LogWarning("[Auto Blend] The blender is built differently in this game version; the batch is not available.");
				return;
			}
			Auto.Attach(__result, input, container);
		}
	}
}
