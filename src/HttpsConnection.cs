using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using Org.BouncyCastle.X509;
using Timeout = System.Threading.Timeout; // BouncyCastle has one too

namespace PartDbScanner
{
    public sealed class HttpReply
    {
        public int Status;
        public string Location = "";
        public string Date = "";
        public string Text = "";
    }

    /// <summary>
    /// HTTP/1.1 over TLS 1.2 to one server. Windows Mobile's own HTTPS stops at
    /// TLS 1.0, so this uses BouncyCastle. Not safe for use by several threads.
    /// </summary>
    public sealed class HttpsConnection
    {
        // Short, because Apache drops an idle connection after 5 seconds
        private const int MaxIdleMs = 3500;
        private const int MaxReply = 16 * 1024 * 1024;

        private readonly string _host;
        private readonly int _port;
        private readonly string _rootsFile;
        private IList _roots;
        private byte[] _trustedLeaf; // passed the full check already

        private GuardedStream _socket;
        private TlsClientProtocol _tls;
        private int _lastUse;

        public int TimeoutMs = 20000;
        /// <summary>Time the last TLS handshake took, including the certificate check.</summary>
        public int HandshakeMs;

        public HttpsConnection(string host, int port, string rootsFile)
        {
            _host = host;
            _port = port;
            _rootsFile = rootsFile;
        }

        /// <param name="headers">complete header lines, each ending in CR LF</param>
        public HttpReply Send(string method, string path, string headers, byte[] body)
        {
            StringBuilder h = new StringBuilder();
            h.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\nHost: ").Append(_host);
            if (_port != 443) h.Append(':').Append(_port);
            h.Append("\r\n").Append(headers);
            if (body != null) h.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            h.Append("\r\n");
            byte[] head = Encoding.UTF8.GetBytes(h.ToString());
            byte[] request = new byte[head.Length + (body == null ? 0 : body.Length)];
            Array.Copy(head, 0, request, 0, head.Length);
            if (body != null) Array.Copy(body, 0, request, head.Length, body.Length);

            bool write = method != "GET";
            while (true)
            {
                bool reused = _tls != null && unchecked(Environment.TickCount - _lastUse) < MaxIdleMs;
                if (!reused) Open();
                try
                {
                    _tls.Stream.Write(request, 0, request.Length);
                    _tls.Stream.Flush();
                    bool keep;
                    HttpReply reply = ReadReply(out keep);
                    if (keep) _lastUse = Environment.TickCount;
                    else Close();
                    return reply;
                }
                catch (Exception ex)
                {
                    bool timedOut = _socket != null && _socket.TimedOut;
                    Log.Error("https exchange, reused connection: " + reused + ", timeout: " + timedOut, ex);
                    Close();
                    // The server may have dropped an idle connection. Asking again is
                    // harmless for a GET; a write must never be repeated.
                    if (reused && !write && !timedOut) continue;
                    throw new PartDbException(timedOut ? "No answer from the server (timeout)." : "The connection broke off (" + ex.Message + ").", 0, write);
                }
            }
        }

        public void Close()
        {
            TlsClientProtocol tls = _tls;
            GuardedStream socket = _socket;
            _tls = null;
            _socket = null;
            try { if (tls != null) tls.Close(); }
            catch (Exception) { } // it is being thrown away
            if (socket != null) socket.Close();
        }

        // ---------------------------------------------------------------- connecting

        private void Open()
        {
            Close();
            if (_roots == null)
            {
                try { _roots = CertificateCheck.Load(_rootsFile); }
                catch (Exception ex) { throw new PartDbException("Cannot read roots.pem, which must be next to the program: " + ex.Message); }
                if (_roots.Count == 0) { _roots = null; throw new PartDbException("roots.pem contains no certificates."); }
            }

            IPAddress address = Resolve();
            Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try { s.Connect(new IPEndPoint(address, _port)); }
            catch (SocketException ex)
            {
                Log.Error("connect to " + address + ":" + _port, ex);
                s.Close();
                throw new PartDbException("Cannot reach the server. Check Wi-Fi and the address.");
            }

            _socket = new GuardedStream(s, TimeoutMs);
            TlsClientProtocol tls = new TlsClientProtocol(_socket);
            Client client = new Client(this);
            int start = Environment.TickCount;
            try { tls.Connect(client); }
            catch (Exception ex)
            {
                bool timedOut = _socket.TimedOut;
                Log.Error("TLS handshake with " + address + ":" + _port + ", timeout: " + timedOut, ex);
                Close();
                if (client.Problem != null) throw new PartDbException(client.Problem);
                throw new PartDbException(timedOut ? "No answer from the server (timeout)." : "No secure connection: " + ex.Message);
            }
            HandshakeMs = unchecked(Environment.TickCount - start);
            _tls = tls;
            Log.Write("  TLS connected to " + address + ", cipher 0x" + client.Cipher.ToString("x4") + ", " + HandshakeMs + " ms");
        }

        private IPAddress Resolve()
        {
            if (_host.Trim('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.').Length == 0)
                throw new PartDbException("With https use the server's name, not its IP address. The certificate is issued for the name.");
            try
            {
                foreach (IPAddress a in Dns.GetHostEntry(_host).AddressList)
                    if (a.AddressFamily == AddressFamily.InterNetwork) return a;
            }
            catch (SocketException ex) { Log.Error("name lookup of " + _host, ex); }
            throw new PartDbException("Server name not found. Check Wi-Fi and the address.");
        }

        private string CheckCertificate(Certificate sent)
        {
            if (sent == null || sent.IsEmpty) return "The server sent no certificate.";
            ArrayList chain = new ArrayList();
            for (int i = 0; i < sent.Length; i++) chain.Add(new X509Certificate(sent.GetCertificateAt(i).GetEncoded()));
            X509Certificate leaf = (X509Certificate)chain[0];
            byte[] encoded = leaf.GetEncoded();

            // Checking a chain is slow on the device, so do it once per certificate
            if (_trustedLeaf != null && Org.BouncyCastle.Utilities.Arrays.AreEqual(_trustedLeaf, encoded))
                return CertificateCheck.DateProblem(leaf, DateTime.UtcNow);
            string problem = CertificateCheck.Problem(chain, _host, DateTime.UtcNow, _roots);
            if (problem == null) _trustedLeaf = encoded;
            else
            {
                Log.Write("Certificate refused: " + problem + " It covers: " + CertificateCheck.Names(leaf));
                foreach (X509Certificate c in chain)
                    Log.Write("  sent: " + c.SubjectDN + " | issued by " + c.IssuerDN + " | " + c.NotBefore + " to " + c.NotAfter);
            }
            return problem;
        }

        private sealed class Client : DefaultTlsClient, TlsAuthentication
        {
            private readonly HttpsConnection _owner;
            public string Problem;
            public int Cipher;

            public Client(HttpsConnection owner)
                : base(new BcTlsCrypto(new SecureRandom()))
            {
                _owner = owner;
            }

            protected override ProtocolVersion[] GetSupportedVersions()
            {
                return ProtocolVersion.TLSv12.Only();
            }

            protected override int[] GetSupportedCipherSuites()
            {
                return new int[] {
                    CipherSuite.TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256,
                    CipherSuite.TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256,
                    CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
                    CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                    CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
                    CipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384
                };
            }

            protected override IList GetSniServerNames()
            {
                ArrayList l = new ArrayList();
                l.Add(new ServerName(NameType.host_name, Encoding.ASCII.GetBytes(_owner._host)));
                return l;
            }

            public override void NotifySelectedCipherSuite(int selectedCipherSuite)
            {
                base.NotifySelectedCipherSuite(selectedCipherSuite);
                Cipher = selectedCipherSuite;
            }

            public override TlsAuthentication GetAuthentication() { return this; }

            public TlsCredentials GetClientCredentials(CertificateRequest request) { return null; }

            public void NotifyServerCertificate(TlsServerCertificate cert)
            {
                // Refuse on any surprise: an exception here must never mean "trusted"
                Problem = "The server's certificate could not be checked.";
                Problem = _owner.CheckCertificate(cert == null ? null : cert.Certificate);
                if (Problem != null) throw new TlsFatalAlert(AlertDescription.bad_certificate);
            }
        }

        // ---------------------------------------------------------------- reading

        private HttpReply ReadReply(out bool keep)
        {
            HttpReply reply = new HttpReply();
            int length;
            bool chunked;
            do
            {
                // "HTTP/1.1 200 OK"; a 1xx reply is only an announcement
                string[] status = ReadLine().Split(' ');
                if (status.Length < 2 || !status[0].StartsWith("HTTP/1.")) throw new IOException("not an HTTP reply");
                reply.Status = int.Parse(status[1], NumberStyles.None, CultureInfo.InvariantCulture);
                keep = status[0] == "HTTP/1.1";
                length = -1;
                chunked = false;
                string line;
                while ((line = ReadLine()).Length > 0)
                {
                    int colon = line.IndexOf(':');
                    if (colon < 0) continue;
                    string value = line.Substring(colon + 1).Trim();
                    switch (line.Substring(0, colon).ToLower(CultureInfo.InvariantCulture))
                    {
                        case "content-length": length = int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture); break;
                        case "transfer-encoding": chunked = value.ToLower(CultureInfo.InvariantCulture) == "chunked"; break;
                        case "connection": if (value.ToLower(CultureInfo.InvariantCulture) == "close") keep = false; break;
                        case "location": reply.Location = value; break;
                        case "date": reply.Date = value; break;
                    }
                }
            } while (reply.Status < 200);

            MemoryStream body = new MemoryStream();
            if (reply.Status == 204 || reply.Status == 304) { }
            else if (chunked)
            {
                while (true)
                {
                    string size = ReadLine();
                    int semicolon = size.IndexOf(';');
                    if (semicolon >= 0) size = size.Substring(0, semicolon);
                    int n = int.Parse(size.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                    if (n == 0) break;
                    ReadBody(body, n);
                    if (ReadLine().Length > 0) throw new IOException("bad chunk");
                }
                while (ReadLine().Length > 0) { } // trailers
            }
            else if (length >= 0) ReadBody(body, length);
            else
            {
                keep = false;
                ReadBody(body, -1);
            }
            reply.Text = Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
            return reply;
        }

        private string ReadLine()
        {
            StringBuilder b = new StringBuilder();
            while (true)
            {
                int c = _tls.Stream.ReadByte();
                if (c < 0) throw new IOException("reply cut off");
                if (c == '\n') return b.ToString().TrimEnd('\r');
                if (b.Length >= 16384) throw new IOException("header too long");
                b.Append((char)c);
            }
        }

        /// <param name="count">bytes to read, or -1 for all until the end</param>
        private void ReadBody(MemoryStream body, int count)
        {
            if (count < -1 || count > MaxReply - body.Length) throw new IOException("reply too large");
            byte[] buf = new byte[8192];
            while (count != 0)
            {
                // At the end BouncyCastle returns -1, not 0
                int n = _tls.Stream.Read(buf, 0, count < 0 ? buf.Length : Math.Min(count, buf.Length));
                if (n <= 0)
                {
                    if (count > 0) throw new IOException("reply cut off");
                    return;
                }
                body.Write(buf, 0, n);
                if (count > 0) count -= n;
                if (body.Length > MaxReply) throw new IOException("reply too large");
            }
        }

        /// <summary>
        /// Socket stream with a timeout. The Compact Framework cannot set one on a
        /// socket, so a timer closes the socket if a read or write takes too long.
        /// </summary>
        private sealed class GuardedStream : Stream
        {
            private readonly NetworkStream _inner;
            private readonly Timer _timer;
            private readonly int _timeout;
            public volatile bool TimedOut;

            public GuardedStream(Socket socket, int timeoutMs)
            {
                _timeout = timeoutMs;
                _inner = new NetworkStream(socket, true);
                _timer = new Timer(delegate { TimedOut = true; _inner.Close(); socket.Close(); }, null, Timeout.Infinite, Timeout.Infinite);
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                _timer.Change(_timeout, Timeout.Infinite);
                try { return _inner.Read(buffer, offset, count); }
                finally { Disarm(); }
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _timer.Change(_timeout, Timeout.Infinite);
                try { _inner.Write(buffer, offset, count); }
                finally { Disarm(); }
            }

            private void Disarm()
            {
                try { _timer.Change(Timeout.Infinite, Timeout.Infinite); }
                catch (ObjectDisposedException) { }
            }

            public override void Close()
            {
                _timer.Dispose();
                _inner.Close();
                base.Close();
            }

            public override void Flush() { }
            public override bool CanRead { get { return true; } }
            public override bool CanWrite { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position
            {
                get { throw new NotSupportedException(); }
                set { throw new NotSupportedException(); }
            }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }
    }
}
