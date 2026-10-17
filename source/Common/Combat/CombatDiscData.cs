// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Newtonsoft.Json.Linq;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The combat file tools/gen_combat_data.py writes under the data root (combat/combat.json).
	/// Missing, unreadable, or incomplete sections leave that feature off. Nothing here is a disc number.
	/// </summary>
	public static class CombatDiscData
	{
		public static bool Missing { get; private set; }
		public static string MissingPath { get; private set; }
		/// <summary>The file loaded, and it did not carry a complete sleep recipe. The NPC Zzz stay off.</summary>
		public static bool SleepIncomplete { get; private set; }

		static bool _tried;
		static byte[] _ports;

		public static void Ensure(string dataRoot)
		{
			if (_tried)
				return;
			_tried = true;
			MissingPath = Path.Combine(string.IsNullOrEmpty(dataRoot) ? "" : dataRoot, "combat", "combat.json");
			if (!File.Exists(MissingPath))
			{
				Missing = true;
				return;
			}
			try
			{
				var doc = JObject.Parse(File.ReadAllText(MissingPath));
				ApplyBury(doc["bury"] as JObject);
				ApplyPorts(doc["ports"] as JArray);
				SleepIncomplete = !ApplySleep(doc["sleep"] as JObject);
			}
			catch (Exception)
			{
				Missing = true;
			}
		}

		/// <summary>RGB for a port from the file, or false when that port was not loaded.</summary>
		public static bool TryPort(int port, out byte r, out byte g, out byte b)
		{
			r = g = b = 0;
			if (_ports == null || port < 0)
				return false;
			int i = port * 3;
			if (i + 2 >= _ports.Length)
				return false;
			r = _ports[i];
			g = _ports[i + 1];
			b = _ports[i + 2];
			return true;
		}

		static void ApplyBury(JObject bury)
		{
			if (bury == null)
				return;
			if (!Num(bury, "base", out float buryBase) || !Num(bury, "handicapStep", out float handicapStep)
			    || !Num(bury, "handicapRef", out float handicapRef) || !Num(bury, "rankStep", out float rankStep)
			    || !Num(bury, "rankRef", out float rankRef) || !Num(bury, "perPercent", out float perPercent)
			    || !Num(bury, "decrement", out float decrement))
				return;
			SwallowPolicy.SetBury(buryBase, handicapStep, handicapRef, rankStep, rankRef, perPercent, decrement);
		}

		static void ApplyPorts(JArray ports)
		{
			if (ports == null || ports.Count == 0)
				return;
			var bytes = new byte[ports.Count * 3];
			for (int i = 0; i < ports.Count; i++)
			{
				if (ports[i] is not JArray rgb || rgb.Count < 3)
					return;
				for (int c = 0; c < 3; c++)
				{
					if (rgb[c].Type != JTokenType.Integer && rgb[c].Type != JTokenType.Float)
						return;
					int v = rgb[c].Value<int>();
					if (v < 0 || v > 255)
						return;
					bytes[i * 3 + c] = (byte)v;
				}
			}
			_ports = bytes;
		}

		static bool ApplySleep(JObject sleep)
		{
			JToken flag = sleep?["complete"];
			if (flag == null || flag.Type != JTokenType.Boolean || !flag.Value<bool>())
				return false;

			foreach (string key in new[] { "life", "fadeTicks", "texGroup", "texPose", "texPalette",
				"startFirst", "startStep", "startCount", "loopFirst", "loopPeriod", "loopStep", "loopCount",
				"kind", "prim", "env", "mat", "alphaCompare" })
			{
				JToken value = sleep[key];
				if (value == null || value.Type != JTokenType.Integer || value.Value<double>() < 0
				    || value.Value<double>() > (key is "kind" or "prim" or "env" or "mat" or "alphaCompare" ? uint.MaxValue : int.MaxValue))
					return false;
			}
			var recipe = new NpcSleepFx.SleepRecipe
			{
				Life = Int(sleep, "life"),
				FadeTicks = Int(sleep, "fadeTicks"),
				TexGroup = Int(sleep, "texGroup"),
				TexPose = Int(sleep, "texPose"),
				TexPalette = Int(sleep, "texPalette"),
				StartFirst = Int(sleep, "startFirst"),
				StartStep = Int(sleep, "startStep"),
				StartCount = Int(sleep, "startCount"),
				LoopFirst = Int(sleep, "loopFirst"),
				LoopPeriod = Int(sleep, "loopPeriod"),
				LoopStep = Int(sleep, "loopStep"),
				LoopCount = Int(sleep, "loopCount"),
				Kind = UInt(sleep, "kind"),
				Prim = UInt(sleep, "prim"),
				Env = UInt(sleep, "env"),
				Mat = UInt(sleep, "mat"),
				AlphaCompare = UInt(sleep, "alphaCompare"),
			};
			if (!Num(sleep, "rise", out recipe.Rise) || !Num(sleep, "spin", out recipe.Spin)
			    || !Num(sleep, "spreadStart", out recipe.SpreadStart) || !Num(sleep, "spreadPerRise", out recipe.SpreadPerRise)
			    || !Num(sleep, "sizeStart", out recipe.SizeStart) || !Num(sleep, "sizeEnd", out recipe.SizeEnd)
			    || !Num(sleep, "startX", out recipe.StartX) || !Num(sleep, "startY", out recipe.StartY)
			    || !Num(sleep, "loopX", out recipe.LoopX) || !Num(sleep, "loopY", out recipe.LoopY))
				return false;
			return NpcSleepFx.TryApply(recipe);
		}

		static int Int(JObject o, string name)
		{
			JToken t = o[name];
			if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
				return 0;
			return t.Value<int>();
		}

		static uint UInt(JObject o, string name)
		{
			JToken t = o[name];
			if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
				return 0;
			long v = t.Value<long>();
			return v < 0 || v > uint.MaxValue ? 0u : (uint)v;
		}

		static bool Num(JObject o, string name, out float value)
		{
			value = 0f;
			JToken t = o?[name];
			if (t == null || (t.Type != JTokenType.Float && t.Type != JTokenType.Integer))
				return false;
			double d = t.Value<double>();
			if (!double.IsFinite(d))
				return false;
			value = (float)d;
			return float.IsFinite(value);
		}
	}
}
