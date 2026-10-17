// SPDX-License-Identifier: GPL-3.0-or-later
// agent:integrator-B (wave 1, phase B) -- the bench links Common/Engine/EngineSession.cs, whose Spawn now also calls
// MeleeCameraSystem.BeforeCreateFighters (docs/RENDER_BUGS.md "Enganches ajenos", C1). The real MeleeCameraSystem
// (Common/Camera) is Terraria-side (a ModSystem) and is not compiled here; this no-op keeps the bench building and measuring
// the engine as before (no stage camera block sent: the bench runs without the match camera, as it always did).
namespace MeleeTerraria.Common.Camera
{
	internal static class MeleeCameraSystem
	{
		public static void BeforeCreateFighters() { }
	}
}
