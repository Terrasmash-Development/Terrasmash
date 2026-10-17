// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// A HAL .hps music stream (the user's own menu01.hps), decoded to 16-bit PCM by this mod's own DSP-ADPCM decoder.
	/// Layout (big-endian; github.com/DarylPinto/hps_decode HPS-LAYOUT.md, checked against the files on this disc):
	///  - 0x00 " HALPST\0", 0x08 sample rate, 0x0C channel count, 0x10 one 0x38-byte header per channel: loop flag, format,
	///    start / end / current addresses, 16 coefficients (8 predictor pairs), gain, initial predictor/scale, yn1, yn2.
	///  - From 0x80, blocks: a 0x20 header (data length of all channels, end address = last nibble of a channel,
	///    the absolute offset of the NEXT block, per channel {predictor/scale, yn1, yn2, gain}, padding), then each
	///    channel's ADPCM bytes one after the other (left half, then right half).
	///  - The last block's "next" points BACK to the loop block (or is -1: no loop). A decoder that just reads to the end
	///    of the file does not loop the menu: this one follows the pointer, and starts every block from the history
	///    its header stores, so a jump back is exact.
	///
	/// DSP-ADPCM: 8-byte frames, a header byte (predictor index in the high nibble, scale exponent in the low one) and 14
	/// signed 4-bit samples; s = clamp16(((n * 2^scale) &lt;&lt; 11) + 1024 + c1 * h1 + c2 * h2) &gt;&gt; 11).
	///
	/// Terraria-free and FNA-free (the synthetic tests compare it against an independent decoder).
	/// </summary>
	public sealed class HpsStream
	{
		public readonly struct Block
		{
			public readonly int Offset, Length, EndNibble, Next;
			public readonly ushort[] Ps;
			public readonly short[] Yn1, Yn2;

			/// <summary>The most samples a channel's bytes can hold: (length / channels) / 8 frames * 14.</summary>
			public readonly int Capacity;

			public Block(int offset, int length, int endNibble, int next, ushort[] ps, short[] yn1, short[] yn2, int channels = 2)
			{
				Offset = offset;
				Length = length;
				EndNibble = endNibble;
				Next = next;
				Ps = ps;
				Yn1 = yn1;
				Yn2 = yn2;
				Capacity = channels > 0 ? length / channels / 8 * 14 : 0;
			}

			/// <summary>
			/// Samples per channel in this block: the nibbles up to the end address minus two header nibbles a frame, never
			/// more than the block's bytes hold (a bogus end address cannot ask for gigabytes).
			/// </summary>
			public int Samples
			{
				get
				{
					long nibbles = (long)EndNibble + 1;
					long frames = (nibbles + 15) / 16;
					return (int)Math.Clamp(nibbles - 2 * frames, 0, Capacity);
				}
			}
		}

		private readonly byte[] _data;
		private readonly short[][] _coef;
		private readonly List<Block> _blocks = new();
		private readonly Dictionary<int, int> _blockAt = new();

		public int SampleRate { get; }
		public int Channels { get; }

		/// <summary>The block the stream jumps back to after the last one, or -1 (no loop).</summary>
		public int LoopBlock { get; }

		public IReadOnlyList<Block> Blocks => _blocks;

		/// <summary>Samples per channel in one pass through every block.</summary>
		public long TotalSamples { get; }

		// streaming state
		private int _block = -1;
		private int _pos, _count;
		private short[][] _pcm;

		/// <summary>How many times the stream jumped back to the loop block.</summary>
		public int Loops { get; private set; }

		public bool Ended { get; private set; }

		public HpsStream(byte[] data)
		{
			_data = data ?? throw new ArgumentNullException(nameof(data));
			if (data.Length < 0xA0 || data[0] != ' ' || data[1] != 'H' || data[2] != 'A' || data[3] != 'L' || data[4] != 'P'
			    || data[5] != 'S' || data[6] != 'T')
				throw new FormatException("not a HAL .hps stream (no \" HALPST\" magic)");
			SampleRate = U32(0x08);
			Channels = U32(0x0C);
			if (Channels < 1 || Channels > 2 || SampleRate <= 0 || SampleRate > 96000)
				throw new FormatException($"unsupported .hps: {Channels} channels at {SampleRate} Hz");
			_coef = new short[Channels][];
			for (int c = 0; c < Channels; c++)
			{
				_coef[c] = new short[16];
				for (int k = 0; k < 16; k++)
					_coef[c][k] = S16(0x10 + c * 0x38 + 0x10 + k * 2);
			}

			int off = 0x80;
			int loop = -1;
			long total = 0;
			while (true)
			{
				// long arithmetic: a length near 2^31 must not wrap round and pass (verification N-2).
				if (off < 0 || (long)off + 0x20 > data.Length || _blockAt.ContainsKey(off))
					throw new FormatException($"bad .hps block offset 0x{off:X}");
				int len = U32(off), end = U32(off + 4), next = U32(off + 8);
				if (len <= 0 || (long)off + 0x20 + len > data.Length)
					throw new FormatException($"bad .hps block length {len} at 0x{off:X}");
				var ps = new ushort[Channels];
				var y1 = new short[Channels];
				var y2 = new short[Channels];
				for (int c = 0; c < Channels; c++)
				{
					ps[c] = (ushort)S16(off + 0x0C + c * 8);
					y1[c] = S16(off + 0x0C + c * 8 + 2);
					y2[c] = S16(off + 0x0C + c * 8 + 4);
				}
				var b = new Block(off, len, end, next, ps, y1, y2, Channels);
				_blockAt[off] = _blocks.Count;
				_blocks.Add(b);
				total += b.Samples;
				if (next == -1 || next <= off)
				{
					if (next != -1)
					{
						if (!_blockAt.TryGetValue(next, out loop))
							throw new FormatException($"the .hps loop points at 0x{next:X}, which is no block");
					}
					break;
				}
				off = next;
			}
			LoopBlock = loop;
			TotalSamples = total;
			foreach (Block b in _blocks)
				_maxSamples = Math.Max(_maxSamples, b.Samples);
			if (total <= 0)
				throw new FormatException(".hps without samples");
			if (loop >= 0)
			{
				// A loop over blocks without samples would spin forever: refuse the file (the caller stays silent).
				long looped = 0;
				for (int i = loop; i < _blocks.Count; i++)
					looped += _blocks[i].Samples;
				if (looped <= 0)
					throw new FormatException(".hps loop without samples");
			}
		}

		private readonly int _maxSamples;

		private int U32(int o) => (_data[o] << 24) | (_data[o + 1] << 16) | (_data[o + 2] << 8) | _data[o + 3];

		private short S16(int o) => (short)((_data[o] << 8) | _data[o + 1]);

		/// <summary>Decodes one block of one channel into <paramref name="dst"/>, from the history its header stores.</summary>
		public int DecodeBlock(int blockIndex, int channel, short[] dst)
		{
			Block b = _blocks[blockIndex];
			int perChannel = b.Length / Channels;
			int src = b.Offset + 0x20 + channel * perChannel;
			int samples = Math.Min(b.Samples, perChannel / 8 * 14);
			int h1 = b.Yn1[channel], h2 = b.Yn2[channel];
			short[] coef = _coef[channel];
			int n = 0;
			for (int frame = 0; n < samples; frame++)
			{
				int fo = src + frame * 8;
				int header = _data[fo];
				int scale = 1 << (header & 0xF);
				int pred = (header >> 4) & 0x7;
				int c1 = coef[pred * 2], c2 = coef[pred * 2 + 1];
				for (int k = 0; k < 14 && n < samples; k++)
				{
					int bt = _data[fo + 1 + (k >> 1)];
					int nib = (k & 1) == 0 ? bt >> 4 : bt & 0xF;
					if (nib >= 8)
						nib -= 16;
					int s = ((nib * scale) << 11) + 1024 + c1 * h1 + c2 * h2;
					s >>= 11;
					if (s > short.MaxValue) s = short.MaxValue;
					else if (s < short.MinValue) s = short.MinValue;
					dst[n++] = (short)s;
					h2 = h1;
					h1 = s;
				}
			}
			return n;
		}

		public void Reset()
		{
			_block = -1;
			_pos = _count = 0;
			Loops = 0;
			Ended = false;
		}

		/// <summary>
		/// Fills <paramref name="dst"/> with up to <paramref name="frames"/> interleaved frames (Channels samples each),
		/// following the block chain and the loop. Returns the frames written; fewer only at the end of a non-looping stream.
		/// </summary>
		public int Read(short[] dst, int offset, int frames, bool loop = true)
		{
			int written = 0;
			while (written < frames)
			{
				if (_pos >= _count && !NextBlock(loop))
					break;
				int take = Math.Min(frames - written, _count - _pos);
				int o = offset + written * Channels;
				if (Channels == 2)
				{
					short[] l = _pcm[0], r = _pcm[1];
					for (int i = 0; i < take; i++)
					{
						dst[o++] = l[_pos + i];
						dst[o++] = r[_pos + i];
					}
				}
				else
					Array.Copy(_pcm[0], _pos, dst, o, take);
				_pos += take;
				written += take;
			}
			return written;
		}

		/// <summary>
		/// Moves to the next block with samples (iteratively: empty blocks are skipped, and a whole pass without samples
		/// ends the stream instead of looping forever).
		/// </summary>
		private bool NextBlock(bool loop)
		{
			for (int guard = 0; guard <= _blocks.Count + 1; guard++)
			{
				if (Ended)
					return false;
				int next;
				if (_block < 0)
					next = 0;
				else if (_block + 1 < _blocks.Count)
					next = _block + 1;
				else if (loop && LoopBlock >= 0)
				{
					next = LoopBlock;
					Loops++;
				}
				else
				{
					Ended = true;
					return false;
				}
				_block = next;
				if (_pcm == null)
				{
					_pcm = new short[Channels][];
					for (int c = 0; c < Channels; c++)
						_pcm[c] = new short[Math.Max(1, _maxSamples)];
				}
				_count = 0;
				for (int c = 0; c < Channels; c++)
					_count = DecodeBlock(_block, c, _pcm[c]);
				_pos = 0;
				if (_count > 0)
					return true;
			}
			Ended = true;
			return false;
		}
	}
}
