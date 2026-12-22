using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PartDbScanner
{
    public enum BarcodeKind { Text, Lot, Part, Location }

    /// <summary>
    /// Classifies a scan the way Part-DB's own BarcodeScanHelper does, and
    /// pulls the part number and quantity out of distributor labels.
    /// </summary>
    public sealed class Barcode
    {
        public BarcodeKind Kind = BarcodeKind.Text;
        public int Id;
        public string Raw = "";

        // Set for distributor labels only
        public bool IsVendor;
        public string CustomerPart = "";
        public string Mpn = "";
        public decimal? Quantity;

        private const char GS = '\u001D';
        private const char RS = '\u001E';
        private const char EOT = '\u0004';

        /// <summary>
        /// A text box drops control characters, but DataMatrix labels need them
        /// as separators. The UI stores these visible stand-ins instead.
        /// Returns '\0' when c is not such a character.
        /// </summary>
        public static char StandIn(char c)
        {
            if (c == GS) return '\u241D';
            if (c == RS) return '\u241E';
            if (c == EOT) return '\u2404';
            return '\0';
        }

        public static Barcode Parse(string input)
        {
            string s = input.Replace('\u241D', GS).Replace('\u241E', RS).Replace('\u2404', EOT).Trim(' ', '\t', '\r', '\n');
            // ScanWedge cannot type control characters. Its key table (see README) sends
            // these instead. Only the exact label header makes them separators.
            if (Regex.IsMatch(s, @"^>?\[\)>~?06\|"))
                s = s.Replace('|', GS).Replace('~', RS).Replace('^', EOT);
            Barcode b = new Barcode();
            b.Raw = s;

            // Part-DB label QR code: https://host/scan/lot/12
            Match m = Regex.Match(s, @"^https?://.*/scan/(lot|part|location)/([0-9]+)/?$", RegexOptions.IgnoreCase);
            if (m.Success && b.SetId(KindFromWord(m.Groups[1].Value), m.Groups[2].Value)) return b;

            // Part-DB 1D label: L0012, P0012, S0012, and the old L-000012 form
            m = Regex.Match(s, @"^([LPS])(?:([0-9]{4,})|-([0-9]{6,}))$");
            if (m.Success)
            {
                string digits = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                if (b.SetId(KindFromLetter(m.Groups[1].Value[0]), digits)) return b;
            }

            // Labels from old Part-DB versions
            m = Regex.Match(s, @"^\$L([0-9]{5,})$");
            if (m.Success && b.SetId(BarcodeKind.Location, m.Groups[1].Value)) return b;
            m = Regex.Match(s, @"^([0-9]{7})[0-9]?$");
            if (m.Success && b.SetId(BarcodeKind.Part, m.Groups[1].Value)) return b;

            if (!b.ParseFormat06(s)) b.ParseLcsc(s);
            return b;
        }

        private bool SetId(BarcodeKind kind, string digits)
        {
            try { Id = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture); }
            catch (OverflowException) { return false; }
            Kind = kind;
            return true;
        }

        private static BarcodeKind KindFromWord(string w)
        {
            return KindFromLetter(w.ToLower(CultureInfo.InvariantCulture) == "location" ? 'S' : char.ToUpper(w[0], CultureInfo.InvariantCulture));
        }

        private static BarcodeKind KindFromLetter(char c)
        {
            if (c == 'L') return BarcodeKind.Lot;
            if (c == 'P') return BarcodeKind.Part;
            return BarcodeKind.Location;
        }

        /// <summary>EIGP 114 / ISO 15434 format 06: DigiKey, Mouser, element14...</summary>
        private bool ParseFormat06(string s)
        {
            if (s.StartsWith(">[)>")) s = s.Substring(1);
            if (!s.StartsWith("[)>")) return false;
            foreach (string field in s.Split(GS, RS, EOT))
            {
                Match m = Regex.Match(field, "^0*([1-9]?[0-9]*[A-Z])(.*)$");
                if (!m.Success) continue;
                string value = m.Groups[2].Value.Trim();
                switch (m.Groups[1].Value)
                {
                    case "P": CustomerPart = value; break;
                    case "1P": Mpn = value; break;
                    case "Q": Quantity = ToQuantity(value); break;
                }
            }
            IsVendor = true;
            return true;
        }

        /// <summary>LCSC QR code: {pbn:...,on:...,pc:C123,pm:MPN,qty:10,...}</summary>
        private void ParseLcsc(string s)
        {
            if (!s.StartsWith("{") || !s.EndsWith("}")) return;
            foreach (string field in s.Substring(1, s.Length - 2).Split(','))
            {
                int colon = field.IndexOf(':');
                if (colon < 0) continue;
                string value = field.Substring(colon + 1).Trim();
                switch (field.Substring(0, colon).Trim())
                {
                    case "pm": Mpn = value; IsVendor = true; break;
                    case "qty": Quantity = ToQuantity(value); break;
                }
            }
        }

        private static decimal? ToQuantity(string s)
        {
            decimal d;
            return TryAmount(s, out d) ? (decimal?)d : null;
        }

        /// <summary>
        /// Plain digits with an optional decimal point. Anything else is refused,
        /// including commas: "1,000" must never be guessed at.
        /// </summary>
        public static bool TryAmount(string s, out decimal value)
        {
            value = 0m;
            s = s.Trim();
            if (s.Length > 10 || !Regex.IsMatch(s, @"^[0-9]+(\.[0-9]+)?$")) return false;
            value = decimal.Parse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            return true;
        }

        public static string Format(decimal d)
        {
            return d.ToString("0.######", CultureInfo.InvariantCulture);
        }
    }
}
