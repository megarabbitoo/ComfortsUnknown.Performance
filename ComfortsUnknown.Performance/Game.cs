using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ComfortsUnknown.Performance;

internal static class Game
{
	internal static bool ConsoleOpen
	{
		get
		{
			if (ConsoleScript.instance != null)
			{
				return ConsoleScript.instance.active;
			}
			return false;
		}
	}

	internal static bool MinigameOpen
	{
		get
		{
			if (MinigameBase.main != null)
			{
				return MinigameBase.main.currentMinigame != null;
			}
			return false;
		}
	}

	internal static bool InRun(out PlayerCamera pc, out Body body)
	{
		pc = PlayerCamera.main;
		body = ((pc != null) ? pc.body : null);
		WorldGeneration world = WorldGeneration.world;
		if (pc != null && body != null && world != null)
		{
			return !world.generatingWorld;
		}
		return false;
	}

	internal static bool IsTyping()
	{
		EventSystem current = EventSystem.current;
		GameObject gameObject = ((current != null) ? current.currentSelectedGameObject : null);
		if (gameObject != null && gameObject.TryGetComponent<TMP_InputField>(out var component))
		{
			return component.isFocused;
		}
		return false;
	}

	internal static bool MenuOpen(PlayerCamera pc)
	{
		if (!ConsoleOpen && !PauseHandler.paused && !(SettingsMenu.instance != null) && !ScrollableText.textExists && !MinigameOpen && !pc.itemCustomizer.activeSelf && !pc.craftingPanel.activeSelf && !pc.tradeMenu.activeSelf && !(LiquidTransfer.instance != null))
		{
			return IsTyping();
		}
		return true;
	}

	internal static bool Pressed(KeyCode key)
	{
		if (key != KeyCode.None)
		{
			return Input.GetKeyDown(key);
		}
		return false;
	}

	internal static TMP_FontAsset UiFont()
	{
		PlayerCamera main = PlayerCamera.main;
		if (main != null && main.holdingText != null && main.holdingText.font != null)
		{
			return main.holdingText.font;
		}
		PreRunScript instance = PreRunScript.instance;
		if (instance != null && instance.versionText != null && instance.versionText.font != null)
		{
			return instance.versionText.font;
		}
		return null;
	}
}
