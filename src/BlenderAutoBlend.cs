using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

// Auto Blend
//
// Since game version 1.0.1 the blender has its own Auto Blend, on the same tag and the same
// right click as this mod's. There the mod keeps only the shorter way for a dropped box
// selection (see Batch). On an older game (0.46D) it also brings the setting itself:
//
// The feed dispenser has an Auto Blend setting, switched with a right click: while it is on,
// the dispenser blends what is put into it without anyone pressing Start. This mod gives the
// blender the same setting, so a blender that is fed by hand or by a hopper keeps running as
// long as its liquid container has room.
//
// It works the way the dispenser's does. Each item that arrives blends what was already
// waiting, and the item itself is blended a frame later, once the move that brought it is
// over. The blending itself is the game's: the same items, the same loss, the same stop when
// the container is full.
//
// The setting is a tag on the blender (BLENDER_AUTO_BLEND_BOOL) and is saved with it. Without
// the mod the tag does nothing.
//
// A box selection dropped on a blender takes a shorter way (see Batch), which is what keeps a
// drop of a few hundred items from freezing the game.
namespace BlenderAutoBlend
{
	public class Mod : IMod
	{
		public void Init(ModManifest manifest)
		{
		}

		public void OnEnable()
		{
			Auto.enabled = true;
			if (runner == null && !Game.HasAutoBlend)
			{
				runner = new GameObject("BlenderAutoBlend");
				UnityEngine.Object.DontDestroyOnLoad(runner);
				runner.AddComponent<Runner>();
			}
		}

		public void OnDisable()
		{
			Auto.enabled = false;
			Auto.Reset();
			if (runner != null) UnityEngine.Object.Destroy(runner);
			runner = null;
		}

		static GameObject runner;
	}

	internal static class Game
	{
		// MachineBlender.IsAutoBlendOn exists from 1.0.1. Looked up, never called: the mod reads the tag.
		public static readonly bool HasAutoBlend = AccessTools.Method(typeof(MachineBlender), "IsAutoBlendOn", new Type[] { typeof(GameItem) }) != null;
	}

	// Blends what was queued in an earlier frame.
	internal sealed class Runner : MonoBehaviour
	{
		void Update()
		{
			Auto.RunPending();
		}
	}

	internal sealed class Blender
	{
		public GameItem machine;
		public GameGridInventory input;
		public GameSlotInventory container;
		public bool blended;   // blended something since the last pass, which then plays the sound
	}

	internal static class Auto
	{
		public const string AUTO_BLEND_BOOL = "BLENDER_AUTO_BLEND_BOOL";

		public static bool enabled;

		static readonly List<Blender> pending = new List<Blender>();
		// Every blender built, by its machine item; an entry goes when the item does.
		static readonly ConditionalWeakTable<GameItem, Blender> blenders = new ConditionalWeakTable<GameItem, Blender>();
		static bool blending;
		static int queuedFrame;

		public static void Reset()
		{
			pending.Clear();
		}

		public static Blender Find(GameItem machine)
		{
			Blender blender;
			return (machine != null && blenders.TryGetValue(machine, out blender)) ? blender : null;
		}

		public static bool IsOn(GameItem machine)
		{
			return machine.GetTagReadonly(AUTO_BLEND_BOOL).GetBool();
		}

		public static void Attach(GameItem machine, GameGridInventory input, GameSlotInventory container)
		{
			Blender blender = new Blender { machine = machine, input = input, container = container };
			blenders.Add(machine, blender);
			// The game's own Auto Blend does the rest.
			if (Game.HasAutoBlend) return;

			input.onSlotAddItemEndFunc += (added, _, __) => OnInserted(blender, added);
			// A fresh container: whatever was waiting for one can go in.
			container.onSlotAddItemEndFunc += (added, _, __) => Queue(blender);

			machine.mayToggleSlotItemFunc += (s, _, __) => GeneralHelper.IsItemOwned(s);
			machine.canToggleSlotItemFunc += (s, _, __) => GeneralHelper.IsItemOwned(s);
			machine.onToggleSlotItemFunc += (s, _, __) => Toggle(blender, s);
		}

		static void Toggle(Blender blender, GameItem machine)
		{
			bool on = !IsOn(machine);
			machine.ModifyTag(AUTO_BLEND_BOOL, state => state.Enable().SetBool(on));
			AudioManager.Instance.Play3("click_vintage");
			if (on && enabled && BlendContents(blender, null)) AudioManager.Instance.Play3("blender");
		}

		static void OnInserted(Blender blender, GameItem added)
		{
			if (!enabled || blending || SaveManager.IsDecoding || !IsOn(blender.machine)) return;
			if (BlendContents(blender, added)) blender.blended = true;
			Queue(blender);
		}

		static void Queue(Blender blender)
		{
			if (!enabled || blending || SaveManager.IsDecoding || !IsOn(blender.machine)) return;
			if (!pending.Contains(blender)) pending.Add(blender);
			queuedFrame = Time.frameCount;
		}

		public static void RunPending()
		{
			if (pending.Count == 0 || Time.frameCount <= queuedFrame || blending || SaveManager.IsDecoding) return;
			List<Blender> blenders = new List<Blender>(pending);
			pending.Clear();
			foreach (Blender blender in blenders)
			{
				bool blended = blender.blended;
				blender.blended = false;
				GameItemElement element = blender.machine as GameItemElement;
				if (element != null && element.IsDestroyed()) continue;
				if (enabled && IsOn(blender.machine) && BlendContents(blender, null)) blended = true;
				if (blended) AudioManager.Instance.Play3("blender");
			}
		}

		// What the blender's Start button does, minus the item that is still on its way in.
		static bool BlendContents(Blender blender, GameItem except)
		{
			if (blending) return false;
			blending = true;
			try
			{
				bool any = false;
				foreach (GameItem item in new List<GameItem>(blender.input.childItems))
				{
					GameItem container = blender.container.childItem;
					if (container == null || WaterHelper.IsFull(container)) break;
					if (item == except || !item.IsTag("BLENDABLE_TAG")) continue;
					ChemicalHelper.BlendInto(item, container, MachineBlender.GetLoss(blender.machine));
					any = true;
				}
				return any;
			}
			finally
			{
				blending = false;
			}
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
			if (!dropping || !Auto.enabled || found == null || item == null) return found;
			Blender target = Auto.Find(machine);
			if (target == null || found.inventory != target.input) return found;
			if (blender != null && blender != target) return found;
			if (!item.IsTag("BLENDABLE_TAG") || !Auto.IsOn(machine)) return found;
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
		static void Postfix(GameItem __instance, GameItem item, ref SlotMarker __result)
		{
			__result = Batch.Redirect(__instance, item, __result);
		}
	}

	[HarmonyPatch(typeof(WaterHelper), nameof(WaterHelper.AddLiquid))]
	internal static class AddLiquidPatch
	{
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
		static void Postfix(GameGridInventory inputGrid)
		{
			Build.input = inputGrid;
		}
	}

	[HarmonyPatch(typeof(MachineBlender), "SetupWaterSlot")]
	internal static class ContainerSlotPatch
	{
		static void Postfix(GameSlotInventory waterSlot)
		{
			Build.container = waterSlot;
		}
	}

	[HarmonyPatch(typeof(MachineBlender), nameof(MachineBlender.Blender))]
	internal static class BlenderPatch
	{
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
				Debug.LogWarning("[Auto Blend] The blender is built differently in this game version; Auto Blend is not available.");
				return;
			}
			Auto.Attach(__result, input, container);
		}
	}

	// The same line the feed dispenser shows.
	[HarmonyPatch(typeof(MachineBlender), nameof(MachineBlender.CreateTooltip))]
	internal static class TooltipPatch
	{
		// The game shows this line itself from 1.0.1.
		static bool Prepare() => !Game.HasAutoBlend;

		const RenderHandler.ColorPalette On = (RenderHandler.ColorPalette)8035658;
		const RenderHandler.ColorPalette Off = (RenderHandler.ColorPalette)12615037;
		const RenderHandler.ColorPalette Label = (RenderHandler.ColorPalette)8624059;
		const RenderHandler.ColorPalette None = (RenderHandler.ColorPalette)(-1);

		static void Postfix(RichTextBuilder builder, GameItem item)
		{
			if (builder == null || item == null || item.identifier != "blender") return;
			bool on = Auto.IsOn(item);
			string text = LocHelper.GetLocalizedMechanic(on ? "mech_feed_dispenser_auto_blend_on" : "mech_feed_dispenser_auto_blend_off", new object[0]);
			if (string.IsNullOrEmpty(text)) return;
			RenderHandler.ColorPalette color = on ? On : Off;
			int colon = Math.Max(text.LastIndexOf(':'), text.LastIndexOf('：'));
			if (colon >= 0)
			{
				builder.Add(text.Substring(0, colon + 1), Label, "", false, false, false, false, None, None, None);
				text = text.Substring(colon + 1);
			}
			builder.AddLine(text, true, color, true, false, false, false, None, None, None);
		}
	}
}
