// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// Save and exit (menu-ab2): Melee's audio stops on this thread, then Terraria's own steps in IngameOptions' order
	/// (play time, PreSaveAndQuit, settings, menu mode 10, the menu, SaveAndQuit). Terraria-free: the host passes the steps, the test passes a log.
	/// </summary>
	public static class SaveAndExitOrder
	{
		public static void Run(Action stopAudio, Action stopPlaytime, Action preSaveAndQuit, Action saveSettings, Action menuMode, Action gameMenu, Action saveAndQuit)
		{
			stopAudio?.Invoke(); // menu-ab2-audio
			stopPlaytime?.Invoke();
			preSaveAndQuit?.Invoke();
			saveSettings?.Invoke();
			menuMode?.Invoke();
			gameMenu?.Invoke();
			saveAndQuit?.Invoke();
		}
	}
}
