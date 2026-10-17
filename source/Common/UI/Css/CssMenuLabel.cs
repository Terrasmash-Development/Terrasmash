// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using MeleeTerraria.Common.Configs;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeleeTerraria.Common.UI.Css
{
    /// <summary>Bounded reads of the user's HSD archive. Offsets are file-relative data pointers, never native pointers.</summary>
    internal sealed class CssDiscArchive
    {
        private readonly byte[] _data;
        private readonly int _size;
        private readonly Dictionary<string, int> _roots = new();
        public CssDiscArchive(string path)
        {
            var info = new FileInfo(path);
            if (info.Length < 32 || info.Length > 32 * 1024 * 1024) throw new InvalidDataException("Invalid archive size");
            _data = File.ReadAllBytes(path);
            _size = checked((int)Header(4));
            int relocs = checked((int)Header(8)), roots = checked((int)Header(12)), externs = checked((int)Header(16));
            if (Header(0) != _data.Length || _size < 1 || _size > _data.Length - 32 || relocs > _size / 4 || roots > 4096 || externs > 4096)
                throw new InvalidDataException("Invalid archive header");
            int table = checked(32 + _size + relocs * 4), strings = checked(table + (roots + externs) * 8);
            if (strings > _data.Length) throw new InvalidDataException("Truncated archive roots");
            for (int i = 0; i < roots; i++)
            {
                int p = checked((int)Header(table + i * 8)), name = checked(strings + (int)Header(table + i * 8 + 4));
                Check(p, 4);
                if (name < strings || name >= _data.Length) throw new InvalidDataException("Invalid archive name");
                int end = name;
                while (end < _data.Length && end - name < 256 && _data[end] != 0) end++;
                if (end == _data.Length || end - name >= 256) throw new InvalidDataException("Invalid archive name length");
                _roots[Encoding.ASCII.GetString(_data, name, end - name)] = p;
            }
        }
        private uint Header(int at)
        {
            if (at < 0 || at > _data.Length - 4) throw new InvalidDataException("Truncated archive word");
            return (uint)(_data[at] << 24 | _data[at + 1] << 16 | _data[at + 2] << 8 | _data[at + 3]);
        }
        private void Check(int at, int count)
        {
            if (at < 0 || count < 0 || at > _size - count) throw new InvalidDataException("Archive pointer outside data");
        }
        public int Root(string name) => _roots.TryGetValue(name, out int p) ? p : throw new InvalidDataException("Missing archive root: " + name);
        public int Word(int at) { Check(at, 4); return checked((int)Header(at + 32)); }
        public int Half(int at) { Check(at, 2); return _data[at + 32] << 8 | _data[at + 33]; }
        public byte Byte(int at) { Check(at, 1); return _data[at + 32]; }
        public byte[] Bytes(int at, int count) { Check(at, count); var b = new byte[count]; Array.Copy(_data, at + 32, b, 0, count); return b; }
    }

    /// <summary>Runtime composition from MnMaAll's own white outlined label images (GlyphCutter's core-column pattern).
    /// No images are written to the mod or the user's files. All output is straight RGBA until CssAssets premultiplies it.</summary>
    public static class CssMenuLabel
    {
        /// <summary>The composed menu word, in Melee's label case (capital T, the rest lowercase, like "Melee" or "Custom Rules").</summary>
        public const string Word = "Terrasmash";

        /// <summary>
        /// Where a label texture lands in the label frame css_convert measured (css_geometry.json "label_frame").
        /// Frame x = FrameX0 + FrameSx * texel x, frame y = FrameY0 + FrameSy * texel y.
        /// All six are 0 when that crop was not measured, and <see cref="TryCompose"/> then returns false so the menu uses text.
        /// </summary>
        public static float FrameW => LabelFrame.W;
        public static float FrameH => LabelFrame.H;
        public static float FrameX0 => LabelFrame.X0;
        public static float FrameSx => LabelFrame.Sx;
        public static float FrameY0 => LabelFrame.Y0;
        public static float FrameSy => LabelFrame.Sy;

        /// <summary>A letter cut from a label: its pixels relative to its core's left column, already on the common baseline.</summary>
        private sealed class Glyph
        {
            public int CoreW, Left, Right;   // core width; the columns of the source gap it keeps on each side
            public byte[] Src;
            public readonly List<(int X, int Y, int D2, int Offset)> Px = new();
        }

        /// <summary>
        /// Composes <see cref="Word"/> from the letters of Melee's own menu labels, in their texture space: same letter size,
        /// same baseline, same outline and spacing, centred like Melee's labels. <paramref name="crop"/> places the picture
        /// in the label frame like the converted labels (see <see cref="FrameX0"/>). Colours are those of Melee's label material
        /// with a white base: it draws a texel as tev0 * (1 - I) + konst * I; from texture animation frame 3 on its tracks set
        /// tev0 = 0.6 (16-18) and konst = 0 (12-14; the static register, 204,153,51, is overridden), MnMaAll MenMainCursor_Top
        /// joint 3, i.e. black letters (I = 1) with a gray outline (I = 0), as the converted labels measure. So a texel
        /// becomes 255 - I here, like the converted labels after <see cref="ToWhiteBase"/>, and the painter's gray ink finishes it.
        /// </summary>
        public static bool TryCompose(string filesDir, out int width, out int height, out byte[] rgba,
            out (float X, float Y, float W, float H) crop, out string why)
            => TryComposeWord(filesDir, Word, out width, out height, out rgba, out crop, out why);

        /// <summary>
        /// Boss Rush v2: the labels Melee's letters are cut from, at their natural width ("Melee" first: its baseline is the
        /// reference). Indices into MnMaAll's label bank, read from the user's own disc (the dump of 2026-10-15, 58 images).
        /// Melee squeezes its long labels (Regular Match, Tournament Melee, Special Melee, Custom Rules, Name Entry, Screen
        /// Display, Melee Records, Home-Run Contest, Multi-Man Melee, Stamina Mode, Super Sudden Death, Invisible Melee,
        /// Fixed-Camera Mode, Single-Button Mode), whose letters are narrower, so they are not used: the bank then has no
        /// K, Q, W, N, I, F, H (capitals), k, f, w, x, z and no digits but 1, and a word with one of them cannot be composed.
        /// </summary>
        public static readonly (int Index, string Text)[] SourceLabels =
        {
            (10, "Melee"), (2, "Trophies"), (8, "Stadium"), (54, "Bonus Records"), (19, "Rumble"), (15, "Gallery"), (30, "Classic"),
            (31, "Adventure"), (6, "Event Match"), (20, "Sound"), (29, "Special"), (16, "Lottery"), (26, "Archives"), (4, "Data"),
            (3, "Options"), (18, "Collection"), (9, "Training"), (35, "Target Test"), (41, "Camera Mode"), (44, "Giant Melee"),
            (45, "Tiny Melee"), (24, "Erase Data"), (25, "Snapshots"), (27, "Sound Test"), (32, "All-Star"), (56, "Lightning Melee"),
            (57, "Slo-Mo Melee"), (53, "VS. Records"), (55, "Misc. Records"), (0, "1-P Mode"),
        };

        private static readonly object _cacheGate = new();
        private static string _cacheDir;
        private static Dictionary<char, Glyph> _cacheGlyphs;
        private static int _cacheW, _cacheH;
        private static string _cacheWhy;

        /// <summary>The letters the bank can give (cached per folder): null with <paramref name="why"/> when the archive cannot be read.</summary>
        private static Dictionary<char, Glyph> Glyphs(string filesDir, out int w, out int h, out string why)
        {
            lock (_cacheGate)
            {
                if (string.Equals(_cacheDir, filesDir, StringComparison.OrdinalIgnoreCase))
                {
                    w = _cacheW; h = _cacheH; why = _cacheWhy;
                    return _cacheGlyphs;
                }
                _cacheDir = filesDir; _cacheGlyphs = null; _cacheW = _cacheH = 0; _cacheWhy = null;
                w = h = 0; why = null;
                try
                {
                    string usd = Path.Combine(filesDir, "MnMaAll.usd");
                    var dat = new CssDiscArchive(File.Exists(usd) ? usd : Path.Combine(filesDir, "MnMaAll.dat"));
                    int root = dat.Root("MenMainCursor_Top_matanim_joint"), bank = 0;
                    var seen = new HashSet<int>();
                    void Visit(int p)
                    {
                        if (p == 0 || !seen.Add(p)) return;
                        if (seen.Count > 256) throw new InvalidDataException("Menu joint limit");
                        int mat = dat.Word(p + 8), guard = 0;
                        while (mat != 0)
                        {
                            if (++guard > 256) throw new InvalidDataException("Menu material limit");
                            int tex = dat.Word(mat + 8), tg = 0;
                            while (tex != 0)
                            {
                                if (++tg > 64) throw new InvalidDataException("Menu texture limit");
                                // The label bank (as opposed to the two-image bar bank), in both language archives.
                                if (dat.Half(tex + 20) == 58) bank = dat.Word(tex + 12);
                                tex = dat.Word(tex);
                            }
                            mat = dat.Word(mat);
                        }
                        Visit(dat.Word(p)); Visit(dat.Word(p + 4));
                    }
                    Visit(root);
                    if (bank == 0) throw new InvalidDataException("Missing menu label image bank");
                    var glyphs = new Dictionary<char, Glyph>();
                    int baseline = -1;
                    foreach (var (index, text) in SourceLabels)
                    {
                        int image = dat.Word(bank + index * 4), iw = dat.Half(image + 4), ih = dat.Half(image + 6);
                        if (iw < 1 || iw > 512 || ih < 1 || ih > 128 || dat.Word(image + 8) != 2 || (w != 0 && (iw != w || ih != h)))
                        {
                            if (index == 10) throw new InvalidDataException("Unexpected menu label texture");
                            continue;   // a label of another layout (a different disc version): its letters are skipped
                        }
                        w = iw; h = ih;
                        try { Harvest(DecodeIa4(dat, dat.Word(image), w, h), w, h, text, glyphs, ref baseline); }
                        catch (InvalidDataException) { if (index == 10) throw; }   // one label that does not split as expected is skipped
                    }
                    _cacheGlyphs = glyphs; _cacheW = w; _cacheH = h;
                    return glyphs;
                }
                catch (Exception e)
                {
                    _cacheWhy = why = e.GetType().Name + ": " + e.Message;
                    return null;
                }
            }
        }

        /// <summary>True when every letter of <paramref name="word"/> (spaces aside) is in the bank of <paramref name="filesDir"/>.</summary>
        public static bool CanCompose(string filesDir, string word)
        {
            var glyphs = Glyphs(filesDir, out _, out _, out _);
            if (glyphs == null || string.IsNullOrEmpty(word)) return false;
            foreach (char ch in word) if (ch != ' ' && !glyphs.ContainsKey(ch)) return false;
            return true;
        }

        /// <summary>
        /// Composes any <paramref name="word"/> from Melee's own menu letters (the way <see cref="TryCompose"/> composes
        /// "Terrasmash"): same letter size, baseline, outline and spacing, centred like Melee's labels; a space is a gap of
        /// one letter's side. A word wider than the 176-texel label ("Boss Rush Rules" is about 210) is squeezed horizontally to fit,
        /// as Melee itself squeezes its long labels (Custom Rules, Tournament Melee ...): <see cref="SqueezeFactor"/>.
        /// False with <paramref name="why"/> when a letter is not in the bank or the word cannot be squeezed enough.
        /// </summary>
        public static bool TryComposeWord(string filesDir, string word, out int width, out int height, out byte[] rgba,
            out (float X, float Y, float W, float H) crop, out string why)
        {
            width = height = 0; rgba = null; crop = (0f, 0f, 1f, 1f);
            if (!(FrameW > 0f) || !(FrameH > 0f))
            {
                why = "label frame crop is missing (run Setup-Terrasmash.bat)";
                return false;
            }
            try
            {
                var glyphs = Glyphs(filesDir, out int w, out int h, out why);
                if (glyphs == null) return false;
                if (string.IsNullOrWhiteSpace(word)) throw new InvalidDataException("Empty menu word");
                foreach (char ch in word) if (ch != ' ' && !glyphs.ContainsKey(ch)) throw new InvalidDataException("Missing menu glyph: " + ch);
                const int SpaceGap = 6;
                var pen = new int[word.Length];
                int x = 0, minX = int.MaxValue, maxX = int.MinValue;
                for (int i = 0; i < word.Length; i++)
                {
                    if (word[i] == ' ') { pen[i] = x; x += SpaceGap; continue; }
                    Glyph g = glyphs[word[i]];
                    if (i > 0) x += g.Left;
                    pen[i] = x;
                    foreach (var p in g.Px) { minX = Math.Min(minX, x + p.X); maxX = Math.Max(maxX, x + p.X); }
                    x += g.CoreW + g.Right;
                }
                int span = maxX - minX + 1;
                float squeeze = SqueezeFactor(span, w);
                if (squeeze <= 0f) throw new InvalidDataException("Menu word wider than a label texture even squeezed");
                // the word is drawn at its natural width on a canvas at least as wide, then squeezed into the texture (nothing to do when it fits)
                int canvasW = Math.Max(w, span);
                int shift = (canvasW - span) / 2 - minX;
                width = w; height = h; rgba = new byte[canvasW * h * 4];
                var nearest = new int[canvasW * h];
                Array.Fill(nearest, int.MaxValue);
                for (int i = 0; i < word.Length; i++)
                {
                    if (word[i] == ' ') continue;
                    Glyph g = glyphs[word[i]];
                    foreach (var p in g.Px)
                    {
                        if (p.Y < 0 || p.Y >= h) continue;
                        int o = p.Y * canvasW + shift + pen[i] + p.X;
                        if (o < 0 || o >= canvasW * h) continue;
                        // Where two outlines meet, the pixel of the letter whose core is nearer wins (as in Melee's own words).
                        if (p.D2 >= nearest[o]) continue;
                        nearest[o] = p.D2;
                        rgba[o * 4] = rgba[o * 4 + 1] = rgba[o * 4 + 2] = (byte)(255 - g.Src[p.Offset]);   // Melee's label TEV, white base
                        rgba[o * 4 + 3] = g.Src[p.Offset + 3];
                    }
                }
                if (canvasW != w) rgba = SqueezeColumns(rgba, canvasW, h, w, squeeze);
                crop = (FrameX0 / FrameW, FrameY0 / FrameH, w * FrameSx / FrameW, h * FrameSy / FrameH);
                why = null; return true;
            }
            catch (Exception e) { why = e.GetType().Name + ": " + e.Message; width = height = 0; rgba = null; return false; }
        }

        /// <summary>Texels of the label's width left empty on each side of a squeezed word (Melee's own long labels fill it nearly edge to edge).</summary>
        public const int SqueezeMargin = 3;

        /// <summary>The narrowest a word is squeezed: letters 40 % thinner than natural would no longer read as Melee's.</summary>
        public const float MinSqueeze = 0.6f;

        /// <summary>
        /// Br-music-font: how much a word <paramref name="span"/> texels wide is squeezed to fit a label texture <paramref name="width"/>
        /// wide: 1 = it fits as it is (the words composed before are untouched), below 1 = scaled to the width minus
        /// <see cref="SqueezeMargin"/> on each side, 0 = it would need more than <see cref="MinSqueeze"/>.
        /// </summary>
        public static float SqueezeFactor(int span, int width)
        {
            if (span <= width) return 1f;
            float k = (float)(width - 2 * SqueezeMargin) / span;
            return k >= MinSqueeze ? k : 0f;
        }

        /// <summary>
        /// Squeezes a straight-RGBA picture <paramref name="srcW"/> wide into <paramref name="dstW"/> columns, about its centre, by the factor
        /// <paramref name="k"/> (a box filter over each output column's span of source columns, weighted by alpha so the letters' black
        /// and the outline's gray do not bleed into the empty texels): the result is the same picture <paramref name="k"/> times as wide.
        /// </summary>
        public static byte[] SqueezeColumns(byte[] src, int srcW, int h, int dstW, float k)
        {
            var dst = new byte[dstW * h * 4];
            float centre = srcW * 0.5f;
            for (int u = 0; u < dstW; u++)
            {
                float a = centre + (u - dstW * 0.5f) / k, b = centre + (u + 1 - dstW * 0.5f) / k;
                int x0 = Math.Max(0, (int)Math.Floor(a)), x1 = Math.Min(srcW, (int)Math.Ceiling(b));
                for (int y = 0; y < h; y++)
                {
                    float alpha = 0f, colour = 0f;
                    for (int x = x0; x < x1; x++)
                    {
                        float wgt = Math.Min(b, x + 1) - Math.Max(a, x);
                        if (wgt <= 0f) continue;
                        int o = (y * srcW + x) * 4;
                        alpha += wgt * src[o + 3];
                        colour += wgt * src[o + 3] * src[o];
                    }
                    int d = (y * dstW + u) * 4;
                    if (alpha <= 0f) continue;
                    dst[d] = dst[d + 1] = dst[d + 2] = (byte)Math.Clamp((int)Math.Round(colour / alpha), 0, 255);
                    dst[d + 3] = (byte)Math.Clamp((int)Math.Round(alpha / (b - a)), 0, 255);
                }
            }
            return dst;
        }
        /// <summary>
        /// Brings a premultiplied RGBA label picture whose gray is <paramref name="grayLevel"/> (Melee's own labels: their outline,
        /// the label material's 0.6 = 153; the letters are black) up to a white base, black and alpha untouched, so the menu painter
        /// can tint every label with one ink (ModeMenuPainter.LabelIdle / LabelSelected). White stays white; TryCompose's picture
        /// already has its white base and does not go through this.
        /// </summary>
        public static void ToWhiteBase(byte[] premultipliedRgba, int grayLevel)
        {
            if (premultipliedRgba == null || grayLevel < 1 || grayLevel > 255) return;
            for (int i = 0; i + 3 < premultipliedRgba.Length; i += 4)
            {
                int a = premultipliedRgba[i + 3];
                for (int k = 0; k < 3; k++) premultipliedRgba[i + k] = (byte)Math.Min(a, premultipliedRgba[i + k] * 255 / grayLevel);
            }
        }
        private static byte[] DecodeIa4(CssDiscArchive dat, int buffer, int w, int h)
        {
            var px = new byte[w * h * 4]; int k = buffer;
            for (int by = 0; by < h; by += 4) for (int bx = 0; bx < w; bx += 8)
                for (int y = 0; y < 4; y++) for (int x = 0; x < 8; x++)
                {
                    byte v = dat.Byte(k++);
                    if (by + y >= h || bx + x >= w) continue;
                    int o = ((by + y) * w + bx + x) * 4;
                    px[o] = px[o + 1] = px[o + 2] = (byte)((v & 15) * 17); px[o + 3] = (byte)((v >> 4) * 17);
                }
            return px;
        }
        /// <summary>
        /// Cuts the letters of <see cref="Word"/> out of one label (the first label that has a letter wins). A letter owns the
        /// pixels nearer to its white core than to its neighbours' cores, out to its outline (squared distance 13 is the farthest
        /// outline texel from a core in these labels), and the half of each gap on its side (a word edge or a wider gap counts
        /// as 2, the outline). Its rows move to <paramref name="baseline"/>: the first label's most common core bottom row.
        /// </summary>
        private static void Harvest(byte[] px, int w, int h, string text, Dictionary<char, Glyph> glyphs, ref int baseline)
        {
            bool Core(int x, int y) { int o = (y * w + x) * 4; return px[o] > 183 && px[o + 3] > 76; }
            bool CoreColumn(int x) { for (int y = 0; y < h; y++) if (Core(x, y)) return true; return false; }
            var pieces = new List<(int Left, int Right)>();
            for (int x = 0; x < w; x++)
            {
                if (!CoreColumn(x)) continue;
                int l = x; while (x < w && CoreColumn(x)) x++; pieces.Add((l, x));
            }
            string chars = text.Replace(" ", "");
            if (pieces.Count != chars.Length) throw new InvalidDataException("Menu glyph split mismatch for " + text + ": " + pieces.Count);
            var cores = new List<(int X, int Y)>[pieces.Count];
            var bottoms = new int[h];
            for (int i = 0; i < pieces.Count; i++)
            {
                cores[i] = new List<(int X, int Y)>();
                int bottom = 0;
                for (int y = 0; y < h; y++) for (int x = pieces[i].Left; x < pieces[i].Right; x++)
                    if (Core(x, y)) { cores[i].Add((x, y)); bottom = y; }
                bottoms[bottom]++;
            }
            int own = 0;
            for (int y = 1; y < h; y++) if (bottoms[y] > bottoms[own]) own = y;
            if (baseline < 0) baseline = own;
            static int D2(List<(int X, int Y)> core, int x, int y)
            {
                int best = int.MaxValue;
                foreach (var c in core) best = Math.Min(best, (c.X - x) * (c.X - x) + (c.Y - y) * (c.Y - y));
                return best;
            }
            for (int i = 0; i < chars.Length; i++)
            {
                char ch = chars[i];
                if (glyphs.ContainsKey(ch)) continue;   // the first label that has a letter wins (v2: every letter is kept, for any word)
                int l = pieces[i].Left, r = pieces[i].Right;
                int gapL = i > 0 ? l - pieces[i - 1].Right : 4, gapR = i + 1 < pieces.Count ? pieces[i + 1].Left - r : 4;
                var g = new Glyph { CoreW = r - l, Left = Math.Min(2, gapL / 2), Right = Math.Min(2, (gapR + 1) / 2), Src = px };
                for (int y = 0; y < h; y++) for (int x = Math.Max(0, l - 4); x < Math.Min(w, r + 4); x++)
                {
                    int o = (y * w + x) * 4;
                    if (px[o + 3] == 0) continue;
                    int d = D2(cores[i], x, y);
                    if (d > 13 || (i > 0 && D2(cores[i - 1], x, y) < d) || (i + 1 < pieces.Count && D2(cores[i + 1], x, y) < d)) continue;
                    g.Px.Add((x - l, y + baseline - own, d, o));
                }
                glyphs[ch] = g;
            }
        }
    }

    static class LabelFrame
    {
        public static readonly float W, H, X0, Sx, Y0, Sy;

        static LabelFrame()
        {
            if (!DiscData.TryJson("css", "css_geometry.json", out JsonElement root))
                return;
            float[] a = DiscData.Nums(root, "label_frame");
            if (a == null || a.Length < 6)
                return;
            W = a[0];
            H = a[1];
            X0 = a[2];
            Sx = a[3];
            Y0 = a[4];
            Sy = a[5];
        }
    }
}
