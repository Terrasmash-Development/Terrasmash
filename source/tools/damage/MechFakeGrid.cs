// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.Mechanisms;

// traps-switches: a 200 x 200 tile world for the mechanism suites (mechreach, mechmultitile). Out of it reads default (not in the world).
sealed class FakeGrid : IMechanismGrid
{
	public int Width = 200, Height = 200;
	public readonly Dictionary<(int, int), MechanismTile> Tiles = new();

	public MechanismTile Read(int x, int y)
	{
		if (x < 0 || y < 0 || x >= Width || y >= Height)
			return default;
		return Tiles.TryGetValue((x, y), out MechanismTile t) ? t : new MechanismTile { InWorld = true };
	}

	public void Put(int x, int y, int type, int fx = 0, int fy = 0) => Tiles[(x, y)] = new MechanismTile { InWorld = true, Active = true, Type = type, FrameX = fx, FrameY = fy };

	public void Solid(int x, int y) => Tiles[(x, y)] = new MechanismTile { InWorld = true, Active = true, Type = 1, Blocks = true };

	public void Platform(int x, int y) => Tiles[(x, y)] = new MechanismTile { InWorld = true, Active = true, Type = 19, Blocks = false };

	/// <summary>A 2 x 2 lever or detonator with its origin at (x, y); on = the frames shifted by 36.</summary>
	public void Big(int x, int y, int type, bool on = false)
	{
		int b = on ? 36 : 0;
		Put(x, y, type, b, 0); Put(x + 1, y, type, b + 18, 0);
		Put(x, y + 1, type, b, 18); Put(x + 1, y + 1, type, b + 18, 18);
	}
}
