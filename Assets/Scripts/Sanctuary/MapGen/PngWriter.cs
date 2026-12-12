// Minimal RGB PNG encoder (for preview.png), no dependencies.
using System;
using System.IO;
using System.IO.Compression;

namespace Sanctuary.MapGen
{
	public static class PngWriter
	{
		/// rgb: width*height*3 bytes, top row first.
		public static byte[] Encode(byte[] rgb, int width, int height)
		{
			var raw = new byte[(width * 3 + 1) * height];
			for (int y = 0; y < height; y++)
			{
				raw[y * (width * 3 + 1)] = 0;
				Buffer.BlockCopy(rgb, y * width * 3, raw, y * (width * 3 + 1) + 1, width * 3);
			}
			byte[] deflated;
			using (var ms = new MemoryStream())
			{
				using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true)) ds.Write(raw, 0, raw.Length);
				deflated = ms.ToArray();
			}
			var zlib = new byte[deflated.Length + 6];
			zlib[0] = 0x78; zlib[1] = 0x9C;
			Buffer.BlockCopy(deflated, 0, zlib, 2, deflated.Length);
			uint adler = Adler32(raw);
			zlib[zlib.Length - 4] = (byte)(adler >> 24); zlib[zlib.Length - 3] = (byte)(adler >> 16);
			zlib[zlib.Length - 2] = (byte)(adler >> 8); zlib[zlib.Length - 1] = (byte)adler;

			using (var outp = new MemoryStream())
			{
				outp.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
				var ihdr = new byte[13];
				Be(ihdr, 0, (uint)width); Be(ihdr, 4, (uint)height);
				ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
				Chunk(outp, "IHDR", ihdr);
				Chunk(outp, "IDAT", zlib);
				Chunk(outp, "IEND", new byte[0]);
				return outp.ToArray();
			}
		}

		static void Be(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

		static void Chunk(Stream s, string type, byte[] data)
		{
			var len = new byte[4]; Be(len, 0, (uint)data.Length); s.Write(len, 0, 4);
			var t = new byte[4]; for (int i = 0; i < 4; i++) t[i] = (byte)type[i];
			s.Write(t, 0, 4); s.Write(data, 0, data.Length);
			uint crc = Crc(t, 0xFFFFFFFF); crc = Crc(data, crc) ^ 0xFFFFFFFF;
			var c = new byte[4]; Be(c, 0, crc); s.Write(c, 0, 4);
		}

		static uint[] table;
		static uint Crc(byte[] b, uint crc)
		{
			if (table == null)
			{
				var t = new uint[256];
				for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[n] = c; }
				table = t;
			}
			foreach (byte x in b) crc = table[(crc ^ x) & 0xFF] ^ (crc >> 8);
			return crc;
		}

		static uint Adler32(byte[] b)
		{
			uint a = 1, s = 0;
			foreach (byte x in b) { a = (a + x) % 65521; s = (s + a) % 65521; }
			return (s << 16) | a;
		}
	}
}
