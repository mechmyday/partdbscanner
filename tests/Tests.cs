using System;
using System.Collections;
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
        JsonTests();
        Certificates(args[0]);
        Console.WriteLine("http:");
        Api("http://localhost:" + port["http"] + "/sub");
        Console.WriteLine("https:");
        string https = "https://localhost:" + port["https"] + "/sub";
        Api(https);
        Ctl("chunked=1");
        Api(https);
        Ctl("chunked=0");
        Secure(https, port);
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
        b = Barcode.Parse(">[)>06\u001DK1\u001D1PBC547\u001DQ100");
        Check("old mouser", b.Mpn == "BC547" && b.Quantity == 100m);
        b = Barcode.Parse("{pbn:X,on:Y,pc:C123,pm:RC0402,qty:500,mc:}");
        Check("lcsc", b.IsVendor && b.Mpn == "RC0402" && b.Quantity == 500m);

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
        Ctl("amount=10&unknown=0");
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
