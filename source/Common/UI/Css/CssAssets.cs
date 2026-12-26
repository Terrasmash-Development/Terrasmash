// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using Newtonsoft.Json.Linq;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// The screen's pictures, converted from the user's OWN disc by tools/css_convert into a private folder outside the
	/// mod (the data-root css folder when the config is empty): PNGs under "screen\" whose relative path is the key the painter asks for
	/// ("bg", "panel/0/human", "count/ready/40"...), and css_layout.json (measured numbers: the countdown's frame counts,
	/// and where each cropped picture sits in its box). Nothing here is packed in the .tmod. A missing folder or file only
	/// means the stand-ins are drawn.
	///
	/// The PNGs are checked and decoded in C# by <see cref="CssPng"/> on a worker thread (<see cref="BeginLoad"/>, started
	/// at world entry); no native image decoder ever sees them (verification N-1: FNA's TextureDataFromStreamEXT could kill
	/// the process on a damaged file). A file that is not a well-formed picture is skipped and its stand-in is drawn. The
	/// alpha is premultiplied there too. The textures are made on the game thread (<see cref="TryComplete"/>), which is
	/// then only an upload; after it the decoded copies are dropped (verification N-4: ~97 MB stayed in memory).
	/// </summary>
	public sealed class CssAssets : IDisposable
	{
		public const string ScreenFolder = "screen";
		public const string LayoutFile = "css_layout.json";

		/// <summary>At most this many files are read from the folder (the converter writes 193).</summary>
		public const int MaxFiles = 2048;

		private sealed class DecodedPicture
		{
			public string Key;
			public int W, H;
			public byte[] Rgba;
		}

		private sealed class DecodeResult
		{
			public readonly List<DecodedPicture> Pictures = new();
			public readonly List<string> Refused = new();
			public JObject Layout;
			public readonly Dictionary<string, (float X, float Y, float W, float H)> Crops = new(StringComparer.OrdinalIgnoreCase);
			public string Error, LayoutError;
		}

		private readonly Dictionary<string, Texture2D> _tex = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>Where each saved (cropped) picture sits in its nominal box, as fractions: x, y, w, h.</summary>
		private readonly Dictionary<string, (float X, float Y, float W, float H)> _crop = new(StringComparer.OrdinalIgnoreCase);

		private readonly string _filesDir;
		private readonly object _gate = new();
		private Task<DecodeResult> _decode;
		private bool _disposed;
		private int _bad;

		public string Dir { get; }
		public int Count => _tex.Count;
		public JObject Layout { get; private set; }

		/// <summary>One line for client.log about what was found.</summary>
		public string Summary { get; private set; }

		/// <summary>The files that were refused, with the reason (first 20), for the log.</summary>
		public IReadOnlyList<string> Refused { get; private set; } = Array.Empty<string>();

		/// <summary>True once the textures exist (or it is known there are none).</summary>
		public bool Completed { get; private set; }

		/// <summary>True once the worker thread finished decoding (and stays true after the upload).</summary>
		public bool Decoded
		{
			get
			{
				lock (_gate)
					return Completed || (_decode != null && _decode.IsCompleted);
			}
		}

		/// <summary>Bytes of decoded pictures still held in memory (0 once uploaded: N-4).</summary>
		public long HeldDecodedBytes
		{
			get
			{
				Task<DecodeResult> t;
				lock (_gate)
					t = _decode;
				if (t == null || !t.IsCompleted)
					return 0;
				long n = 0;
				foreach (DecodedPicture d in t.Result.Pictures)
					n += d.Rgba?.LongLength ?? 0;
				return n;
			}
		}

		public CssAssets(string dir, string filesDir = null)
		{
			Dir = dir;
			_filesDir = filesDir ?? (string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(Path.GetDirectoryName(dir), "files"));
		}

		/// <summary>Starts decoding on a worker thread (once). Never throws.</summary>
		public void BeginLoad()
		{
			lock (_gate)
			{
				if (_decode == null && !Completed && !_disposed)
					_decode = Task.Run(DecodeAll);
			}
		}

		private DecodeResult DecodeAll()
		{
			var r = new DecodeResult();
			CssCostume.LoadGameWatchPalette(_filesDir);
			string screen = string.IsNullOrWhiteSpace(Dir) ? null : Path.Combine(Dir, ScreenFolder);
			try
			{
				if (screen != null && Directory.Exists(screen))
				{
					string[] files = Directory.GetFiles(screen, "*.png", SearchOption.AllDirectories);
					Array.Sort(files, StringComparer.OrdinalIgnoreCase);
					int n = 0;
					foreach (string file in files)
					{
						if (++n > MaxFiles)
						{
							r.Refused.Add($"{files.Length - MaxFiles} more files ignored (limit {MaxFiles})");
							break;
						}
						string key = Path.GetRelativePath(screen, file).Replace(Path.DirectorySeparatorChar, '/');
						key = key[..^4];
						if (!CssPng.TryDecodeFile(file, out int w, out int h, out byte[] px, out string why))
						{
							r.Refused.Add($"{key}: {why}");
							continue;
						}
						// Generate G&W's four tint variants from the one portrait file, before premultiplication.
                        if (key.StartsWith("portrait/", StringComparison.OrdinalIgnoreCase))
                        {
                            int gwCell = Array.FindIndex(CssGrid.Cells, c => c.Roster == "GAMEANDWATCH");
                            if (key == "portrait/" + gwCell)
                                for (int costume = 1; costume < CssCostume.Count(3); costume++)
                                {
                                    byte[] variant = CssCostume.GameWatchPortrait(px, costume);
                                    Premultiply(variant);
                                    r.Pictures.Add(new DecodedPicture { Key = key + "/" + costume, W = w, H = h, Rgba = variant });
                                }
                            else if (key.StartsWith("portrait/" + gwCell + "/", StringComparison.OrdinalIgnoreCase))
                                continue; // These share Nr.dat: use the palette-generated variants above.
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
						r.Pictures.Add(new DecodedPicture { Key = key, W = w, H = h, Rgba = px });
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
				if (layout != null && File.Exists(layout) && new FileInfo(layout).Length < 16 * 1024 * 1024)
				{
					r.Layout = JObject.Parse(File.ReadAllText(layout));
					if (r.Layout["crops"] is JObject crops)
						foreach (JProperty p in crops.Properties())
							if (p.Value is JArray a && a.Count == 6 && Num(a[0], out float cx) && Num(a[1], out float cy) && Num(a[2], out float cw)
							    && Num(a[3], out float ch) && Num(a[4], out float fw) && Num(a[5], out float fh) && fw > 0 && fh > 0)
								r.Crops[p.Name] = (cx / fw, cy / fh, cw / fw, ch / fh);
				}
			}
			catch (Exception e)
			{
				r.Layout = null;
				r.Crops.Clear();
				r.LayoutError = $"{e.GetType().Name}: {e.Message}";
			}
			// The Terrarian's cell in Melee's look, out of the background's own frame, plate, band and letters.
			DecodedPicture bg = r.Pictures.Find(p => p.Key == "bg");
			if (bg != null)
			{
				byte[] panelPx = CssTerrarianCell.ComposePanel();
				Premultiply(panelPx);
				r.Pictures.Add(new DecodedPicture { Key = CssTerrarianCell.PanelKey, W = CssTerrarianCell.PanelWidth, H = CssTerrarianCell.PanelHeight, Rgba = panelPx });
				if (CssTerrarianCell.TryCompose(bg.Rgba, bg.W, bg.H, out byte[] cellPx))
				{
					Premultiply(cellPx);
					r.Pictures.Add(new DecodedPicture { Key = CssTerrarianCell.Key, W = CssTerrarianCell.Width, H = CssTerrarianCell.Height, Rgba = cellPx });
				}
				else
					r.Refused.Add("the Terrarian's cell could not be composed from this background: its stand-in is drawn");
			}
			// Melee's own labels come out of the converter in Melee's label colours (black letters, outline in its label material's 0.6
			// gray). Every menu label is drawn from a white base and tinted by the painter with one ink (ModeMenuPainter.LabelIdle /
			// LabelSelected, both Melee's gray). The label composed below comes with its white base already, so it is added after this.
			foreach (DecodedPicture p in r.Pictures)
				if (p.Key.StartsWith("menu/label/", StringComparison.Ordinal)) CssMenuLabel.ToWhiteBase(p.Rgba, ModeMenuPainter.LabelGrayLevel);
            // Compose at load time, using the original menu label bank even with an older converted screen folder. An older
            // converter's menu/label/terrasmash (TERRASMASH in capitals) is dropped first, so a failed composition shows the text.
            r.Pictures.RemoveAll(p => p.Key == "menu/label/terrasmash");
            if (_filesDir != null && CssMenuLabel.TryCompose(_filesDir, out int labelW, out int labelH, out byte[] label, out var labelCrop, out string labelWhy))
            {
                Premultiply(label);
                r.Pictures.Add(new DecodedPicture { Key = "menu/label/terrasmash", W = labelW, H = labelH, Rgba = label });
                r.Crops["menu/label/terrasmash"] = labelCrop;   // the texture placed in the label frame like Melee's own labels
            }
            else if (_filesDir != null) r.Refused.Add("menu label could not be composed from the disc files");
            // Boss Rush v2: the Boss Rush row and its screen's words in Melee's own letters too (the same composition); a word the
            // bank cannot spell (see CssMenuLabel.SourceLabels) is left out and the painter draws its text.
            if (_filesDir != null)
                foreach (var (key, word) in global::MeleeTerraria.Common.BossRush.BossRushMenu.ComposedWords)
                    if (CssMenuLabel.TryComposeWord(_filesDir, word, out int ww, out int wh, out byte[] wpx, out var wcrop, out string wordWhy))
                    {
                        Premultiply(wpx);
                        r.Pictures.Add(new DecodedPicture { Key = key, W = ww, H = wh, Rgba = wpx });
                        r.Crops[key] = wcrop;
                    }
                    else r.Refused.Add($"menu word \"{word}\" could not be composed in Melee's letters ({wordWhy}): its text is drawn");   // br-music-font: said in the log, not silent
            // controllers-screen: the mode menu's own composed rows ("Controllers"), the same way
            if (_filesDir != null)
                foreach (var (key, word) in ModeMenuSession.ComposedWords)
                    if (CssMenuLabel.TryComposeWord(_filesDir, word, out int ww, out int wh, out byte[] wpx, out var wcrop, out string wordWhy))
                    {
                        Premultiply(wpx);
                        r.Pictures.Add(new DecodedPicture { Key = key, W = ww, H = wh, Rgba = wpx });
                        r.Crops[key] = wcrop;
                    }
                    else r.Refused.Add($"menu word \"{word}\" could not be composed in Melee's letters ({wordWhy}): its text is drawn");
            // The generated variants have the same crop as the one source portrait.
            int cell = Array.FindIndex(CssGrid.Cells, c => c.Roster == "GAMEANDWATCH");
            if (r.Crops.TryGetValue("portrait/" + cell, out var crop))
                for (int costume = 1; costume < 4; costume++) r.Crops["portrait/" + cell + "/" + costume] = crop;
            return r;
        }
        private static void Premultiply(byte[] px)
        {
            for (int i = 0; i < px.Length; i += 4)
            { int a = px[i + 3]; px[i] = (byte)(px[i] * a / 255); px[i + 1] = (byte)(px[i + 1] * a / 255); px[i + 2] = (byte)(px[i + 2] * a / 255); }
        }

		private static bool Num(JToken t, out float v)
		{
			v = 0f;
			if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
				return false;
			v = t.Value<float>();
			return float.IsFinite(v);
		}

		/// <summary>On the game thread: makes the textures once the worker is done. True when complete (even if empty).</summary>
		public bool TryComplete(GraphicsDevice gd)
		{
			if (Completed)
				return true;
			if (_disposed)
				return false;
			BeginLoad();
			Task<DecodeResult> task;
			lock (_gate)
				task = _decode;
			if (task == null || !task.IsCompleted)
				return false;
			DecodeResult r = task.Result;
			foreach (DecodedPicture d in r.Pictures)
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
				d.Rgba = null;                                   // the GPU has it now (N-4)
			}
			r.Pictures.Clear();
			foreach (var kv in r.Crops)
				_crop[kv.Key] = kv.Value;
			Layout = r.Layout;
			Refused = r.Refused.Count > 20 ? r.Refused.GetRange(0, 20) : r.Refused;
			int refused = r.Refused.Count;
			lock (_gate)
			{
				Completed = true;
				_decode = null;                                  // nothing of the decode stays referenced
			}
			string screen = string.IsNullOrWhiteSpace(Dir) ? null : Path.Combine(Dir, ScreenFolder);
			string bad = refused + _bad > 0 ? $" ({refused + _bad} refused or unreadable: stand-ins for those)" : "";
			string layoutNote = r.LayoutError != null ? $"; {LayoutFile} unreadable ({r.LayoutError}): default numbers" : Layout != null ? ", layout " + LayoutFile : "";
			Summary = r.Error != null
				? $"converted screen assets at {Dir}: could not be read ({r.Error}); {_tex.Count} pictures{bad}{layoutNote}"
				: _tex.Count == 0
					? $"no usable converted screen pictures at {screen ?? "(no folder set)"}{bad}: stand-ins are drawn (run tools/css_convert to make them from your disc){layoutNote}"
					: $"{_tex.Count} converted screen pictures from {screen}{bad}{layoutNote}";
			return true;
		}

		/// <summary>Everything now, on the calling (game) thread: starts the worker if needed, waits for it, uploads.</summary>
		public void Load(GraphicsDevice gd)
		{
			BeginLoad();
			Task<DecodeResult> task;
			lock (_gate)
				task = _decode;
			try
			{
				task?.Wait();
			}
			catch (Exception)
			{
				// DecodeAll catches everything itself.
			}
			TryComplete(gd);
		}

		public Texture2D Get(string key) => key != null && _tex.TryGetValue(key, out Texture2D t) && !t.IsDisposed ? t : null;

		/// <summary>
		/// The picture and the part of its nominal box it covers (the converter saves pictures cropped to their visible
		/// pixels): draw it at x + X * w, y + Y * h, size W * w by H * h. (0, 0, 1, 1) when it was not cropped.
		/// </summary>
		public Texture2D Get(string key, out (float X, float Y, float W, float H) crop)
		{
			Texture2D t = Get(key);
			crop = t != null && _crop.TryGetValue(key, out var c) ? c : (0f, 0f, 1f, 1f);
			return t;
		}

		/// <summary>An integer from the layout file ("countdown.ready_frames"...), or the fallback.</summary>
		public int LayoutInt(string path, int fallback)
		{
			try
			{
				JToken tok = Layout?.SelectToken(path);
				return tok != null && tok.Type == JTokenType.Integer ? tok.Value<int>() : fallback;
			}
			catch (Exception)
			{
				return fallback;
			}
		}

		public void Dispose()
		{
			lock (_gate)
			{
				_disposed = true;
				_decode = null;
			}
			foreach (Texture2D t in _tex.Values)
				t.Dispose();
			_tex.Clear();
			_crop.Clear();
		}
	}
}
