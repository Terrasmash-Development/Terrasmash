// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The link between the damage modes and the character select screen (Common/UI/Css, another piece), made BY NAME at run time so
	/// that this piece compiles and works when the screen is not in the build: no hard dependency. When the screen is there:
	///  - its event <c>CssMatchStart.FighterRecreateRequested</c> (hook 9 of docs/CSS_MATCH_START.md: every Start is a new match)
	///    calls the handler the caller gives (ModesSystem passes <see cref="MeleeModes.RequestRecreate"/>);
	///  - its flag <c>CssMatchStart.ScreenOpen</c> is <see cref="IsOpen"/>, which keeps key G quiet while the screen is up.
	/// THIS FILE IS TERRARIA-FREE (a bench compiles it with the real CssMatchStart.cs).
	/// </summary>
	public static class SelectScreenLink
	{
		/// <summary>The select screen's static class (Common/UI/Css/CssMatchStart.cs).</summary>
		public const string TypeName = "MeleeTerraria.Common.UI.Css.CssMatchStart";

		private static Func<bool> _screenOpen;      // CssMatchStart.ScreenOpen, or null
		private static EventInfo _recreateEvent;    // CssMatchStart.FighterRecreateRequested
		private static Action<string> _onStart;

		/// <summary>True once the screen's Start event reaches the handler (hook 9 is wired).</summary>
		public static bool Linked => _onStart != null;

		/// <summary>True while the select screen is up (including the frames after Start or BACK while its buttons are still held).
		/// False when the screen is not in this build.</summary>
		public static bool IsOpen
		{
			get
			{
				try { return _screenOpen != null && _screenOpen(); }
				catch (Exception) { return false; }
			}
		}

		/// <summary>
		/// Looks the screen up in <paramref name="assembly"/> and links to it. Returns one line for the log. A missing screen, or a
		/// member that does not look as expected, leaves that part of the link off and nothing else.
		/// </summary>
		public static string Link(Assembly assembly, Action<string> onStart)
		{
			Unlink();
			try
			{
				Type t = assembly.GetType(TypeName);
				if (t == null)
					return "the character select screen is not in this build: no link (key G and the config rule alone)";
				MethodInfo open = t.GetProperty("ScreenOpen", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
				if (open != null && open.ReturnType == typeof(bool))
					_screenOpen = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), open);
				EventInfo ev = t.GetEvent("FighterRecreateRequested", BindingFlags.Public | BindingFlags.Static);
				if (ev != null && ev.EventHandlerType == typeof(Action<string>) && onStart != null)
				{
					ev.AddEventHandler(null, onStart);
					_recreateEvent = ev;
					_onStart = onStart;
				}
				return $"linked to the character select screen (ScreenOpen: {_screenOpen != null}, Start event: {_onStart != null})";
			}
			catch (Exception e)
			{
				return "could not link to the character select screen: " + e.Message;
			}
		}

		public static void Unlink()
		{
			try
			{
				if (_recreateEvent != null && _onStart != null)
					_recreateEvent.RemoveEventHandler(null, _onStart);
			}
			catch (Exception) { }
			_recreateEvent = null;
			_onStart = null;
			_screenOpen = null;
		}
	}
}
