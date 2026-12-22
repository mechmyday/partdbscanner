using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace PartDbScanner
{
    /// <summary>An error whose message can be shown to the user as it is.</summary>
    public class PartDbException : Exception
    {
        public readonly int Status;
        /// <summary>True if a write may have reached the server although no answer came back.</summary>
        public readonly bool OutcomeUnknown;
        public object Reply; // the server's answer, if it was JSON

        public PartDbException(string message, int status, bool outcomeUnknown)
            : base(message)
        {
            Status = status;
            OutcomeUnknown = outcomeUnknown;
        }

        public PartDbException(string message) : this(message, 0, false) { }
    }

    /// <summary>A supplier label was read, but Part-DB does not have its part.</summary>
    public sealed class PartNotFoundException : PartDbException
    {
        public readonly Barcode Label;

        public PartNotFoundException(string message, Barcode label) : base(message) { Label = label; }
    }

    /// <summary>
    /// Part-DB looked at a new part and said what is wrong with it. Nothing was saved, so it can be changed and sent again.
    /// </summary>
    public sealed class PartRefusedException : PartDbException
    {
        public readonly NewPart Part;
        public readonly string Category; // what is wrong with the category, or ""
        public readonly string Location;

        public PartRefusedException(NewPart part, string category, string location, string other, int status)
            : base(Text(category.Length > 0, location.Length > 0, other), status, false)
        {
            Part = part;
            Category = category;
            Location = location;
        }

        private static string Text(bool category, bool location, string other)
        {
            string choose = category && location ? "category and location" : category ? "category" : "location";
            return "Not created." + (category || location ? " Choose another " + choose + ", then tap Create." : "")
                + (other.Length > 0 ? " Part-DB says: " + other : "");
        }
    }

    /// <summary>A category or storage location to choose from.</summary>
    public sealed class Choice
    {
        public int Id;
        public string Iri = ""; // as the server gave it, because it includes a subfolder
        public string Name = "";

        public override string ToString() { return Name; }
    }

    /// <summary>What to create: a part and its first lot.</summary>
    public sealed class NewPart
    {
        public Barcode Label;
        public Choice Category;
        public Choice Location; // null for none
        public decimal Amount;

        public static string NameFor(Barcode label) { return label.Mpn.Length > 0 ? label.Mpn : label.CustomerPart; }
    }

    /// <summary>One line on screen: a lot, or a part that has no lot (LotId 0).</summary>
    public sealed class StockRow
    {
        public int PartId;
        public string PartName = "";
        public int LotId;
        public int LocationId;
        public string Location = "";
        public decimal Amount;
        public bool AmountUnknown;
    }

    public sealed class LookupResult
    {
        public string Title = "";
        public List<StockRow> Rows = new List<StockRow>();
        public decimal? Quantity;
    }

    public enum StockAction { Count, Add, Take }

    public sealed class PartDbClient
    {
        private const int PageSize = 100;
        private readonly string _api;
        private readonly string _token;
        private HttpsConnection _https; // null for plain http
        private HttpsConnection _ahead; // connected by Prepare(), not taken yet
        private bool _asked; // _https was used
        private readonly object _sync = new object(); // guards the two above
        private DateTime _serverTime;
        private readonly Dictionary<string, KeptList> _lists = new Dictionary<string, KeptList>();
        private bool _filesOutdated;
        /// <summary>Locations that Part-DB refused for a new part in this run, by ID, with the reason.</summary>
        public readonly Dictionary<int, string> RefusedLocations = new Dictionary<int, string>();

        public int TimeoutMs = 20000;
        /// <summary>How long the category and location lists are used before they are loaded again.</summary>
        public TimeSpan KeepLists = new TimeSpan(24, 0, 0);

        /// <param name="rootsFile">PEM file of trusted root certificates, used for https</param>
        public PartDbClient(string baseUrl, string token, string rootsFile)
        {
            string u = baseUrl.Trim().TrimEnd('/');
            if (u.EndsWith("/api")) u = u.Substring(0, u.Length - 4);
            if (!u.StartsWith("http://") && !u.StartsWith("https://"))
                throw new PartDbException("The server address must start with http:// or https://");
            _api = u + "/api/";
            _token = token.Trim();
            Log.Token = _token;
            Uri uri;
            try { uri = new Uri(_api); }
            catch (UriFormatException) { throw new PartDbException("The server address is not valid."); }
            if (uri.Scheme == "https") _https = new HttpsConnection(uri.Host, uri.Port, rootsFile);
        }

        /// <summary>
        /// Connects in the background, as the first secure connection of a run is the slowest.
        /// It has a connection of its own until that is ready, so a scan never waits for it.
        /// </summary>
        public Thread Prepare()
        {
            if (_https == null) return null;
            HttpsConnection c = new HttpsConnection(_https);
            c.TimeoutMs = TimeoutMs;
            Thread t = new Thread(delegate()
            {
                try { c.Connect(); }
                catch (Exception ex)
                {
                    Log.Write("Not connected ahead of time: " + ex.Message); // the first scan shows the reason
                    return;
                }
                bool late;
                lock (_sync)
                {
                    late = _asked;
                    if (!late) _ahead = c;
                }
                if (late) c.Close();
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
            return t;
        }

        // ---------------------------------------------------------------- lookup

        public string TestConnection()
        {
            object o = Send("GET", "parts?itemsPerPage=1", null);
            return "Connected. " + Barcode.Format(Total(o)) + " parts in Part-DB."
                + (_https != null ? "\nSecure, set up in " + _https.HandshakeMs + " ms" : "\nNot encrypted");
        }

        public LookupResult Lookup(string scan)
        {
            Barcode b = Barcode.Parse(scan);
            Log.Write("Scan " + Log.Short(b.Raw) + " -> " + b.Kind + (b.Kind == BarcodeKind.Text ? "" : " " + b.Id)
                + (b.IsVendor ? ", supplier label, part number " + b.Mpn : ""));
            switch (b.Kind)
            {
                case BarcodeKind.Lot: return LookupLot(b.Id);
                case BarcodeKind.Part: return LookupPart(b.Id);
                case BarcodeKind.Location: return LookupLocation(b.Id);
                default: return LookupText(b);
            }
        }

        private LookupResult LookupLot(int id)
        {
            LookupResult r = new LookupResult();
            StockRow row = GetLot(id);
            r.Title = row.PartName;
            r.Rows.Add(row);
            return r;
        }

        private StockRow GetLot(int id)
        {
            object lot = Send("GET", "part_lots/" + id, null);
            object part = Json.Get(lot, "part");
            int partId = IdOf(part);
            string name = Json.Str(part, "name");
            // Part-DB may send only a link to the part
            if (name.Length == 0 && partId > 0) name = Json.Str(Send("GET", "parts/" + partId, null), "name");
            return ToRow(partId, name, lot);
        }

        private LookupResult LookupPart(int id)
        {
            LookupResult r = new LookupResult();
            object part = Send("GET", "parts/" + id, null);
            r.Title = Json.Str(part, "name");
            AddRows(r, part, 0);
            return r;
        }

        private LookupResult LookupLocation(int id)
        {
            LookupResult r = new LookupResult();
            object loc = Send("GET", "storage_locations/" + id, null);
            KeptList known = Kept("storage_locations");
            if (known != null && !known.Has(id)) ForgetLists(); // it is new
            object list = Send("GET", "parts?storage_location=" + id + "&itemsPerPage=" + PageSize, null);
            foreach (object part in Members(list)) AddRows(r, part, id);
            r.Title = LocationName(loc) + ": " + r.Rows.Count + " lots" + Truncated(list);
            return r;
        }

        private LookupResult LookupText(Barcode b)
        {
            LookupResult r = new LookupResult();
            r.Quantity = b.Quantity;
            if (b.Raw.Length == 0) throw new PartDbException("Nothing to look up.");

            // Every exact match is checked again here, because the server treats
            // % and _ as wildcards and ignores filters that it does not know.
            foreach (object lot in Members(Send("GET", "part_lots?user_barcode=" + Esc(b.Raw), null)))
            {
                if (Same(Json.Str(lot, "user_barcode"), b.Raw)) r.Rows.Add(GetLot(IdOf(lot)));
            }
            if (r.Rows.Count > 0) return Titled(r, "Lot barcode");

            string ipn = b.IsVendor ? b.CustomerPart : b.Raw;
            string mpn = b.IsVendor ? b.Mpn : b.Raw;
            if (FindExact(r, "ipn", ipn)) return Titled(r, ipn);
            if (FindExact(r, "manufacturer_product_number", mpn)) return Titled(r, mpn);

            string text = mpn.Length > 0 ? mpn : ipn;
            if (text.Length > 0)
            {
                object list = Send("GET", "parts?name=" + Esc("%" + text + "%") + "&itemsPerPage=" + PageSize, null);
                foreach (object part in Members(list))
                {
                    if (Json.Str(part, "name").ToLower().IndexOf(text.ToLower()) >= 0) AddRows(r, part, 0);
                }
                if (r.Rows.Count > 0) return Titled(r, "Name contains " + text + Truncated(list));
            }
            if (b.IsVendor && text.Length > 0) throw new PartNotFoundException("Not found in Part-DB: " + text, b);
            throw new PartDbException("Not found in Part-DB: " + (text.Length > 0 ? text : "unreadable label"));
        }

        private bool FindExact(LookupResult r, string field, string value)
        {
            if (value.Length == 0) return false;
            foreach (object part in Members(Send("GET", "parts?" + field + "=" + Esc(value) + "&itemsPerPage=" + PageSize, null)))
            {
                if (Same(Json.Str(part, field), value)) AddRows(r, part, 0);
            }
            return r.Rows.Count > 0;
        }

        private static LookupResult Titled(LookupResult r, string fallback)
        {
            int part = r.Rows[0].PartId;
            bool single = true;
            foreach (StockRow row in r.Rows) if (row.PartId != part) single = false;
            r.Title = single ? r.Rows[0].PartName : fallback;
            return r;
        }

        private static bool Same(string a, string b)
        {
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static string Truncated(object list)
        {
            int shown = Members(list).Count;
            decimal total = Total(list);
            return total > shown ? " (first " + shown + " of " + Barcode.Format(total) + " parts)" : "";
        }

        /// <param name="onlyLocation">0, or the only storage location whose lots are wanted</param>
        private static void AddRows(LookupResult r, object part, int onlyLocation)
        {
            int id = IdOf(part);
            string name = Json.Str(part, "name");
            List<object> lots = Json.List(part, "partLots");
            foreach (object lot in lots)
            {
                StockRow row = ToRow(id, name, lot);
                if (onlyLocation == 0 || row.LocationId == onlyLocation) r.Rows.Add(row);
            }
            if (lots.Count == 0 && onlyLocation == 0)
            {
                StockRow none = new StockRow();
                none.PartId = id;
                none.PartName = name;
                none.Location = "(no lot)";
                r.Rows.Add(none);
            }
        }

        private static StockRow ToRow(int partId, string partName, object lot)
        {
            StockRow row = new StockRow();
            row.PartId = partId;
            row.PartName = partName;
            row.LotId = IdOf(lot);
            row.Amount = Json.Num(lot, "amount");
            row.AmountUnknown = Json.Bool(lot, "instock_unknown");
            object loc = Json.Get(lot, "storage_location");
            row.LocationId = IdOf(loc);
            row.Location = loc == null ? "(no location)" : LocationName(loc);
            string d = Json.Str(lot, "description");
            if (d.Length > 0) row.Location += " / " + d;
            return row;
        }

        private static string LocationName(object loc)
        {
            string s = Json.Str(loc, "full_path");
            if (s.Length == 0) s = Json.Str(loc, "name");
            return s.Length > 0 ? s : "Location " + IdOf(loc);
        }

        // ---------------------------------------------------------------- stock

        /// <summary>
        /// Changes the amount of a lot. Part-DB's REST API can only set an amount,
        /// so add and take read the current one first instead of trusting the screen.
        /// </summary>
        public StockRow ChangeStock(int lotId, StockAction action, decimal qty)
        {
            StockRow now = GetLot(lotId);
            decimal target;
            string note;
            if (action == StockAction.Count)
            {
                target = qty;
                note = "Dolphin count: " + (now.AmountUnknown ? "unknown" : Barcode.Format(now.Amount)) + " -> " + Barcode.Format(qty);
            }
            else
            {
                if (qty <= 0) throw new PartDbException("Enter an amount above zero.");
                if (now.AmountUnknown) throw new PartDbException("This lot's amount is unknown. Use Count first.");
                if (action == StockAction.Take && qty > now.Amount)
                    throw new PartDbException("Only " + Barcode.Format(now.Amount) + " in this lot.");
                target = action == StockAction.Add ? now.Amount + qty : now.Amount - qty;
                note = "Dolphin " + (action == StockAction.Add ? "add " : "take ") + Barcode.Format(qty);
            }

            string body = "{\"amount\":" + Barcode.Format(target);
            if (action == StockAction.Count)
            {
                // Use the server's clock: a handheld's is often wrong after a flat battery
                body += ",\"instock_unknown\":false";
                if (_serverTime != DateTime.MinValue)
                    body += ",\"last_stocktake_at\":" + Json.Quote(_serverTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "+00:00");
            }
            body += "}";

            object saved = Send("PATCH", "part_lots/" + lotId + "?_comment=" + Esc(note), body);
            now.Amount = Json.Num(saved, "amount");
            now.AmountUnknown = Json.Bool(saved, "instock_unknown");
            if (now.Amount != target)
                throw new PartDbException("Part-DB saved " + Barcode.Format(now.Amount) + " instead of " + Barcode.Format(target) + ". Scan again to check.");
            return now;
        }

        // ---------------------------------------------------------------- new parts

        public List<Choice> Categories() { return Choices("categories"); }

        public List<Choice> Locations() { return Choices("storage_locations"); }

        /// <summary>Makes the next use of the category and location lists load them from the server.</summary>
        public void ForgetLists()
        {
            Log.Write("Lists forgotten");
            _lists.Clear();
            RefusedLocations.Clear();
            _filesOutdated = true; // even if they cannot be deleted
            KeptList.Delete("categories");
            KeptList.Delete("storage_locations");
        }

        public string RefreshLists()
        {
            ForgetLists();
            return "Loaded " + Categories().Count + " categories and " + Locations().Count + " locations.";
        }

        /// <summary>The list in memory or in its file, or null if there is none or it is too old.</summary>
        private KeptList Kept(string kind)
        {
            KeptList k;
            if (!_lists.TryGetValue(kind, out k))
            {
                k = _filesOutdated ? null : KeptList.Read(_api, kind);
                if (k == null) return null;
                _lists[kind] = k;
            }
            // Loaded in the future: the clock was changed, so the age is unknown
            TimeSpan age = DateTime.UtcNow - k.Loaded;
            return age >= TimeSpan.Zero && age < KeepLists ? k : null;
        }

        private List<Choice> Choices(string kind)
        {
            KeptList k = Kept(kind);
            if (k != null) Log.Write(kind + ": " + k.Choices.Count + " kept since " + k.Loaded.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC");
            else
            {
                k = new KeptList();
                k.Loaded = DateTime.UtcNow;
                bool complete;
                k.Choices = LoadChoices(kind, out complete);
                if (complete)
                {
                    _lists[kind] = k;
                    k.Write(_api, kind);
                }
            }
            return new List<Choice>(k.Choices); // the caller may change its copy
        }

        /// <param name="complete">false if the list is empty or some are missing, so not worth keeping</param>
        private List<Choice> LoadChoices(string kind, out bool complete)
        {
            complete = false;
            List<Choice> all = new List<Choice>();
            for (int page = 1; page <= 100; page++)
            {
                object list = Send("GET", kind + "?itemsPerPage=" + PageSize + "&page=" + page, null);
                List<object> members = Members(list);
                foreach (object o in members)
                {
                    Choice c = new Choice();
                    c.Id = IdOf(o);
                    c.Iri = Json.Str(o, "@id");
                    c.Name = LocationName(o);
                    if (c.Iri.Length > 0) all.Add(c);
                }
                // The server may allow fewer per page than asked for
                complete = all.Count > 0 && all.Count >= Total(list);
                if (members.Count == 0 || complete) break;
            }
            all.Sort(delegate(Choice a, Choice b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return all;
        }

        /// <summary>
        /// Creates a part with its first lot in one request, so that neither can be saved without the other.
        /// </summary>
        public LookupResult CreatePart(NewPart p)
        {
            string name = NewPart.NameFor(p.Label);
            if (name.Length == 0) throw new PartDbException("The label has no part number.");
            if (p.Category == null) throw new PartDbException("Choose a category.");

            // It may exist by now, for example if the answer to a first try was lost
            LookupResult there = new LookupResult();
            if (FindExact(there, "manufacturer_product_number", p.Label.Mpn) || FindExact(there, "name", name))
                throw new PartDbException("Not created: " + name + " is in Part-DB now. Scan the label again.");

            string body = "{\"name\":" + Json.Quote(name) + ",\"category\":" + Json.Quote(p.Category.Iri)
                + ",\"manufacturer_product_number\":" + Json.Quote(p.Label.Mpn);
            if (p.Label.CustomerPart.Length > 0 && p.Label.CustomerPart != name)
                body += ",\"comment\":" + Json.Quote("Supplier label: " + p.Label.CustomerPart);
            body += ",\"partLots\":[{\"amount\":" + Barcode.Format(p.Amount)
                + (p.Location == null ? "" : ",\"storage_location\":" + Json.Quote(p.Location.Iri)) + "}]}";

            object part;
            try { part = Send("POST", "parts?_comment=" + Esc("Dolphin create part"), body); }
            catch (PartDbException ex)
            {
                // Perhaps the category or location was deleted since the lists were loaded.
                // With 422 they exist, but may not be used.
                if (ex.Status == 400 || ex.Status == 404) ForgetLists();
                PartRefusedException refused = Explain(p, ex);
                if (refused == null) throw;
                throw refused;
            }
            if (p.Location != null) RefusedLocations.Remove(p.Location.Id);
            LookupResult r = new LookupResult();
            r.Title = Json.Str(part, "name");
            AddRows(r, part, 0);
            if (r.Rows.Count != 1 || r.Rows[0].LotId == 0 || r.Rows[0].Amount != p.Amount)
                throw new PartDbException("Part created, but check its amount: Part-DB did not confirm " + Barcode.Format(p.Amount) + ". Scan the label again.");
            return r;
        }

        /// <summary>What Part-DB has against a new part, or null if its answer does not say.</summary>
        private PartRefusedException Explain(NewPart p, PartDbException ex)
        {
            if (ex.Status != 400 && ex.Status != 422) return null;
            string category = "", location = "", other = "";
            List<object> violations = Json.List(ex.Reply, "violations");
            foreach (object v in violations)
            {
                string path = Json.Str(v, "propertyPath"), message = Json.Str(v, "message");
                if (path == "category") category = Reason(message, "category");
                else if (path == "partLots[0].storage_location")
                {
                    location = Reason(message, "location");
                    if (p.Location != null) RefusedLocations[p.Location.Id] = location;
                }
                else other += (other.Length > 0 ? "\n" : "") + path + ": " + message;
            }
            if (violations.Count == 0)
            {
                // Item not found for "/api/storage_locations/7".
                string detail = Detail(ex.Reply);
                if (detail.IndexOf("\"" + p.Category.Iri + "\"") >= 0) category = "This category is no longer in Part-DB.";
                else if (p.Location != null && detail.IndexOf("\"" + p.Location.Iri + "\"") >= 0) location = "This location is no longer in Part-DB.";
                else other = detail;
            }
            return category.Length + location.Length + other.Length == 0 ? null : new PartRefusedException(p, category, location, other, ex.Status);
        }

        /// <summary>Part-DB's own words, unless it sent only the name of the message, such as validator.isSelectable.</summary>
        private static string Reason(string message, string what)
        {
            switch (message)
            {
                case "validator.isSelectable": return "Part-DB allows no parts in this " + what + ".";
                case "validator.part_lot.location_full": return "This location is full.";
                case "validator.part_lot.only_existing": return "This location only takes parts it already has.";
                case "validator.part_lot.single_part": return "This location is for a single part and has one.";
                default: return message.Length > 0 ? message : "Part-DB refused this " + what + ".";
            }
        }

        // ---------------------------------------------------------------- JSON helpers

        private static List<object> Members(object list)
        {
            List<object> l = Json.Get(list, "hydra:member") as List<object>;
            if (l == null) l = Json.Get(list, "member") as List<object>;
            if (l == null) throw new PartDbException("Unexpected answer from the server. Is this a Part-DB address?");
            return l;
        }

        private static decimal Total(object list)
        {
            object v = Json.Get(list, "hydra:totalItems");
            if (v == null) v = Json.Get(list, "totalItems");
            return v is decimal ? (decimal)v : Members(list).Count;
        }

        /// <summary>The ID of an embedded object or of a link such as /api/parts/12.</summary>
        private static int IdOf(object o)
        {
            object id = Json.Get(o, "id");
            if (id is decimal) return (int)(decimal)id;
            string iri = o as string;
            if (iri == null) iri = Json.Str(o, "@id");
            try { return int.Parse(iri.Substring(iri.LastIndexOf('/') + 1), NumberStyles.None, CultureInfo.InvariantCulture); }
            catch (FormatException) { return 0; }
        }

        private static string Esc(string s)
        {
            return Uri.EscapeDataString(s);
        }

        // ---------------------------------------------------------------- HTTP

        private object Send(string method, string path, string body)
        {
            bool write = method != "GET";
            byte[] data = body == null ? null : Encoding.UTF8.GetBytes(body);
            Log.Write(method + " " + _api + path + (body == null ? "" : " " + body));
            int start = Environment.TickCount;
            HttpReply r = _https != null ? FetchSecure(method, _api + path, data) : FetchPlain(method, _api + path, data);
            Log.Write("  " + r.Status + ", " + r.Text.Length + " characters, " + unchecked(Environment.TickCount - start) + " ms"
                + (r.Status >= 300 ? ": " + Log.Short(r.Text) : ""));
            if (r.Status >= 400) throw Refused(r, write);
            if (r.Status >= 300)
                throw new PartDbException("The server redirects to " + r.Location + ". Put the final address in Settings.", r.Status, false);
            ReadServerTime(r.Date);
            try { return Json.Parse(r.Text); }
            catch (FormatException)
            {
                Log.Write("  not JSON: " + Log.Short(r.Text));
                throw new PartDbException("Unexpected answer from the server. Is this a Part-DB address?", 0, write);
            }
        }

        private HttpReply FetchSecure(string method, string url, byte[] data)
        {
            lock (_sync)
            {
                _asked = true;
                if (_ahead != null)
                {
                    _https = _ahead;
                    _ahead = null;
                }
            }
            _https.TimeoutMs = TimeoutMs;
            string headers = "Accept: application/ld+json\r\nUser-Agent: PartDbScanner\r\nAuthorization: Bearer " + _token + "\r\n";
            if (data != null) headers += "Content-Type: " + BodyType(method) + "\r\n";
            return _https.Send(method, url.Substring(url.IndexOf('/', "https://".Length)), headers, data);
        }

        private static string BodyType(string method)
        {
            return method == "PATCH" ? "application/merge-patch+json" : "application/ld+json";
        }

        private HttpReply FetchPlain(string method, string url, byte[] data)
        {
            bool write = method != "GET";
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Accept = "application/ld+json";
                req.UserAgent = "PartDbScanner";
                req.Headers.Add("Authorization", "Bearer " + _token);
                req.Timeout = TimeoutMs;
                req.ReadWriteTimeout = TimeoutMs;
                // A pooled connection is usually dead after the device has slept
                req.KeepAlive = false;
                // Following a redirect would turn a PATCH into a GET
                req.AllowAutoRedirect = false;
                if (data != null)
                {
                    req.ContentType = BodyType(method);
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                }
                try { return ToReply((HttpWebResponse)req.GetResponse()); }
                catch (WebException ex)
                {
                    HttpWebResponse error = ex.Response as HttpWebResponse;
                    if (error == null) throw;
                    return ToReply(error);
                }
            }
            catch (WebException ex)
            {
                Log.Error("http", ex);
                switch (ex.Status)
                {
                    case WebExceptionStatus.NameResolutionFailure:
                        throw new PartDbException("Server name not found. Check Wi-Fi and the address.");
                    case WebExceptionStatus.ConnectFailure:
                        throw new PartDbException("Cannot reach the server. Check Wi-Fi and the address.");
                    default:
                        throw new PartDbException("No answer from the server (" + ex.Status + ").", 0, write);
                }
            }
            catch (IOException ex)
            {
                Log.Error("http", ex);
                throw new PartDbException("The connection broke off.", 0, write);
            }
        }

        private static HttpReply ToReply(HttpWebResponse resp)
        {
            using (resp)
            {
                HttpReply r = new HttpReply();
                r.Status = (int)resp.StatusCode;
                r.Location = resp.Headers["Location"];
                r.Date = resp.Headers["Date"];
                using (StreamReader s = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) r.Text = s.ReadToEnd();
                return r;
            }
        }

        private void ReadServerTime(string date)
        {
            _serverTime = DateTime.MinValue;
            if (date == null) return;
            try { _serverTime = DateTime.ParseExact(date, "r", CultureInfo.InvariantCulture); }
            catch (FormatException) { }
        }

        private static PartDbException Refused(HttpReply r, bool write)
        {
            object reply = null;
            try { reply = Json.Parse(r.Text); }
            catch (FormatException) { }
            string detail = Detail(reply);

            switch (r.Status)
            {
                case 401: return new PartDbException("Part-DB rejected the API token.", 401, false);
                case 403: return new PartDbException("This token or user may not do that (403).", 403, false);
                case 404: return new PartDbException("Not found in Part-DB.", 404, false);
                default:
                    PartDbException ex = new PartDbException("Server error " + r.Status + (detail.Length > 0 ? ": " + detail : ""), r.Status, write && r.Status >= 500);
                    ex.Reply = reply;
                    return ex;
            }
        }

        private static string Detail(object reply)
        {
            string s = Json.Str(reply, "detail");
            return s.Length > 0 ? s : Json.Str(reply, "hydra:description");
        }
    }
}
