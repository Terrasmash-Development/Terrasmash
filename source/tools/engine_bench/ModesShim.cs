// SPDX-License-Identifier: GPL-3.0-or-later
// agent:integrator (wave 1) -- the bench links Common/Engine/EngineSession.cs, whose Spawn now calls
// MeleeModes.BeforeCreateFighters (docs/DAMAGE_MODES.md H1). The real MeleeModes (Common/Modes) is Terraria-side and is not
// compiled here; this no-op keeps the bench building and measuring the engine as before (no damage-mode rules sent).
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Modes
{
	internal static class MeleeModes
	{
		public static int BeforeCreateFighters(CollisionMesh mesh) => 0;
	}
}
