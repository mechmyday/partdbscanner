using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using PartDbScanner;

/// <summary>
/// Tests the real PartDbScanner.exe. Compiled against the Compact Framework, run on a PC.
/// Arguments: certificate folder, then name=port for each FakeServer listener.
/// Or: online rootsFile host expected, to check one public server.
/// </summary>
public static class Tests
{
    private static int _failed, _passed;
    private static string _ctl, _roots;

    private static void Check(string name, bool ok)
    {
        if (ok) _passed++; else { _failed++; Console.WriteLine("FAIL " + name); }
    }

    private static PartDbException Fails(string name, ThreadStart f)
    {
        try { f(); }
        catch (PartDbException ex) { _passed++; return ex; }
        Check(name + " should fail", false);
        return new PartDbException("");
    }

    public static int Main(string[] args)
    {
        if (args[0] == "online") return Online(args[1], args[2], args[3] == "ok");

        Hashtable port = new Hashtable();
        for (int i = 1; i < args.Length; i++) port[args[i].Split('=')[0]] = args[i].Split('=')[1];
        _ctl = "http://localhost:" + port["http"] + "/ctl?";
        _roots = Path.Combine(args[0], "test-roots.pem");

        File.Delete(Settings.LogFile);
        File.Delete(Settings.OldLogFile);
        Barcodes();
        QrTests();
        JsonTests();
        Levels();
        Asking();
        Certificates(args[0]);
        Console.WriteLine("http:");
        Api("http://localhost:" + port["http"] + "/sub");
        Console.WriteLine("https:");
        string https = "https://localhost:" + port["https"] + "/sub";
        Api(https);
        Ctl("chunked=1");
        Api(https);
        Ctl("chunked=0");
        Lists("http://localhost:" + port["http"] + "/sub", https);
        Secure(https, port);
        Sessions(https, int.Parse((string)port["https"]));
        Ahead(https);
        LogTests();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    private static object Ctl(string query)
    {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(_ctl + query);
        r.KeepAlive = false;
        using (WebResponse resp = r.GetResponse())
        using (StreamReader s = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return Json.Parse(s.ReadToEnd());
    }

    private static decimal Amount() { return Json.Num(Ctl("x=1"), "amount"); }

    private static PartDbClient Good(string url) { return new PartDbClient(url, "good", _roots); }

    // ---------------------------------------------------------------- offline parts

    private static void Levels()
    {
        List<Choice> all = new List<Choice>();
        string[] names = { "Attic > Box", "Lab", "Lab > Cabinet", "Lab > Cabinet > Drawer 1", "Lab > Shelf", "Shed", "Shed > Cabinet", "Shed > Cabinet > Drawer 1", "Twin", "Twin", "X\u2192Y" };
        for (int i = 0; i < names.Length; i++)
        {
            Choice c = new Choice();
            c.Id = i + 1;
            c.Name = names[i].Replace(">", "\u2192");
            all.Add(c);
        }
        Level top = Level.Tree(all);
        Check("levels: top", top.Parent == null && top.Choice == null && top.Path == "" && top.Children.Count == 6);
        Level attic = top.Children[0];
        Check("levels: missing parent", attic.Name == "Attic" && attic.Choice == null && attic.Children.Count == 1 && attic.Children[0].Choice == all[0]);
        Level lab = top.Children[1];
        Check("levels: parent is a choice too", lab.Choice == all[1] && lab.Children.Count == 2 && lab.Children[1].Name == "Shelf");
        Check("levels: same name, other parent", top.Find(4).Name == "Drawer 1" && top.Find(8).Name == "Drawer 1" && top.Find(4).Parent.Parent == lab && top.Find(8).Parent.Parent == top.Children[2]);
        Check("levels: same path twice", top.Children[3].Choice == all[8] && top.Children[4].Choice == all[9]);
        Check("levels: arrow inside a name", top.Children[5].Name == "X\u2192Y");
        foreach (Choice c in all) Check("levels: path of " + c.Id, top.Find(c.Id).Choice == c && top.Find(c.Id).Path == c.Name);
        Check("levels: unknown ID", top.Find(0) == null && top.Find(99) == null);
        Check("levels: none", Level.Tree(new List<Choice>()).Children.Count == 0);
    }

    private static void Asking()
    {
        Check("ask: part and quantity", AddForm.Question(Barcode.Parse("[)>~06|P9-NEW-ND|1PNEW-1|Q3")) == "Not in Part-DB:\nNEW-1\nQuantity 3\n\nAdd it?");
        Check("ask: no quantity", AddForm.Question(Barcode.Parse("[)>~06|P9-NEW-ND")) == "Not in Part-DB:\n9-NEW-ND\n\nAdd it?");

        TypedScan t = new TypedScan();
        int now = int.MaxValue - 5; // the tick count wraps around after 25 days
        Check("ask: Enter alone", t.Add('\r', now) == null);
        Check("ask: spaces and Enter", t.Add(' ', now) == null && t.Add('\r', now) == null);
        string label = "[)>\u001E06\u001D1PYN-1\u001DQ3\u001E\u0004";
        bool early = false;
        foreach (char c in label) { unchecked { now++; } if (t.Add(c, now) != null) early = true; }
        string scan = t.Add('\r', now);
        Check("ask: scan is complete", !early && scan == "[)>\u241E06\u241D1PYN-1\u241DQ3\u241E\u2404" && Barcode.Parse(scan).Mpn == "YN-1");
        t.Add('\n', now); // some wedges send it after Enter
        t.Add('y', now);
        Check("ask: next scan starts empty", t.Add('\r', now + 2000) == "y");
        t.Add('x', now);
        t.Add('L', now + 2001);
        Check("ask: stray key before a scan", t.Add('\r', now + 2001) == "L");
    }

    private static void Barcodes()
    {
        Is("https://parts.lan/scan/lot/12", BarcodeKind.Lot, 12);
        Is("http://x/sub/scan/part/3/", BarcodeKind.Part, 3);
        Is("https://x/scan/location/7", BarcodeKind.Location, 7);
        Is("L0012\r\n", BarcodeKind.Lot, 12);
        Is("P12345", BarcodeKind.Part, 12345);
        Is("S0001", BarcodeKind.Location, 1);
        Is("L-000012", BarcodeKind.Lot, 12);
        Is("$L00005", BarcodeKind.Location, 5);
        Is("00000123", BarcodeKind.Part, 12);
        Is("C1234", BarcodeKind.Text, 0);
        Is("L012", BarcodeKind.Text, 0);
        Is("L99999999999999", BarcodeKind.Text, 0);

        string dk = "[)>\u001E06\u001DPDK-1\u001D1PNE555P\u001DK\u001D1K88\u001DQ25\u001D11ZPICK\u001E\u0004";
        Barcode b = Barcode.Parse(dk);
        Check("digikey", b.IsVendor && b.Mpn == "NE555P" && b.CustomerPart == "DK-1" && b.Quantity == 25m);
        b = Barcode.Parse(dk.Replace('\u001E', '\u241E').Replace('\u001D', '\u241D').Replace('\u0004', '\u2404'));
        Check("stand-ins", b.IsVendor && b.Mpn == "NE555P" && b.Quantity == 25m);
        b = Barcode.Parse(dk.Replace('\u001E', '~').Replace('\u001D', '|').Replace('\u0004', '^'));
        Check("typed by ScanWedge", b.IsVendor && b.Mpn == "NE555P" && b.CustomerPart == "DK-1" && b.Quantity == 25m && b.Raw == dk);
        b = Barcode.Parse("[)>06|P478-046809618210846+CT-ND|1P046809618210846+|K|1K80973892|10K96892517|11K1|4LCN|Q3|11ZPICK|12Z10313231|13Z9386120|20Z0000");
        Check("typed by ScanWedge, no RS", b.Mpn == "046809618210846+" && b.CustomerPart == "478-046809618210846+CT-ND" && b.Quantity == 3m);
        b = Barcode.Parse("[)>\u001E06\u001D1PA|B~C^D\u001DQ1");
        Check("real separators leave | ~ ^ alone", b.Mpn == "A|B~C^D" && b.Quantity == 1m);
        Check("| ~ ^ outside supplier labels", Barcode.Parse("A|B~C^D").Raw == "A|B~C^D");
        b = Barcode.Parse(">[)>06\u001DK1\u001D1PBC547\u001DQ100");
        Check("old mouser", b.Mpn == "BC547" && b.Quantity == 100m);
        b = Barcode.Parse("{pbn:X,on:Y,pc:C123,pm:RC0402,qty:500,mc:}");
        Check("lcsc", b.IsVendor && b.Mpn == "RC0402" && b.Quantity == 500m);

        Settings s = Settings.FromSetupCode("PARTDB-SETUP https://parts.lan/sub tcp_abc123\r\n");
        Check("setup code", s != null && s.Url == "https://parts.lan/sub" && s.Token == "tcp_abc123");
        s = Settings.FromSetupCode("partdb-setup  http://10.0.0.5:8080   tok");
        Check("setup code, lower case and extra spaces", s != null && s.Url == "http://10.0.0.5:8080" && s.Token == "tok");
        foreach (string bad in new string[] { "PARTDB-SETUP https://x", "PARTDB-SETUP ftp://x t", "XPARTDB-SETUP https://x t",
            "PARTDB-SETUP https://x t extra", "PARTDB-SETUP https://x\rt", "https://parts.lan/scan/lot/12", "" })
            Check("not a setup code: " + bad, Settings.FromSetupCode(bad) == null);

        decimal d;
        Check("amount 1.5", Barcode.TryAmount("1.5", out d) && d == 1.5m);
        foreach (string bad in new string[] { "", "1,000", "-1", "1e3", "abc", "1.", "12345678901" })
            Check("amount " + bad, !Barcode.TryAmount(bad, out d));
    }

    private static void Is(string code, BarcodeKind kind, int id)
    {
        Barcode b = Barcode.Parse(code);
        Check(code.Trim() + " -> " + b.Kind + " " + b.Id, b.Kind == kind && b.Id == id);
    }

    // ---------------------------------------------------------------- QR codes (tools\QrCode.cs)

    private static void QrTests()
    {
        // ISO/IEC 18004 Annex I: "01234567" as version 1-M
        byte[] data = { 0x10, 0x20, 0x0C, 0x56, 0x61, 0x80, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11 };
        Check("qr reed-solomon", Hex(PartDbSetup.QrCode.ReedSolomon(data, 10)) == "A524D4C1ED36C7872C55");

        // The standard's tables for level M, and versions 7 to 10
        string[] format = { "101010000010010", "101000100100101", "101111001111100", "101101101001011",
            "100010111111001", "100000011001110", "100111110010111", "100101010100000" };
        for (int m = 0; m < 8; m++) Check("qr format bits " + m, Bin(PartDbSetup.QrCode.FormatBits(m), 15) == format[m]);
        string[] version = { "000111110010010100", "001000010110111100", "001001101010011001", "001010010011010011" };
        for (int v = 7; v <= 10; v++) Check("qr version bits " + v, Bin(PartDbSetup.QrCode.VersionBits(v), 18) == version[v - 7]);

        // Every length from 1 byte to the largest: read back with a reader of its own
        string sample = "PARTDB-SETUP https://parts.example.com/sub tcp_0123456789abcdef é ";
        bool[] seen = new bool[PartDbSetup.QrCode.MaxVersion + 1];
        string failure = null;
        StringBuilder text = new StringBuilder();
        for (int len = 1; Encoding.UTF8.GetByteCount(text.ToString()) < 412; len++)
        {
            text.Append(sample[len % sample.Length]);
            string t = text.ToString();
            if (Encoding.UTF8.GetByteCount(t) > 412) break;
            PartDbSetup.QrCode q = PartDbSetup.QrCode.Encode(t);
            seen[q.Version] = true;
            string back;
            try { back = ReadQr(q, format); }
            catch (Exception ex) { back = "(" + ex.Message + ")"; }
            if (back != t && failure == null) failure = "length " + t.Length + ", version " + q.Version + ": " + back;
        }
        if (failure != null) Console.WriteLine("FAIL qr " + failure);
        Check("qr read back", failure == null);
        Check("qr all versions used", Array.IndexOf(seen, false, 1) < 0);
        try { PartDbSetup.QrCode.Encode(new string('x', 413)); Check("qr too long should fail", false); }
        catch (ArgumentException) { Check("qr too long", true); }
    }

    private static string Hex(byte[] b)
    {
        StringBuilder s = new StringBuilder();
        foreach (byte x in b) s.Append(x.ToString("X2"));
        return s.ToString();
    }

    private static string Bin(int value, int bits)
    {
        StringBuilder s = new StringBuilder();
        for (int i = bits - 1; i >= 0; i--) s.Append(((value >> i) & 1) != 0 ? '1' : '0');
        return s.ToString();
    }

    // Level M block layout: error correction codewords per block, then (blocks, data codewords) per group
    private static readonly int[][] QrBlocks =
    {
        null, new int[] { 10, 1, 16 }, new int[] { 16, 1, 28 }, new int[] { 26, 1, 44 }, new int[] { 18, 2, 32 },
        new int[] { 24, 2, 43 }, new int[] { 16, 4, 27 }, new int[] { 18, 4, 31 }, new int[] { 22, 2, 38, 2, 39 },
        new int[] { 22, 3, 36, 2, 37 }, new int[] { 26, 4, 43, 1, 44 }, new int[] { 30, 1, 50, 4, 51 },
        new int[] { 22, 6, 36, 2, 37 }, new int[] { 22, 8, 37, 1, 38 }, new int[] { 24, 4, 40, 5, 41 },
        new int[] { 24, 5, 41, 5, 42 },
    };

    private static readonly int[][] QrAlign =
    {
        null, new int[0], new int[] { 6, 18 }, new int[] { 6, 22 }, new int[] { 6, 26 }, new int[] { 6, 30 },
        new int[] { 6, 34 }, new int[] { 6, 22, 38 }, new int[] { 6, 24, 42 }, new int[] { 6, 26, 46 },
        new int[] { 6, 28, 50 }, new int[] { 6, 30, 54 }, new int[] { 6, 32, 58 }, new int[] { 6, 34, 62 },
        new int[] { 6, 26, 46, 66 }, new int[] { 6, 26, 48, 70 },
    };

    /// <summary>Decodes a code the way a scanner would, with its own layout rules. Throws if a part is wrong.</summary>
    private static string ReadQr(PartDbSetup.QrCode q, string[] formatTable)
    {
        int n = q.Size, v = (n - 17) / 4;
        if (v != q.Version) throw new Exception("size");
        foreach (int[] c in new int[][] { new int[] { 0, 0 }, new int[] { n - 7, 0 }, new int[] { 0, n - 7 } })
            for (int dy = 0; dy < 7; dy++)
                for (int dx = 0; dx < 7; dx++)
                    if (q.Dark(c[0] + dx, c[1] + dy) != (Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3)) != 2)) throw new Exception("finder");
        for (int i = 8; i < n - 8; i++)
            if (q.Dark(i, 6) != (i % 2 == 0) || q.Dark(6, i) != (i % 2 == 0)) throw new Exception("timing");
        if (!q.Dark(8, n - 8)) throw new Exception("dark module");

        // Format: bit 14 first. Copy 1 runs along row 8 from the left, then up column 8;
        // copy 2 runs up column 8 from the bottom, then along row 8 to the right edge.
        StringBuilder f1 = new StringBuilder(), f2 = new StringBuilder();
        for (int x = 0; x <= 8; x++) if (x != 6) f1.Append(q.Dark(x, 8) ? '1' : '0');
        for (int y = 7; y >= 0; y--) if (y != 6) f1.Append(q.Dark(8, y) ? '1' : '0');
        for (int y = n - 1; y >= n - 7; y--) f2.Append(q.Dark(8, y) ? '1' : '0');
        for (int x = n - 8; x < n; x++) f2.Append(q.Dark(x, 8) ? '1' : '0');
        int mask = Array.IndexOf(formatTable, f1.ToString());
        if (mask < 0 || f2.ToString() != f1.ToString()) throw new Exception("format " + f1 + " " + f2);

        bool[,] fixedModule = new bool[n, n];
        Mark(fixedModule, 0, 0, 9, 9);
        Mark(fixedModule, n - 8, 0, 8, 9);
        Mark(fixedModule, 0, n - 8, 9, 8);
        int[] a = QrAlign[v];
        foreach (int ay in a)
            foreach (int ax in a)
                if (!fixedModule[ay, ax]) Mark(fixedModule, ax - 2, ay - 2, 5, 5); // none where a finder is
        Mark(fixedModule, 6, 0, 1, n);
        Mark(fixedModule, 0, 6, n, 1);
        if (v >= 7)
        {
            int bits = 0, bitsT = 0;
            for (int i = 17; i >= 0; i--)
            {
                bits = (bits << 1) | (q.Dark(n - 11 + i % 3, i / 3) ? 1 : 0);
                bitsT = (bitsT << 1) | (q.Dark(i / 3, n - 11 + i % 3) ? 1 : 0);
            }
            if (bits != bitsT || bits >> 12 != v) throw new Exception("version bits");
            Mark(fixedModule, n - 11, 0, 3, 6);
            Mark(fixedModule, 0, n - 11, 6, 3);
        }

        // Data: column pairs from the right, up and down in turn, skipping column 6
        ArrayList bitList = new ArrayList();
        int pair = 0;
        for (int right = n - 1; right > 0; right -= 2, pair++)
        {
            if (right == 6) right--;
            for (int k = 0; k < n; k++)
            {
                int row = pair % 2 == 0 ? n - 1 - k : k;
                for (int col = right; col >= right - 1; col--)
                    if (!fixedModule[row, col]) bitList.Add(q.Dark(col, row) ^ SpecMask(mask, row, col));
            }
        }
        int[] layout = QrBlocks[v];
        int blocks = layout[1] + (layout.Length > 3 ? layout[3] : 0);
        int dataTotal = layout[1] * layout[2] + (layout.Length > 3 ? layout[3] * layout[4] : 0);
        int total = dataTotal + blocks * layout[0];
        if (bitList.Count / 8 != total) throw new Exception("module count " + bitList.Count + " for " + total + " codewords");
        byte[] cw = new byte[total];
        for (int i = 0; i < total * 8; i++) if ((bool)bitList[i]) cw[i / 8] |= (byte)(0x80 >> (i % 8));

        byte[][] dataBlocks = new byte[blocks][];
        for (int b = 0; b < blocks; b++) dataBlocks[b] = new byte[b < layout[1] ? layout[2] : layout[4]];
        int pos = 0;
        for (int i = 0; i < dataBlocks[blocks - 1].Length; i++)
            for (int b = 0; b < blocks; b++) if (i < dataBlocks[b].Length) dataBlocks[b][i] = cw[pos++];
        byte[][] ecBlocks = new byte[blocks][];
        for (int b = 0; b < blocks; b++) ecBlocks[b] = new byte[layout[0]];
        for (int i = 0; i < layout[0]; i++)
            for (int b = 0; b < blocks; b++) ecBlocks[b][i] = cw[pos++];
        byte[] all = new byte[dataTotal];
        int at = 0;
        for (int b = 0; b < blocks; b++)
        {
            if (Hex(PartDbSetup.QrCode.ReedSolomon(dataBlocks[b], layout[0])) != Hex(ecBlocks[b])) throw new Exception("error correction");
            dataBlocks[b].CopyTo(all, at);
            at += dataBlocks[b].Length;
        }

        int bit = 0;
        if (Take(all, ref bit, 4) != 4) throw new Exception("mode");
        int count = Take(all, ref bit, v < 10 ? 8 : 16);
        byte[] text = new byte[count];
        for (int i = 0; i < count; i++) text[i] = (byte)Take(all, ref bit, 8);
        return Encoding.UTF8.GetString(text, 0, count);
    }

    private static void Mark(bool[,] m, int x, int y, int w, int h)
    {
        for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) m[j, i] = true;
    }

    // The standard writes masks with i = row, j = column
    private static bool SpecMask(int mask, int i, int j)
    {
        switch (mask)
        {
            case 0: return (i + j) % 2 == 0;
            case 1: return i % 2 == 0;
            case 2: return j % 3 == 0;
            case 3: return (i + j) % 3 == 0;
            case 4: return (i / 2 + j / 3) % 2 == 0;
            case 5: return (i * j) % 2 + (i * j) % 3 == 0;
            case 6: return ((i * j) % 2 + (i * j) % 3) % 2 == 0;
            default: return ((i + j) % 2 + (i * j) % 3) % 2 == 0;
        }
    }

    private static int Take(byte[] data, ref int bit, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++, bit++) value = (value << 1) | ((data[bit / 8] >> (7 - bit % 8)) & 1);
        return value;
    }

    private static void JsonTests()
    {
        object o = Json.Parse(" {\"a\":[1,-2.5,1.0E+2,true,null],\"b\":\"\\u00b5\\n\\\"\"} ");
        Check("json list", Json.List(o, "a").Count == 5 && (decimal)Json.List(o, "a")[2] == 100m);
        Check("json string", Json.Str(o, "b") == "\u00b5\n\"");
        Check("json quote", Json.Str(Json.Parse("{\"x\":" + Json.Quote("a\"\\\n\u001d") + "}"), "x") == "a\"\\\n\u001d");
        foreach (string bad in new string[] { "", "{", "[1,]", "<html>", "{} x", "\"a" })
        {
            bool threw = false;
            try { Json.Parse(bad); } catch (FormatException) { threw = true; }
            Check("bad json " + bad, threw);
        }
    }

    private static void Certificates(string dir)
    {
        IList roots = CertificateCheck.Load(_roots);
        Check("test roots", roots.Count == 2);
        int n = 0;
        foreach (string file in Directory.GetFiles(dir, "*.pem"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (name == "test-roots") continue;
            n++;
            string host = name == "good-wildcard" ? "Parts.example.test" : "localhost";
            string problem = CertificateCheck.Problem(CertificateCheck.Load(file), host, DateTime.UtcNow, roots);
            Check("certificate " + name + ": " + problem, name.StartsWith("good") == (problem == null));
        }
        Check("all certificates tried", n == 17);
        IList wild = CertificateCheck.Load(Path.Combine(dir, "good-wildcard.pem"));
        foreach (string host in new string[] { "example.test", "a.b.example.test", "example.test.evil", "evilexample.test", ".example.test" })
            Check("wildcard must not cover " + host, CertificateCheck.Problem(wild, host, DateTime.UtcNow, roots) != null);
        Check("flat battery clock", CertificateCheck.Problem(wild, "a.example.test", new DateTime(2010, 1, 1), roots).IndexOf("clock") > 0);
    }

    // ---------------------------------------------------------------- Part-DB, for http and https alike

    private static void Api(string url)
    {
        Ctl("amount=10&unknown=0&created=");
        PartDbClient c = new PartDbClient(url + "/api/", " good ", _roots);
        Check("test connection", c.TestConnection().IndexOf("2 parts") > 0);

        LookupResult r = c.Lookup("L0001");
        Check("lot", r.Rows.Count == 1 && r.Title == "NE555P \u00b5" && r.Rows[0].Amount == 10m && r.Rows[0].Location == "Shelf A");
        Check("part, 2 lots", c.Lookup("P0001").Rows.Count == 2);
        r = c.Lookup("S0007");
        Check("location shows its own lots only", r.Rows.Count == 1 && r.Rows[0].LotId == 1);
        Check("user barcode", c.Lookup("my_code").Rows[0].LotId == 1);
        Check("ipn", c.Lookup("ipn-1").Rows[0].PartId == 1);
        r = c.Lookup("[)>\u001E06\u001DPnone\u001D1PNE555\u001DQ25\u001E\u0004");
        Check("vendor label", r.Rows[0].PartId == 1 && r.Quantity == 25m);
        r = c.Lookup("lm");
        Check("name search, no lot", r.Rows.Count == 1 && r.Rows[0].LotId == 0);
        Fails("wildcards must not match", delegate { c.Lookup("my%"); });
        Fails("unknown text", delegate { c.Lookup("zzz"); });
        Check("404", Fails("missing lot", delegate { c.Lookup("L9999"); }).Status == 404);
        Check("401", Fails("bad token", delegate { new PartDbClient(url, "bad", _roots).Lookup("L0001"); }).Status == 401);
        Check("redirect", Fails("redirect", delegate { Good(url + "/moved").TestConnection(); }).Message.IndexOf("https://new") > 0);
        Fails("html page", delegate { Good(url + "/html").TestConnection(); });
        Fails("no scheme", delegate { Good("parts.lan"); });
        string closed = url.Substring(0, url.IndexOf(':')) + "://localhost:1";
        Check("offline is not 'maybe saved'", !Fails("offline", delegate { Good(closed).ChangeStock(1, StockAction.Add, 1); }).OutcomeUnknown);

        Check("add", c.ChangeStock(1, StockAction.Add, 5m).Amount == 15m && Amount() == 15m);
        string patch = Json.Str(Ctl("x=1"), "last");
        Check("patch format: " + patch, patch.StartsWith("PATCH /sub/api/part_lots/1?_comment=Dolphin%20add%205 application/merge-patch+json {\"amount\":15}"));
        Ctl("amount=50"); // changed by someone else
        Check("take uses the current amount", c.ChangeStock(1, StockAction.Take, 0.5m).Amount == 49.5m);
        Fails("take too much", delegate { c.ChangeStock(1, StockAction.Take, 50m); });
        Fails("add zero", delegate { c.ChangeStock(1, StockAction.Add, 0m); });
        Ctl("unknown=1");
        Fails("add to unknown", delegate { c.ChangeStock(1, StockAction.Add, 1m); });
        Check("nothing written by refusals", Amount() == 49.5m);
        StockRow s = c.ChangeStock(1, StockAction.Count, 0m);
        Check("count to zero", s.Amount == 0m && !s.AmountUnknown && Amount() == 0m);
        Check("stocktake date", Json.Str(Ctl("x=1"), "last").IndexOf("\"last_stocktake_at\":\"20") > 0);
        Ctl("integer=1");
        Fails("server rounds", delegate { c.ChangeStock(1, StockAction.Count, 1.5m); });

        Ctl("integer=0&amount=10&fault=save-and-drop");
        Check("dropped write is 'maybe saved'", Fails("dropped", delegate { c.ChangeStock(1, StockAction.Add, 1m); }).OutcomeUnknown);
        Check("a write is never sent twice", Amount() == 11m);
        Ctl("fault=hang");
        c.TimeoutMs = 400;
        Check("timeout", Fails("hang", delegate { c.TestConnection(); }).Message.IndexOf("No answer") >= 0);
        c.TimeoutMs = 20000;
        Ctl("fault=");
        Check("works again after a timeout", c.TestConnection().IndexOf("2 parts") > 0);
        Creating(url, c);
        Refusals(c);
    }

    private static bool Created() { return Json.Str(Ctl("x=1"), "last").StartsWith("POST"); }

    private static void Creating(string url, PartDbClient c)
    {
        const string Label = "[)>~06|P9-NEW+CT-ND|1PNEW 1+|Q3|11ZPICK";
        PartNotFoundException missing = Fails("new label", delegate { c.Lookup(Label); }) as PartNotFoundException;
        Check("supplier label can be created", missing != null && missing.Label.Mpn == "NEW 1+" && missing.Label.Quantity == 3m);
        Check("typed text cannot", !(Fails("typed", delegate { c.Lookup("zzz"); }) is PartNotFoundException));
        Check("nor an unreadable label", !(Fails("unreadable", delegate { c.Lookup("[)>06PX1PYQ3"); }) is PartNotFoundException));

        c.ForgetLists(); // those from an earlier round
        System.Collections.Generic.List<Choice> categories = c.Categories();
        Check("categories, all pages, sorted", categories.Count == 3 && categories[0].Name == "Top \u2192 Connectors" && categories[0].Id == 8
            && categories[0].Iri == "/sub/api/categories/8");
        System.Collections.Generic.List<Choice> places = c.Locations();
        Check("locations", places.Count == 2 && places[1].Id == 6);

        NewPart p = new NewPart();
        p.Label = missing.Label;
        p.Amount = 3m;
        Fails("no category", delegate { c.CreatePart(p); });
        p.Category = categories[0];
        p.Location = places[0]; // full
        PartDbException full = Fails("full location", delegate { c.CreatePart(p); });
        Check("full location: " + full.Message, full is PartRefusedException && ((PartRefusedException)full).Location == "This location is full." && !full.OutcomeUnknown);
        Fails("still missing", delegate { c.Lookup(Label); });

        p.Location = places[1];
        LookupResult r = c.CreatePart(p);
        Check("created", r.Rows.Count == 1 && r.Rows[0].LotId == 3 && r.Rows[0].Amount == 3m && r.Title == "NEW 1+" && !r.Quantity.HasValue);
        string post = Json.Str(Ctl("x=1"), "last");
        Check("post format: " + post, post == "POST /sub/api/parts?_comment=Dolphin%20create%20part application/ld+json {\"name\":\"NEW 1+\",\"category\":\"/sub/api/categories/8\","
            + "\"manufacturer_product_number\":\"NEW 1+\",\"comment\":\"Supplier label: 9-NEW+CT-ND\",\"partLots\":[{\"amount\":3,\"storage_location\":\"/sub/api/storage_locations/6\"}]}");
        Check("found after creating", c.Lookup(Label).Rows[0].PartId == 3);
        Fails("not twice", delegate { c.CreatePart(p); });
        Check("nothing sent the second time", !Created());

        Ctl("created=&fault=save-and-drop");
        Check("dropped create is 'maybe saved'", Fails("dropped create", delegate { c.CreatePart(p); }).OutcomeUnknown);
        Ctl("fault=");
        Fails("retry after a lost answer makes no duplicate", delegate { c.CreatePart(p); });
        Check("retry sent nothing", !Created());

        Ctl("created=&integer=1");
        p.Amount = 1.5m;
        p.Location = null;
        Fails("server rounds a new lot", delegate { c.CreatePart(p); });
        Ctl("created=&integer=0");
        Check("no location", c.CreatePart(p).Rows[0].Location == "(no location)" && Json.Str(Ctl("x=1"), "last").IndexOf("storage_location") < 0);
        Ctl("created=");
    }

    /// <summary>Tries to create a part and says what was refused: category|location|message.</summary>
    private static string Refusal(PartDbClient c, NewPart p)
    {
        PartDbException ex = Fails("refusal", delegate { c.CreatePart(p); });
        PartRefusedException r = ex as PartRefusedException;
        if (r == null) return "other " + ex.Status + (ex.OutcomeUnknown ? ", maybe saved" : "");
        Check("a refusal keeps what was entered", r.Part == p && !r.OutcomeUnknown);
        return r.Category + "|" + r.Location + "|" + r.Message;
    }

    private static void Refusals(PartDbClient c)
    {
        const string Blocked = "Part-DB allows no parts in this location.";
        const string Again = "|Not created. Choose another location, then tap Create.";
        c.ForgetLists();
        NewPart p = new NewPart();
        p.Label = Barcode.Parse("[)>~06|1PNEW 3|Q1");
        p.Category = c.Categories()[0];
        p.Location = c.Locations()[0];
        p.Amount = 1m;

        Ctl("created=&refuse=validator.isSelectable");
        decimal before = Count("requests");
        Check("blocked location", Refusal(c, p) == "|" + Blocked + Again);
        Check("sent once", Count("requests") == before + 3 && Created()); // two lookups and the POST
        Check("remembered", c.RefusedLocations.Count == 1 && c.RefusedLocations[7] == Blocked);
        Check("lists are kept", !Loads(c));
        Ctl("refuse=validator.part_lot.only_existing");
        Check("only existing parts", Refusal(c, p) == "|This location only takes parts it already has." + Again);
        Ctl("refuse=validator.part_lot.single_part");
        Check("single part", Refusal(c, p) == "|This location is for a single part and has one." + Again);
        Ctl("refuse=Voll.");
        Check("translated by the server", Refusal(c, p) == "|Voll." + Again);

        Ctl("refuse=validator.isSelectable&also=category");
        Check("both", Refusal(c, p) == "Part-DB allows no parts in this category.|" + Blocked + "|Not created. Choose another category and location, then tap Create.");
        Choice seven = p.Location;
        p.Location = null;
        Check("category", Refusal(c, p) == "Part-DB allows no parts in this category.||Not created. Choose another category, then tap Create.");
        Ctl("also=partLots[0].storage_location");
        Check("location refused although none was sent", Refusal(c, p) == "|" + Blocked + Again);
        Ctl("also=name");
        Check("another field", Refusal(c, p) == "||Not created. Part-DB says: name: validator.isSelectable");
        Check("lists are still kept", !Loads(c));

        // Not a clear answer about the input: never offered for another try
        Ctl("also=crash");
        Check("500", Refusal(c, p) == "other 500, maybe saved");
        Ctl("also=bare");
        Check("400 without a reason", Refusal(c, p) == "other 400");
        Ctl("also=&fault=save-and-drop");
        Check("no answer", Refusal(c, p) == "other 0, maybe saved");
        Ctl("fault=&created=");

        p.Location = seven;
        c.Categories();
        Ctl("gone=1");
        Check("deleted location", Refusal(c, p) == "|This location is no longer in Part-DB." + Again);
        Check("a deleted location makes the lists load again", Loads(c) && c.Locations().Count == 1 && c.RefusedLocations.Count == 0);
        Ctl("gone=0&refuse=validator.part_lot.location_full");

        p.Location = c.Locations()[0];
        c.RefusedLocations[p.Location.Id] = "x";
        c.CreatePart(p);
        Check("forgotten once it works", c.RefusedLocations.Count == 0);
        Ctl("created=");
        c.ForgetLists();
    }

    // ---------------------------------------------------------------- lists kept on the device

    private static decimal Count(string what) { return Json.Num(Ctl("x=1"), what); }

    /// <summary>True if the client asked the server for its categories instead of using its own copy.</summary>
    private static bool Loads(PartDbClient c)
    {
        decimal before = Count("requests");
        c.Categories();
        return Count("requests") != before;
    }

    private static void Lists(string url, string otherUrl)
    {
        string file = Settings.ListFile("categories"), server = url + "/api/";
        PartDbClient c = new PartDbClient(url, " good ", _roots);
        c.ForgetLists();
        Check("forgetting deletes the files", !File.Exists(file) && !File.Exists(Settings.ListFile("storage_locations")));
        Check("lists are loaded once", Loads(c) && !Loads(c));
        c.Categories().Clear();
        Check("callers get a copy", c.Categories().Count == 3);

        PartDbClient next = Good(url); // as after a restart
        Check("list from the file", !Loads(next));
        Choice first = next.Categories()[0];
        Check("list file is complete", next.Categories().Count == 3 && first.Id == 8 && first.Iri == "/sub/api/categories/8" && first.Name == "Top \u2192 Connectors");
        byte[] good = ReadBytes(file);
        Check("no token in the file", Encoding.UTF8.GetString(good, 0, good.Length).IndexOf("good") < 0);
        Check("not for another server", KeptList.Read(otherUrl + "/api/", "categories") == null && KeptList.Read(server, "categories") != null);

        c.KeepLists = TimeSpan.Zero;
        Check("old lists are loaded again", Loads(c) && Loads(c));
        KeptList k = KeptList.Read(server, "categories");
        k.Loaded = DateTime.UtcNow.AddHours(-23);
        k.Write(server, "categories");
        Check("a file of 23 hours is used", !Loads(Good(url)));
        k.Loaded = DateTime.UtcNow.AddHours(-25);
        k.Write(server, "categories");
        Check("a file of 25 hours is not", Loads(Good(url)));
        k.Loaded = DateTime.UtcNow.AddHours(1);
        k.Write(server, "categories");
        Check("nor one from the future", Loads(Good(url)));

        bool trusted = false;
        for (int n = 0; n < good.Length; n += 3)
        {
            WriteBytes(file, good, n);
            if (KeptList.Read(server, "categories") != null) trusted = true;
        }
        WriteBytes(file, good, good.Length - 1);
        Check("a half-written file is never used", !trusted && KeptList.Read(server, "categories") == null);
        for (int n = 3; n < good.Length; n += 3) // after the byte order mark
        {
            byte[] bad = (byte[])good.Clone();
            bad[n] ^= 1;
            WriteBytes(file, bad, bad.Length);
            if (KeptList.Read(server, "categories") != null) trusted = true;
        }
        Check("nor a damaged one", !trusted);
        Check("a damaged file is replaced", Loads(Good(url)) && !Loads(Good(url)));
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            c = Good(url);
            Check("a locked file does no harm", c.Categories().Count == 3 && !Loads(c));
            c.ForgetLists();
            Check("nor if it cannot be deleted", Loads(c));
        }
        c = Good(url);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) c.ForgetLists();
        Check("a forgotten file is not used, even if it is still there", File.Exists(file) && Loads(c));

        c.ForgetLists();
        Ctl("short=1");
        Check("incomplete lists are not kept", Loads(c) && Loads(c) && !File.Exists(file));
        Ctl("short=0");
        Check("refresh", c.RefreshLists() == "Loaded 3 categories and 2 locations.");

        c.Lookup("S0007");
        Check("a known location changes nothing", !Loads(c));
        k = KeptList.Read(server, "storage_locations");
        k.Choices.RemoveAll(delegate(Choice x) { return x.Id == 7; });
        k.Write(server, "storage_locations");
        c = Good(url);
        Check("location list without 7", c.Locations().Count == 1);
        c.Lookup("S0007");
        Check("a new location makes the lists load again", c.Locations().Count == 2 && Loads(c));

        NewPart p = new NewPart();
        p.Label = Barcode.Parse("[)>~06|1PNEW 2|Q1");
        p.Category = c.Categories()[0];
        p.Location = c.Locations()[0]; // full
        Ctl("created=");
        Fails("full", delegate { c.CreatePart(p); });
        Check("a refused choice does not make the lists load again", !Loads(c));

        Ctl("amount=10");
        c.Lookup("L0001");
        Ctl("amount=12");
        Check("stock is never kept", c.Lookup("L0001").Rows[0].Amount == 12m && c.Lookup("my_code").Rows[0].Amount == 12m);
        c.ForgetLists();
    }

    private static byte[] ReadBytes(string file)
    {
        using (FileStream f = new FileStream(file, FileMode.Open))
        {
            byte[] b = new byte[f.Length];
            f.Read(b, 0, b.Length);
            return b;
        }
    }

    private static void WriteBytes(string file, byte[] data, int count)
    {
        using (FileStream f = new FileStream(file, FileMode.Create)) f.Write(data, 0, count);
    }

    // ---------------------------------------------------------------- https only

    private static void Secure(string url, Hashtable port)
    {
        Ctl("amount=10&unknown=0");
        PartDbClient c = Good(url);
        decimal before = Json.Num(Ctl("x=1"), "connections");
        c.Lookup("L0001");
        c.ChangeStock(1, StockAction.Add, 1m);
        Check("one connection for a lookup and a change", Json.Num(Ctl("x=1"), "connections") == before + 1);

        Ctl("fault=drop-after-reply");
        c.Lookup("P0001");
        Check("a lookup survives a dropped connection", c.Lookup("P0001").Rows.Count == 2);
        Ctl("fault=");

        decimal requests = Json.Num(Ctl("x=1"), "requests");
        Refused(port, "wronghost", "not for localhost");
        Refused(port, "expired", "clock");
        Refused(port, "untrusted", "not trusted");
        Refused(port, "tls10", "No secure connection");
        Check("no token sent to a refused server", Json.Num(Ctl("x=1"), "requests") == requests);

        Check("ip address", Fails("ip", delegate { Good("https://127.0.0.1:" + port["https"]).TestConnection(); }).Message.IndexOf("name") > 0);
        Check("missing roots", Fails("roots", delegate { new PartDbClient(url, "good", "nope.pem").TestConnection(); }).Message.IndexOf("roots.pem") > 0);
    }

    private static int Ask(HttpsConnection c)
    {
        return c.Send("GET", "/sub/api/part_lots/1", "Authorization: Bearer good\r\n", null).Status;
    }

    private static void Sessions(string url, int port)
    {
        HttpsConnection c = new HttpsConnection("localhost", port, _roots);
        Check("first handshake is a full one", Ask(c) == 200 && !c.Resumed);
        for (int i = 0; i < 3; i++)
        {
            c.Close();
            Check("session resumed", Ask(c) == 200 && c.Resumed);
        }
        HttpsConnection other = new HttpsConnection("localhost", port, _roots);
        Check("another connection has its own full check", Ask(other) == 200 && !other.Resumed);
        other.Close();

        c.Close();
        Ctl("next=drop");
        Check("a server that stumbles over a session gets a full handshake", Ask(c) == 200 && !c.Resumed);
        c.Close();
        Check("and can resume that one", Ask(c) == 200 && c.Resumed);
        Ctl("next=drop");
        Fails("without a session there is no second try", delegate { Ask(new HttpsConnection("localhost", port, _roots)); });

        // The certificate's dates count for resumed sessions too
        decimal requests = Count("requests");
        c.Close();
        c.UtcNow = delegate { return DateTime.UtcNow.AddDays(31); };
        Check("expired since", Fails("expired since", delegate { Ask(c); }).Message.IndexOf("clock") > 0);
        c.UtcNow = delegate { return DateTime.UtcNow; };
        Check("the refused session is gone", Ask(c) == 200 && !c.Resumed);
        Check("nothing was sent meanwhile", Count("requests") == requests + 1);

        // The server gets another certificate while a session is kept
        c.Close();
        Ctl("cert=renewed");
        Check("a renewed certificate is checked", Ask(c) == 200 && !c.Resumed);
        requests = Count("requests");
        foreach (string bad in new string[] { "untrusted", "wronghost", "expired" })
        {
            c.Close();
            Ctl("cert=" + bad);
            Fails(bad + " after a good session", delegate { Ask(c); });
            Fails(bad + " again", delegate { Ask(c); });
            Check("no token sent to " + bad, Count("requests") == requests);
            Ctl("cert=");
            Check("good again after " + bad, Ask(c) == 200 && !c.Resumed);
            requests++;
        }

        // Writes keep their rule on a resumed connection
        c.Close();
        Ctl("amount=10&fault=save-and-drop");
        requests = Count("requests");
        PartDbException lost = Fails("write on a resumed connection", delegate
        {
            c.Send("PATCH", "/sub/api/part_lots/1", "Authorization: Bearer good\r\nContent-Type: application/merge-patch+json\r\n", Encoding.UTF8.GetBytes("{\"amount\":11}"));
        });
        Check("maybe saved, and sent once", lost.OutcomeUnknown && c.Resumed && Amount() == 11m && Count("requests") == requests + 1);
        Ctl("fault=");

        // How long an idle connection is kept
        Ask(c);
        Check("idle time if the server says nothing", c.MaxIdleMs == 3500);
        foreach (string s in new string[] { "5 3500", "15 13500", "9999 30000", "1 -500" })
        {
            Ctl("keep=" + s.Split(' ')[0]);
            Ask(c);
            Check("idle time for " + s, c.MaxIdleMs == int.Parse(s.Split(' ')[1]));
        }
        decimal connections = Count("connections");
        Ask(c);
        Check("not used again if the server hardly waits", Count("connections") == connections + 1);
        Ctl("keep=");
        c.Close();
    }

    /// <summary>The connection made at program start.</summary>
    private static void Ahead(string url)
    {
        PartDbClient c = Good(url);
        decimal connections = Count("connections"), requests = Count("requests");
        c.Prepare().Join();
        Check("connecting ahead asks nothing", Count("requests") == requests);
        Check("lookup on the prepared connection", c.Lookup("L0001").Rows.Count == 1 && Count("connections") == connections + 1);

        c = Good(url);
        Ctl("next=stall");
        c.TimeoutMs = 1000;
        Thread t = c.Prepare();
        for (int i = 0; i < 200 && Json.Str(Ctl("x=1"), "next").Length > 0; i++) Thread.Sleep(5);
        Check("a stalled one holds up no scan", c.Lookup("L0001").Rows.Count == 1 && !t.Join(0));
        t.Join();
        Check("nor does it matter later", c.Lookup("L0001").Rows.Count == 1);

        c = Good(url);
        Ctl("next=drop");
        c.Prepare().Join();
        Check("a failed one does no harm", c.Lookup("L0001").Rows.Count == 1);
        Check("none for http", Good("http://localhost:1").Prepare() == null);
    }

    private static void Refused(Hashtable port, string server, string reason)
    {
        string m = Fails(server, delegate { Good("https://localhost:" + port[server] + "/sub").TestConnection(); }).Message;
        Check(server + ": " + m, m.IndexOf(reason) >= 0);
    }

    private static string ReadLog()
    {
        using (StreamReader r = new StreamReader(Settings.LogFile, Encoding.UTF8)) return r.ReadToEnd();
    }

    private static void LogTests()
    {
        string log = ReadLog();
        foreach (string s in new string[] { "Scan L0001 -> Lot 1", "supplier label, part number NE555", "<1D>1PNE555", "PATCH ", "{\"amount\":15}",
            "  404, ", "not JSON: <html>", "TLS connected", "Certificate refused", "It covers: other.test", "timeout: True", "socket error", "[ConnectFailure]" })
            Check("log has " + s, log.IndexOf(s) >= 0);
        Check("log has no authorization", log.IndexOf("Bearer") < 0);

        File.Copy(Settings.LogFile, Path.Combine(Path.GetDirectoryName(Settings.LogFile), "sample-log.txt"), true);
        Log.Token = "s3cret";
        Log.Write("a s3cret b tcp_0123abc c");
        log = ReadLog();
        Check("token removed", log.IndexOf("a (token) b (token) c") > 0 && log.IndexOf("s3cret") < 0 && log.IndexOf("0123abc") < 0);

        string line = new string('x', 50000);
        for (int i = 0; i < 20; i++) Log.Write(line);
        Check("log stays small", new FileInfo(Settings.LogFile).Length <= Log.MaxBytes + 51000 && new FileInfo(Settings.OldLogFile).Length <= Log.MaxBytes + 51000);

        using (new FileStream(Settings.LogFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Log.Write("locked");
        Check("a locked log does no harm", true);
    }

    private static int Online(string roots, string host, bool expected)
    {
        HttpsConnection c = new HttpsConnection(host, 443, roots);
        bool ok;
        string text;
        try { text = "HTTP " + c.Send("GET", "/", "User-Agent: PartDbScanner-test\r\n", null).Status + ", handshake " + c.HandshakeMs + " ms"; ok = true; }
        catch (PartDbException ex) { text = ex.Message; ok = false; }
        c.Close();
        Console.WriteLine((ok == expected ? "PASS " : "FAIL ") + host + ": " + text);
        return ok == expected ? 0 : 1;
    }
}
