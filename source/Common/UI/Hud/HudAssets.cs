// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>
	/// The HUD's pictures and numbers, converted from the user's OWN IfAll file by tools/hud_convert into a private folder
	/// outside the mod (the data-root hud folder when the config is empty): PNGs under "pics\" whose relative path is the key the painter asks for
	/// ("num/d7", "mark/12", "stock/icon/8_8"...), and hud_layout.json. Nothing here is packed in the .tmod.
	///
	/// A missing folder, a missing or damaged picture, or a missing or damaged hud_layout.json never stops the game: the
	/// PNGs are checked and decoded by the select screen's strict managed decoder (<see cref="CssPng"/>, no native decoder
	/// sees them) on a worker thread, a file that is not a well-formed picture is skipped (its stand-in is drawn), and a
	/// layout that does not validate is replaced by <see cref="HudLayout.Default"/>. Textures are made on the game thread
	/// (<see cref="TryComplete"/>); the decoded copies are dropped after the upload. The alpha is premultiplied.
	/// </summary>
	public sealed class HudAssets : IDisposable
	{
		public const string PicturesFolder = "pics";
		public const string LayoutFile = "hud_layout.json";

		/// <summary>At most this many files are read (the converter writes 186).</summary>
		public const int MaxFiles = 1024;

		private sealed class Decoded
		{
			public string Key;
			public int W, H;
			public byte[] Rgba;
		}

		private sealed class Result
		{
			public readonly List<Decoded> Pictures = new();
			public readonly List<string> Refused = new();
			public HudLayout Layout;
			public string Error, LayoutWhy;
		}

		private readonly Dictionary<string, Texture2D> _tex = new(StringComparer.OrdinalIgnoreCase);
		private readonly object _gate = new();
		private Task<Result> _task;
		private bool _disposed;
		private int _bad;

		public string Dir { get; }
		public int Count => _tex.Count;

		/// <summary>The layout in use: the file's when it validated, else <see cref="HudLayout.Default"/>.</summary>
		public HudLayout Layout { get; private set; } = HudLayout.Default();

		public bool Completed { get; private set; }

		/// <summary>One line for client.log.</summary>
		public string Summary { get; private set; } = "not loaded";

		public IReadOnlyList<string> Refused { get; private set; } = Array.Empty<string>();

		public HudAssets(string dir)
		{
			Dir = dir;
		}

		/// <summary>Starts decoding on a worker thread (once). Never throws.</summary>
		public void BeginLoad()
		{
			lock (_gate)
			{
				if (_task == null && !Completed && !_disposed)
					_task = Task.Run(Decode);
			}
		}

		private Result Decode()
		{
			var r = new Result();
			try
			{
				string pics = string.IsNullOrWhiteSpace(Dir) ? null : Path.Combine(Dir, PicturesFolder);
				if (pics != null && Directory.Exists(pics))
				{
					string[] files = Directory.GetFiles(pics, "*.png", SearchOption.AllDirectories);
					Array.Sort(files, StringComparer.OrdinalIgnoreCase);
					int n = 0;
					foreach (string file in files)
					{
						if (++n > MaxFiles)
						{
							r.Refused.Add($"{files.Length - MaxFiles} more files ignored (limit {MaxFiles})");
							break;
						}
						string key = Path.GetRelativePath(pics, file).Replace(Path.DirectorySeparatorChar, '/');
						key = key[..^4];
						if (!CssPng.TryDecodeFile(file, out int w, out int h, out byte[] px, out string why))
						{
							r.Refused.Add($"{key}: {why}");
							continue;
						}
						for (int i = 0; i < px.Length; i += 4)
						{
							int a = px[i + 3];
							if (a == 255)
								continue;
							px[i] = (byte)(px[i] * a / 255);
							px[i + 1] = (byte)(px[i + 1] * a / 255);
							px[i + 2] = (byte)(px[i + 2] * a / 255);
						}
						r.Pictures.Add(new Decoded { Key = key, W = w, H = h, Rgba = px });
					}
				}
			}
			catch (Exception e)
			{
				r.Error = $"{e.GetType().Name}: {e.Message}";
			}
			try
			{
				string layout = string.IsNullOrWhiteSpace(Dir) ? null : Path.Combine(Dir, LayoutFile);
				if (layout == null || !File.Exists(layout))
					r.LayoutWhy = "missing";
				else if (new FileInfo(layout).Length > 32 * 1024 * 1024)
					r.LayoutWhy = "too large";
				else
				{
					r.Layout = HudLayout.Parse(File.ReadAllText(layout), out string why);
					r.LayoutWhy = why;
				}
			}
			catch (Exception e)
			{
				r.Layout = null;
				r.LayoutWhy = $"{e.GetType().Name}: {e.Message}";
			}
			return r;
		}

		/// <summary>On the game thread: makes the textures once the worker is done. True when complete (even if empty).</summary>
		public bool TryComplete(GraphicsDevice gd)
		{
			if (Completed)
				return true;
			if (_disposed)
				return false;
			BeginLoad();
			Task<Result> task;
			lock (_gate)
				task = _task;
			if (task == null || !task.IsCompleted)
				return false;
			Result r = task.Result;
			foreach (Decoded d in r.Pictures)
			{
				try
				{
					var t = new Texture2D(gd, d.W, d.H);
					t.SetData(d.Rgba, 0, d.W * d.H * 4);
					_tex[d.Key] = t;
				}
				catch (Exception)
				{
					_bad++;
				}
				d.Rgba = null;
			}
			r.Pictures.Clear();
			Layout = r.Layout ?? HudLayout.Default();
			Refused = r.Refused.Count > 20 ? r.Refused.GetRange(0, 20) : r.Refused;
			lock (_gate)
			{
				Completed = true;
				_task = null;
			}
			string bad = r.Refused.Count + _bad > 0 ? $" ({r.Refused.Count + _bad} refused or unreadable: stand-ins for those)" : "";
			string lay = r.Layout != null ? $"layout {LayoutFile} ({Layout.Source})" : $"{LayoutFile} {r.LayoutWhy}: built-in numbers";
			Summary = r.Error != null
				? $"HUD pictures at {Dir}: could not be read ({r.Error}); {_tex.Count} pictures{bad}; {lay}"
				: _tex.Count == 0
					? $"no HUD pictures at {(string.IsNullOrWhiteSpace(Dir) ? "(no folder set)" : Path.Combine(Dir, PicturesFolder))}{bad}: stand-ins are drawn (run tools/hud_convert on your own IfAll.usd); {lay}"
					: $"{_tex.Count} HUD pictures from {Path.Combine(Dir, PicturesFolder)}{bad}; {lay}";
			return true;
		}

		/// <summary>Everything now on the calling thread (tests).</summary>
		public void Load(GraphicsDevice gd)
		{
			BeginLoad();
			Task<Result> task;
			lock (_gate)
				task = _task;
			try
			{
				task?.Wait();
			}
			catch (Exception)
			{
				// Decode catches everything itself.
			}
			TryComplete(gd);
		}

		public Texture2D Get(string key) => key != null && _tex.TryGetValue(key, out Texture2D t) && !t.IsDisposed ? t : null;

		/// <summary>
		/// Takes a texture out of the device's sampler slots before it is disposed: a SpriteBatch leaves its last texture
		/// bound, and FNA3D read the freed one on the next render-target change (an AccessViolationException in the offscreen
		/// tests, after a stand-in frame whose last texture was the canvas' pixel).
		/// </summary>
		public static void Unbind(Texture2D t)
		{
			try
			{
				GraphicsDevice gd = t?.GraphicsDevice;
				if (gd == null || t.IsDisposed)
					return;
				for (int i = 0; i < 16; i++)
					if (gd.Textures[i] == t)
						gd.Textures[i] = null;
			}
			catch (Exception)
			{
				// best effort
			}
		}

		public void Dispose()
		{
			lock (_gate)
			{
				_disposed = true;
				_task = null;
			}
			foreach (Texture2D t in _tex.Values)
			{
				Unbind(t);
				t.Dispose();
			}
			_tex.Clear();
		}
	}
}
