// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Fighters
{
	/// <summary>
	/// One playable fighter. Stats here are Melee's own attribute values -- weight drives
	/// the knockback formula directly, so keeping them honest is what makes a character
	/// feel like itself.
	/// </summary>
	public abstract class Fighter
	{
		public abstract string InternalName { get; }
		public abstract string DisplayName { get; }

		/// <summary>Movement attributes dumped from this fighter's PlXx.dat.</summary>
		public abstract FighterAttributes Attributes { get; }

		/// <summary>Melee weight. Jigglypuff 60, Fox 75, Marth 87, Falcon 104, Bowser 117.</summary>
		public abstract float Weight { get; }

		/// <summary>Terminal falling speed. Fox 2.8, Falco 3.1, Marth 2.0, Jigglypuff 1.3.</summary>
		public abstract float FallSpeed { get; }

		/// <summary>Max ground run speed.</summary>
		public abstract float RunSpeed { get; }

		/// <summary>Initial jump velocity.</summary>
		public abstract float JumpForce { get; }

		/// <summary>Midair jumps available (most characters 1, Jigglypuff 5).</summary>
		public virtual int AirJumps => 1;

		/// <summary>
		/// Rendered animation sheets, keyed by Melee action name. Generated from the
		/// converter's frames.json -- see tools/gen_clips.py.
		/// </summary>
		public abstract IReadOnlyDictionary<string, AnimClip> Clips { get; }

		/// <summary>Folder the sheets live in. One PNG per Melee action.</summary>
		public virtual string SheetDir => $"MeleeTerraria/Assets/Fighters/{InternalName}";

		public string SheetPath(string clip) => $"{SheetDir}/{clip}";

		public bool HasClip(string clip) => clip != null && Clips.ContainsKey(clip);

		/// <summary>
		/// The clip itself, or the idle clip when that action was never rendered. Falling
		/// back rather than throwing is what lets a fighter ship with a partial sheet set.
		/// </summary>
		public AnimClip Clip(string name)
		{
			if (name != null && Clips.TryGetValue(name, out AnimClip c)) return c;
			if (Clips.TryGetValue(MeleeAnimMap.Idle, out AnimClip idle)) return idle;
			return new AnimClip(MeleeAnimMap.Idle, 1, 1);
		}

		public virtual int FrameWidth => Physics.MeleeUnits.CellWidth;
		public virtual int FrameHeight => Physics.MeleeUnits.CellHeight;

		/// <summary>
		/// Empty pixels under the feet inside each cell.
		///
		/// MEASURED, not chosen. The renderer aims to put the standing foot line a fixed
		/// distance from the bottom, and after four passes it lands within a few pixels
		/// rather than exactly -- which shows up in game as the fighter hovering just
		/// above the ground. Rather than keep chasing it through the Blender camera,
		/// the value is read back off the packed sheets (tools/measure_foot.py) and set
		/// here. Re-measure after any change to the render pipeline.
		/// </summary>
		public virtual float FootPadding => 8f;

		/// <summary>
		/// Which way the rendered sprite faces.
		///
		/// The render camera sits on +X looking back along it, and Melee's models stand
		/// with their side to it facing -X, so every sheet comes out facing LEFT. The
		/// draw layer assumed right, which flipped the sprite the wrong way: walking
		/// forward looked like walking backwards. Terraria has the same convention for
		/// NPCs, for the same kind of reason.
		/// </summary>
		public virtual bool SheetFacesLeft => true;

		/// <summary>Path to the portrait shown on the select screen.</summary>
		public virtual string PortraitPath => $"MeleeTerraria/Assets/Portraits/{InternalName}";
	}
}
