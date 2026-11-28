using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// Auto Blend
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
			if (runner == null)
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
		static bool blending;
		static int queuedFrame;

		public static void Reset()
		{
			pending.Clear();
		}

		public static bool IsOn(GameItem machine)
		{
			return machine.GetTagReadonly(AUTO_BLEND_BOOL).GetBool();
		}

		public static void Attach(GameItem machine, GameGridInventory input, GameSlotInventory container)
		{
			Blender blender = new Blender { machine = machine, input = input, container = container };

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
