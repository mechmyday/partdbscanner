using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

/// <summary>
/// A fake Part-DB over http and https, using Windows' own TLS. Runs on the PC only.
/// Argument: a folder that receives test certificates. Prints one "name port" line
/// per listener, then "ready", and runs until it is stopped.
/// </summary>
public static class FakeServer
{
    private static readonly object Sync = new object();
    private static decimal _amount = 10m;
    private static bool _unknown, _integerOnly, _chunked;
    private static string _fault = "";   // save-and-drop, hang, drop-after-reply
    private static string _last = "";
    private static string _created = ""; // a part made with POST, as JSON
    private static int _connections, _requests;
    private static string _next = "";    // drop, stall: what happens to the next TLS connection, before its handshake
    private static string _cert = "";    // served by "https" instead of its own certificate
    private static string _keep = "";    // seconds to announce in a Keep-Alive header
    private static bool _short;          // lists have fewer entries than they claim
    private static string _refuse = "validator.part_lot.location_full"; // why location 7 takes no new parts
    private static bool _gone;           // location 7 was deleted
    private static string _also = "";    // another field that is refused, or: bare, crash
    private static Dictionary<string, X509Certificate2> _certs;

    public static void Main(string[] a)
    {
        Dictionary<string, X509Certificate2> certs = _certs = MakeCertificates(a[0]);
        Listen("http", null, SslProtocols.None);
        Listen("https", certs["good"], SslProtocols.Tls12);
        Listen("wronghost", certs["wronghost"], SslProtocols.Tls12);
        Listen("expired", certs["expired"], SslProtocols.Tls12);
        Listen("untrusted", certs["untrusted"], SslProtocols.Tls12);
        Listen("tls10", certs["good"], SslProtocols.Tls);
        Console.WriteLine("ready");
        Thread.Sleep(Timeout.Infinite);
    }

    // ---------------------------------------------------------------- certificates

    private static int _serial;
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static X509Certificate2 Issue(string cn, string dns, bool ca, X509Certificate2 issuer, int fromDays, int toDays, string eku, bool ec)
    {
        CertificateRequest r;
        RSA rsa = null;
        ECDsa ecdsa = null;
        if (ec) r = new CertificateRequest("CN=" + cn, ecdsa = new ECDsaCng(384), HashAlgorithmName.SHA384);
        else r = new CertificateRequest("CN=" + cn, rsa = new RSACng(2048), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        r.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, true));
        r.CertificateExtensions.Add(new X509KeyUsageExtension(ca ? X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign : X509KeyUsageFlags.DigitalSignature, true));
        if (eku != null)
        {
            OidCollection o = new OidCollection();
            o.Add(new Oid(eku));
            r.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(o, false));
        }
        if (dns != null)
        {
            SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
            san.AddDnsName(dns);
            r.CertificateExtensions.Add(san.Build());
        }
        DateTimeOffset from = Now.AddDays(fromDays), to = Now.AddDays(toDays);
        if (issuer == null) return r.CreateSelfSigned(from, to);
        X509SignatureGenerator g = issuer.GetECDsaPrivateKey() != null
            ? X509SignatureGenerator.CreateForECDsa(issuer.GetECDsaPrivateKey())
            : X509SignatureGenerator.CreateForRSA(issuer.GetRSAPrivateKey(), RSASignaturePadding.Pkcs1);
        using (X509Certificate2 bare = r.Create(issuer.SubjectName, g, from, to, BitConverter.GetBytes(0x01000000 + ++_serial)))
            return ec ? bare.CopyWithPrivateKey(ecdsa) : bare.CopyWithPrivateKey(rsa);
    }

    private static string Pem(byte[] der)
    {
        return "-----BEGIN CERTIFICATE-----\n" + Convert.ToBase64String(der, Base64FormattingOptions.InsertLineBreaks) + "\n-----END CERTIFICATE-----\n";
    }

    private static Dictionary<string, X509Certificate2> MakeCertificates(string dir)
    {
        const string Server = "1.3.6.1.5.5.7.3.1", ClientOnly = "1.3.6.1.5.5.7.3.2";
        X509Certificate2 root = Issue("Test Root", null, true, null, -100, 100, null, false);
        X509Certificate2 ecRoot = Issue("Test EC Root", null, true, null, -100, 100, null, true);
        X509Certificate2 other = Issue("Other Root", null, true, null, -100, 100, null, false);
        X509Certificate2 fake = Issue("Test Root", null, true, null, -100, 100, null, false); // same name, other key
        X509Certificate2 mid = Issue("Test Mid", null, true, root, -50, 50, null, false);
        X509Certificate2 oldMid = Issue("Old Mid", null, true, root, -50, -1, null, false);
        X509Certificate2 ecMid = Issue("Test EC Mid", null, true, ecRoot, -50, 50, null, true);
        X509Certificate2 good = Issue("leaf", "localhost", false, mid, -1, 30, Server, false);
        X509Certificate2 expired = Issue("leaf", "localhost", false, root, -30, -1, Server, false);
        X509Certificate2 wrong = Issue("leaf", "other.test", false, root, -1, 30, Server, false);

        File.WriteAllText(Path.Combine(dir, "test-roots.pem"), "# test\n" + Pem(root.RawData) + Pem(ecRoot.RawData));
        Save(dir, "good", good, mid);
        Save(dir, "good-with-root", good, mid, root);
        Save(dir, "good-ec", Issue("leaf", "localhost", false, ecMid, -1, 30, Server, true), ecMid);
        Save(dir, "good-wildcard", Issue("leaf", "*.example.test", false, mid, -1, 30, Server, false), mid);
        Save(dir, "good-extra-junk", good, other, mid);
        Save(dir, "bad-no-intermediate", good);
        Save(dir, "bad-host", wrong);
        Save(dir, "bad-cn-only", Issue("localhost", null, false, mid, -1, 30, Server, false), mid);
        Save(dir, "bad-expired", expired);
        Save(dir, "bad-not-yet", Issue("leaf", "localhost", false, root, 5, 30, Server, false));
        Save(dir, "bad-expired-intermediate", Issue("leaf", "localhost", false, oldMid, -1, 30, Server, false), oldMid);
        Save(dir, "bad-root", Issue("leaf", "localhost", false, other, -1, 30, Server, false), other);
        Save(dir, "bad-fake-root", Issue("leaf", "localhost", false, fake, -1, 30, Server, false), fake);
        Save(dir, "bad-self-signed", Issue("leaf", "localhost", false, null, -1, 30, Server, false));
        Save(dir, "bad-issued-by-leaf", Issue("leaf2", "localhost", false, good, -1, 30, Server, false), good, mid);
        Save(dir, "bad-usage", Issue("leaf", "localhost", false, mid, -1, 30, ClientOnly, false), mid);
        byte[] forged = (byte[])good.RawData.Clone();
        forged[forged.Length - 1] ^= 1; // last byte of the signature
        File.WriteAllText(Path.Combine(dir, "bad-signature.pem"), Pem(forged) + Pem(mid.RawData));

        // Windows sends no intermediates that are not installed, so servers use leaves issued by the root
        Dictionary<string, X509Certificate2> d = new Dictionary<string, X509Certificate2>();
        d["good"] = Usable(Issue("leaf", "localhost", false, root, -1, 30, Server, false));
        d["renewed"] = Usable(Issue("leaf", "localhost", false, root, -1, 60, Server, false));
        d["wronghost"] = Usable(wrong);
        d["expired"] = Usable(expired);
        d["untrusted"] = Usable(Issue("leaf", "localhost", false, other, -1, 30, Server, false));
        return d;
    }

    private static void Save(string dir, string name, params X509Certificate2[] chain)
    {
        StringBuilder b = new StringBuilder();
        foreach (X509Certificate2 c in chain) b.Append(Pem(c.RawData));
        File.WriteAllText(Path.Combine(dir, name + ".pem"), b.ToString());
    }

    /// <summary>Windows' TLS only accepts a key that was imported.</summary>
    private static X509Certificate2 Usable(X509Certificate2 c)
    {
        return new X509Certificate2(c.Export(X509ContentType.Pfx, "x"), "x");
    }

    // ---------------------------------------------------------------- connections

    private static void Listen(string name, X509Certificate2 cert, SslProtocols version)
    {
        TcpListener l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        Console.WriteLine(name + " " + ((IPEndPoint)l.LocalEndpoint).Port);
        Thread t = new Thread(delegate()
        {
            while (true)
            {
                TcpClient c = l.AcceptTcpClient();
                Thread h = new Thread(delegate() { Connection(c, name, cert, version); });
                h.IsBackground = true;
                h.Start();
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    private static void Connection(TcpClient c, string name, X509Certificate2 cert, SslProtocols version)
    {
        try
        {
            using (c)
            {
                Stream s = c.GetStream();
                if (cert != null)
                {
                    string next;
                    lock (Sync)
                    {
                        next = _next;
                        _next = "";
                        if (name == "https" && _cert.Length > 0) cert = _certs[_cert];
                    }
                    if (next == "drop") return;
                    if (next == "stall") Thread.Sleep(Timeout.Infinite);
                    SslStream tls = new SslStream(s);
                    tls.AuthenticateAsServer(cert, false, version, false);
                    s = tls;
                    Interlocked.Increment(ref _connections);
                }
                while (Answer(s)) { }
            }
        }
        catch (IOException) { }
        catch (AuthenticationException) { }
    }

    private static string Line(Stream s)
    {
        StringBuilder b = new StringBuilder();
        int c;
        while ((c = s.ReadByte()) != '\n')
        {
            if (c < 0) throw new EndOfStreamException();
            if (c != '\r') b.Append((char)c);
        }
        return b.ToString();
    }

    private static bool Answer(Stream s)
    {
        string[] first = Line(s).Split(' ');
        Dictionary<string, string> h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string line;
        while ((line = Line(s)).Length > 0) h[line.Substring(0, line.IndexOf(':'))] = line.Substring(line.IndexOf(':') + 1).Trim();
        if (h.ContainsKey("Expect")) s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"), 0, 25);
        byte[] body = new byte[h.ContainsKey("Content-Length") ? int.Parse(h["Content-Length"]) : 0];
        for (int got = 0; got < body.Length; ) got += s.Read(body, got, body.Length - got);

        int status = 200;
        string text, location = null, fault;
        bool chunked;
        lock (Sync)
        {
            if (first[1].StartsWith("/ctl?")) text = Control(first[1].Substring(5));
            else
            {
                _requests++;
                string type;
                h.TryGetValue("Content-Type", out type);
                _last = first[0] + " " + first[1] + " " + type + " " + Encoding.UTF8.GetString(body);
                string auth;
                h.TryGetValue("Authorization", out auth);
                text = first[0] == "POST" && type != "application/ld+json" ? "{\"detail\":\"wrong Content-Type\"}"
                    : Reply(first[0], first[1], auth, Encoding.UTF8.GetString(body), out status, out location);
                if (text.Contains("wrong Content-Type")) status = 415;
            }
            fault = first[1].StartsWith("/ctl?") ? "" : _fault;
            chunked = _chunked;
        }
        if (fault == "save-and-drop" && first[0] != "GET") return false;
        if (fault == "hang") { Thread.Sleep(Timeout.Infinite); }

        bool close = h.ContainsKey("Connection") && h["Connection"].ToLower() == "close";
        byte[] data = Encoding.UTF8.GetBytes(text);
        StringBuilder head = new StringBuilder("HTTP/1.1 " + status + " X\r\nContent-Type: application/ld+json\r\nDate: " + DateTime.UtcNow.ToString("r") + "\r\n");
        if (location != null) head.Append("Location: " + location + "\r\n");
        if (close) head.Append("Connection: close\r\n");
        // Like Apache, which sends it only to clients that ask
        else if (_keep.Length > 0 && h.ContainsKey("Connection") && h["Connection"].ToLower() == "keep-alive")
            head.Append("Keep-Alive: timeout=" + _keep + ", max=100\r\nConnection: Keep-Alive\r\n");
        MemoryStream m = new MemoryStream();
        if (chunked)
        {
            byte[] hb = Encoding.ASCII.GetBytes(head + "Transfer-Encoding: chunked\r\n\r\n");
            m.Write(hb, 0, hb.Length);
            for (int i = 0; i < data.Length; i += 100)
            {
                int n = Math.Min(100, data.Length - i);
                byte[] size = Encoding.ASCII.GetBytes(n.ToString("X") + ";x=y\r\n");
                m.Write(size, 0, size.Length);
                m.Write(data, i, n);
                m.Write(new byte[] { 13, 10 }, 0, 2);
            }
            byte[] end = Encoding.ASCII.GetBytes("0\r\nX-Trailer: 1\r\n\r\n");
            m.Write(end, 0, end.Length);
        }
        else
        {
            byte[] hb = Encoding.ASCII.GetBytes(head + "Content-Length: " + data.Length + "\r\n\r\n");
            m.Write(hb, 0, hb.Length);
            m.Write(data, 0, data.Length);
        }
        s.Write(m.ToArray(), 0, (int)m.Length);
        s.Flush();
        return !close && fault != "drop-after-reply";
    }

    private static string Control(string query)
    {
        foreach (string p in query.Split('&'))
        {
            string v = p.Substring(p.IndexOf('=') + 1);
            switch (p.Substring(0, p.IndexOf('=')))
            {
                case "amount": _amount = decimal.Parse(v, CultureInfo.InvariantCulture); break;
                case "unknown": _unknown = v == "1"; break;
                case "integer": _integerOnly = v == "1"; break;
                case "chunked": _chunked = v == "1"; break;
                case "fault": _fault = v; break;
                case "created": _created = v; break;
                case "next": _next = v; break;
                case "cert": _cert = v; break;
                case "keep": _keep = v; break;
                case "refuse": _refuse = v; break;
                case "gone": _gone = v == "1"; break;
                case "also": _also = Uri.UnescapeDataString(v); break;
                case "short": _short = v == "1"; break;
            }
        }
        return "{\"amount\":" + Num(_amount) + ",\"connections\":" + _connections + ",\"requests\":" + _requests + ",\"next\":\"" + _next + "\""
            + ",\"last\":\"" + _last.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
    }

    // ---------------------------------------------------------------- Part-DB

    private static string Num(decimal d) { return d.ToString("0.######", CultureInfo.InvariantCulture); }

    private static string Reply(string method, string url, string auth, string body, out int status, out string location)
    {
        status = 200;
        location = null;
        int q = url.IndexOf('?');
        string path = (q < 0 ? url : url.Substring(0, q)).Substring("/sub".Length);
        Dictionary<string, string> query = new Dictionary<string, string>();
        if (q >= 0) foreach (string p in url.Substring(q + 1).Split('&')) query[p.Substring(0, p.IndexOf('='))] = Uri.UnescapeDataString(p.Substring(p.IndexOf('=') + 1));

        if (path.StartsWith("/moved")) { status = 301; location = "https://new/api/parts"; return ""; }
        if (path.StartsWith("/html")) return "<html>";
        if (auth != "Bearer good") { status = 401; return "{}"; }
        if (method == "PATCH" && path == "/api/part_lots/1")
        {
            string v = body.Substring(body.IndexOf("\"amount\":") + 9);
            _amount = decimal.Parse(v.Substring(0, v.IndexOfAny(new char[] { ',', '}' })), CultureInfo.InvariantCulture);
            if (_integerOnly) _amount = Math.Round(_amount);
            if (body.Contains("\"instock_unknown\":false")) _unknown = false;
            return Lot(1, true);
        }
        if (method == "POST" && path == "/api/parts") return Create(body, out status);
        switch (path)
        {
            case "/api/categories": return Page(query, "categories", "Resistors", "ICs", "Connectors");
            case "/api/storage_locations": return _gone ? Page(query, "storage_locations", "Shelf A") : Page(query, "storage_locations", "Shelf A", "Cabinet");
            case "/api/part_lots/1": return Lot(1, true);
            case "/api/parts/1": return Part(1);
            case "/api/storage_locations/7": return "{\"id\":7,\"name\":\"Shelf A\"}";
            case "/api/part_lots": return query["user_barcode"].StartsWith("my") ? List(Lot(1, true)) : List();
            case "/api/parts":
                if (_created.Length > 0) return List(Part(1), Part(2), _created);
                if (!query.ContainsKey("name")) return List(Part(1), Part(2)); // like a server that ignores the filter
                return query["name"].ToLower() == "%lm%" ? List(Part(2)) : List();
        }
        status = 404;
        return "{\"detail\":\"Not Found\"}";
    }

    /// <summary>Two per page, although the client asks for more. IDs start at 6.</summary>
    private static string Page(Dictionary<string, string> query, string kind, params string[] names)
    {
        List<string> items = new List<string>();
        for (int i = (int.Parse(query["page"]) - 1) * 2; i < names.Length && items.Count < 2; i++)
            items.Add("{\"@id\":\"/sub/api/" + kind + "/" + (6 + i) + "\",\"id\":" + (6 + i) + ",\"name\":\"" + names[i] + "\",\"full_path\":\"Top \u2192 " + names[i] + "\"}");
        return "{\"hydra:totalItems\":" + (names.Length + (_short ? 1 : 0)) + ",\"hydra:member\":[" + string.Join(",", items.ToArray()) + "]}";
    }

    private static string Field(string body, string name)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(body, "\"" + name + "\":(\"[^\"]*\"|[0-9.]+)");
        return m.Success ? m.Groups[1].Value : "null";
    }

    private static string Create(string body, out int status)
    {
        bool seven = Field(body, "storage_location").Contains("/7\"");
        status = 500;
        if (_also == "crash") return "{\"detail\":\"Internal Server Error\"}";
        status = 400;
        if (_also == "bare") return "<html>";
        if (seven && _gone) return "{\"@type\":\"hydra:Error\",\"status\":400,\"detail\":\"Item not found for \\\"\\/sub\\/api\\/storage_locations\\/7\\\".\"}";
        status = 422;
        if (seven && _also.Length > 0) return Violations("partLots[0].storage_location", _refuse, _also, "validator.isSelectable");
        if (_also.Length > 0) return Violations(_also, "validator.isSelectable");
        if (seven) return Violations("partLots[0].storage_location", _refuse);
        status = 201;
        decimal amount = decimal.Parse(Field(body, "amount"), CultureInfo.InvariantCulture);
        _created = "{\"id\":3,\"name\":" + Field(body, "name") + ",\"ipn\":null,\"manufacturer_product_number\":" + Field(body, "manufacturer_product_number")
            + ",\"partLots\":[{\"@id\":\"/sub/api/part_lots/3\",\"id\":3,\"description\":\"\",\"amount\":" + Num(_integerOnly ? Math.Round(amount) : amount)
            + ",\"instock_unknown\":false,\"storage_location\":" + (Field(body, "storage_location") == "null" ? "null" : "{\"@id\":" + Field(body, "storage_location") + ",\"name\":\"Shelf A\"}") + "}]}";
        return _created;
    }

    /// <summary>A refusal the way API Platform writes it. Arguments: path, message, path, message...</summary>
    private static string Violations(params string[] v)
    {
        string list = "", detail = "";
        for (int i = 0; i < v.Length; i += 2)
        {
            list += (i > 0 ? "," : "") + "{\"propertyPath\":\"" + v[i] + "\",\"message\":\"" + v[i + 1] + "\",\"code\":null}";
            detail += (i > 0 ? "\\n" : "") + v[i] + ": " + v[i + 1];
        }
        return "{\"@type\":\"ConstraintViolation\",\"status\":422,\"violations\":[" + list + "],\"detail\":\"" + detail + "\",\"hydra:description\":\"" + detail + "\"}";
    }

    private static string Lot(int id, bool standalone)
    {
        return "{\"@id\":\"/sub/api/part_lots/" + id + "\",\"id\":" + id + ",\"description\":\"\",\"user_barcode\":" + (id == 1 ? "\"my_code\"" : "null")
            + ",\"amount\":" + (id == 1 ? Num(_amount) : "3.0") + ",\"instock_unknown\":" + (id == 1 && _unknown ? "true" : "false")
            + ",\"storage_location\":{\"@id\":\"/sub/api/storage_locations/" + (id == 1 ? 7 : 8) + "\",\"name\":\"Shelf " + (id == 1 ? "A" : "B") + "\"}"
            + (standalone ? ",\"part\":\"/sub/api/parts/1\"" : "") + "}";
    }

    private static string Part(int id)
    {
        return id == 1
            ? "{\"id\":1,\"name\":\"NE555P \u00b5\",\"ipn\":\"IPN-1\",\"manufacturer_product_number\":\"NE555\",\"partLots\":[" + Lot(1, false) + "," + Lot(2, false) + "]}"
            : "{\"id\":2,\"name\":\"LM358\",\"ipn\":null,\"manufacturer_product_number\":\"\",\"partLots\":[]}";
    }

    private static string List(params string[] items)
    {
        return "{\"hydra:totalItems\":" + items.Length + ",\"hydra:member\":[" + string.Join(",", items) + "]}";
    }
}
