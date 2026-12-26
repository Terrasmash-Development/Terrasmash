// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Terrasmash;

// Final Destination for the suites: read from the player's own converted files when TERRASMASH_TEST_DATA is set,
// else the mod's own no-data stand-in (checks that need the real stage then report TEST SKIP).
static class TestShapes
{
	public static FinalDestinationShape FinalDestination()
	{
		string path = Path.Combine(TestData.Folder("files"), FinalDestinationShape.FinalDestinationFile);
		return File.Exists(path) ? FinalDestinationShape.FromFile(path, out _) : FinalDestinationShape.BuiltIn();
	}
}
