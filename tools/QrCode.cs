using System;
using System.Text;

namespace PartDbSetup
{
    /// <summary>
    /// A QR code (ISO/IEC 18004) in byte mode with error correction level M,
    /// versions 1 to 15 (up to 412 bytes). Enough for a setup code.
    /// </summary>
    public sealed class QrCode
    {
        public const int MaxVersion = 15;

        // Per version, level M: error correction codewords per block, blocks in group 1,
        // data codewords per block in group 1, blocks in group 2 (one data codeword more each)
        private static readonly int[,] Blocks =
        {
            { 0, 0, 0, 0 },
            { 10, 1, 16, 0 }, { 16, 1, 28, 0 }, { 26, 1, 44, 0 }, { 18, 2, 32, 0 }, { 24, 2, 43, 0 },
            { 16, 4, 27, 0 }, { 18, 4, 31, 0 }, { 22, 2, 38, 2 }, { 22, 3, 36, 2 }, { 26, 4, 43, 1 },
            { 30, 1, 50, 4 }, { 22, 6, 36, 2 }, { 22, 8, 37, 1 }, { 24, 4, 40, 5 }, { 24, 5, 41, 5 },
        };

        private static readonly int[][] Align =
        {
            new int[0], new int[0],
            new int[] { 6, 18 }, new int[] { 6, 22 }, new int[] { 6, 26 }, new int[] { 6, 30 }, new int[] { 6, 34 },
            new int[] { 6, 22, 38 }, new int[] { 6, 24, 42 }, new int[] { 6, 26, 46 }, new int[] { 6, 28, 50 },
            new int[] { 6, 30, 54 }, new int[] { 6, 32, 58 }, new int[] { 6, 34, 62 },
            new int[] { 6, 26, 46, 66 }, new int[] { 6, 26, 48, 70 },
        };

        private static readonly byte[] Exp = new byte[512];
        private static readonly int[] LogTable = new int[256];

        static QrCode()
        {
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                Exp[i] = (byte)x;
                LogTable[x] = i;
                x <<= 1;
                if (x >= 256) x ^= 0x11D;
            }
            for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
        }

        public readonly int Version;
        public readonly int Size;
        public readonly int Mask;
        private readonly bool[,] _dark;  // [y, x]
        private readonly bool[,] _fixed; // finder, timing, alignment, format and version modules

        public bool Dark(int x, int y) { return _dark[y, x]; }

        public static int DataCapacity(int version)
        {
            return Blocks[version, 1] * Blocks[version, 2] + Blocks[version, 3] * (Blocks[version, 2] + 1);
        }

        public static int EcPerBlock(int version) { return Blocks[version, 0]; }

        /// <summary>The smallest code that holds the text, as UTF-8.</summary>
        public static QrCode Encode(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            for (int v = 1; v <= MaxVersion; v++)
                if (4 + (v < 10 ? 8 : 16) + 8 * bytes.Length <= DataCapacity(v) * 8)
                    return new QrCode(v, Codewords(bytes, v));
            throw new ArgumentException("The text is too long for a QR code.");
        }

        private QrCode(int version, byte[] codewords)
        {
            Version = version;
            Size = 17 + 4 * version;
            _dark = new bool[Size, Size];
            _fixed = new bool[Size, Size];

            for (int i = 0; i < Size; i++)
            {
                Set(6, i, i % 2 == 0);
                Set(i, 6, i % 2 == 0);
            }
            Finder(3, 3);
            Finder(Size - 4, 3);
            Finder(3, Size - 4);
            int[] a = Align[version];
            for (int i = 0; i < a.Length; i++)
                for (int j = 0; j < a.Length; j++)
                    if (!(i == 0 && j == 0) && !(i == 0 && j == a.Length - 1) && !(i == a.Length - 1 && j == 0))
                        Alignment(a[i], a[j]);
            DrawFormat(0); // reserves the modules; drawn again below
            if (version >= 7)
            {
                int bits = VersionBits(version);
                for (int i = 0; i < 18; i++)
                {
                    bool bit = ((bits >> i) & 1) != 0;
                    Set(Size - 11 + i % 3, i / 3, bit);
                    Set(i / 3, Size - 11 + i % 3, bit);
                }
            }
            Place(codewords);

            int best = 0, bestPenalty = int.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m);
                DrawFormat(m);
                int p = Penalty();
                if (p < bestPenalty) { best = m; bestPenalty = p; }
                ApplyMask(m); // undoes it
            }
            Mask = best;
            ApplyMask(best);
            DrawFormat(best);
        }

        private void Set(int x, int y, bool dark)
        {
            _dark[y, x] = dark;
            _fixed[y, x] = true;
        }

        private void Finder(int cx, int cy)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(x, y, d != 2 && d != 4);
                }
        }

        private void Alignment(int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    Set(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        /// <summary>The 15 format bits for level M and this mask.</summary>
        public static int FormatBits(int mask)
        {
            int data = mask; // level M is 00
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            return ((data << 10) | (rem & 0x3FF)) ^ 0x5412;
        }

        /// <summary>The 18 version bits, used from version 7.</summary>
        public static int VersionBits(int version)
        {
            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            return (version << 12) | (rem & 0xFFF);
        }

        private void DrawFormat(int mask)
        {
            int bits = FormatBits(mask);
            for (int i = 0; i <= 5; i++) Set(8, i, Bit(bits, i));
            Set(8, 7, Bit(bits, 6));
            Set(8, 8, Bit(bits, 7));
            Set(7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(bits, i));
            for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(bits, i));
            Set(8, Size - 8, true); // always dark
        }

        private static bool Bit(int value, int i) { return ((value >> i) & 1) != 0; }

        // ---------------------------------------------------------------- data

        private static byte[] Codewords(byte[] text, int version)
        {
            int capacity = DataCapacity(version);
            byte[] data = new byte[capacity];
            int pos = 0;
            Put(data, ref pos, 4, 4); // byte mode
            Put(data, ref pos, text.Length, version < 10 ? 8 : 16);
            foreach (byte b in text) Put(data, ref pos, b, 8);
            Put(data, ref pos, 0, Math.Min(4, capacity * 8 - pos)); // terminator
            for (int i = (pos + 7) / 8, k = 0; i < capacity; i++, k++) data[i] = (byte)(k % 2 == 0 ? 0xEC : 0x11);

            int ec = Blocks[version, 0], n1 = Blocks[version, 1], d1 = Blocks[version, 2], n = n1 + Blocks[version, 3];
            byte[][] dataBlocks = new byte[n][];
            byte[][] ecBlocks = new byte[n][];
            for (int b = 0, offset = 0; b < n; b++)
            {
                dataBlocks[b] = new byte[b < n1 ? d1 : d1 + 1];
                Array.Copy(data, offset, dataBlocks[b], 0, dataBlocks[b].Length);
                offset += dataBlocks[b].Length;
                ecBlocks[b] = ReedSolomon(dataBlocks[b], ec);
            }
            byte[] all = new byte[capacity + n * ec];
            int k2 = 0;
            for (int i = 0; i <= d1; i++)
                for (int b = 0; b < n; b++)
                    if (i < dataBlocks[b].Length) all[k2++] = dataBlocks[b][i];
            for (int i = 0; i < ec; i++)
                for (int b = 0; b < n; b++) all[k2++] = ecBlocks[b][i];
            return all;
        }

        private static void Put(byte[] data, ref int pos, int value, int bits)
        {
            for (int i = bits - 1; i >= 0; i--, pos++)
                if (((value >> i) & 1) != 0) data[pos >> 3] |= (byte)(0x80 >> (pos & 7));
        }

        private static int Mul(int a, int b) { return a == 0 || b == 0 ? 0 : Exp[LogTable[a] + LogTable[b]]; }

        /// <summary>The error correction codewords for one block.</summary>
        public static byte[] ReedSolomon(byte[] data, int count)
        {
            // Generator: the product of (x + 2^i) for i below count, highest power first
            int[] g = new int[count + 1];
            g[0] = 1;
            for (int i = 0; i < count; i++)
                for (int j = i + 1; j >= 1; j--) g[j] ^= Mul(g[j - 1], Exp[i]);
            int[] rem = new int[count];
            foreach (byte d in data)
            {
                int factor = d ^ rem[0];
                for (int j = 0; j < count - 1; j++) rem[j] = rem[j + 1];
                rem[count - 1] = 0;
                for (int j = 0; j < count; j++) rem[j] ^= Mul(g[j + 1], factor);
            }
            byte[] result = new byte[count];
            for (int j = 0; j < count; j++) result[j] = (byte)rem[j];
            return result;
        }

        private void Place(byte[] codewords)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5; // the vertical timing pattern
                bool up = ((right + 1) & 2) == 0;
                for (int vert = 0; vert < Size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j, y = up ? Size - 1 - vert : vert;
                        if (_fixed[y, x] || i >= codewords.Length * 8) continue;
                        _dark[y, x] = ((codewords[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
            }
        }

        // ---------------------------------------------------------------- masks

        public static bool Masked(int mask, int x, int y)
        {
            switch (mask)
            {
                case 0: return (x + y) % 2 == 0;
                case 1: return y % 2 == 0;
                case 2: return x % 3 == 0;
                case 3: return (x + y) % 3 == 0;
                case 4: return (x / 3 + y / 2) % 2 == 0;
                case 5: return x * y % 2 + x * y % 3 == 0;
                case 6: return (x * y % 2 + x * y % 3) % 2 == 0;
                default: return ((x + y) % 2 + x * y % 3) % 2 == 0;
            }
        }

        private void ApplyMask(int mask)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    if (!_fixed[y, x] && Masked(mask, x, y)) _dark[y, x] = !_dark[y, x];
        }

        /// <summary>The standard's penalty score: lower is easier to read.</summary>
        private int Penalty()
        {
            int p = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++) // rows, then columns
                for (int a = 0; a < Size; a++)
                {
                    int run = 0;
                    bool last = false;
                    int pattern = 0;
                    for (int b = 0; b < Size; b++)
                    {
                        bool d = pass == 0 ? _dark[a, b] : _dark[b, a];
                        if (b > 0 && d == last) run++;
                        else
                        {
                            if (run >= 5) p += run - 2;
                            run = 1;
                        }
                        last = d;
                        // 1:1:3:1:1 finder-like pattern with 4 light modules on one side
                        pattern = ((pattern << 1) | (d ? 1 : 0)) & 0x7FF;
                        if (b >= 10 && (pattern == 0x5D0 || pattern == 0x05D)) p += 40;
                    }
                    if (run >= 5) p += run - 2;
                }
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (_dark[y, x]) dark++;
                    if (x < Size - 1 && y < Size - 1 && _dark[y, x] == _dark[y, x + 1]
                        && _dark[y, x] == _dark[y + 1, x] && _dark[y, x] == _dark[y + 1, x + 1]) p += 3;
                }
            int total = Size * Size;
            p += Math.Abs(dark * 100 / total - 50) / 5 * 10;
            return p;
        }
    }
}
