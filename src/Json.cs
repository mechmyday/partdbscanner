using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PartDbScanner
{
    /// <summary>
    /// Small JSON reader/writer (the Compact Framework has none).
    /// Objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;,
    /// numbers decimal, plus string, bool and null.
    /// </summary>
    public sealed class Json
    {
        private const int MaxDepth = 64;
        private readonly string _s;
        private int _i;

        private Json(string s) { _s = s; }

        public static object Parse(string text)
        {
            Json p = new Json(text);
            object v = p.Value(0);
            p.Space();
            if (p._i != text.Length) throw p.Error();
            return v;
        }

        private FormatException Error()
        {
            return new FormatException("Invalid JSON at position " + _i);
        }

        private void Space()
        {
            while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\r' || _s[_i] == '\n')) _i++;
        }

        private char Peek()
        {
            if (_i >= _s.Length) throw Error();
            return _s[_i];
        }

        private void Expect(string word)
        {
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Error();
            _i += word.Length;
        }

        private object Value(int depth)
        {
            if (depth > MaxDepth) throw Error();
            Space();
            switch (Peek())
            {
                case '{': return Object(depth);
                case '[': return Array(depth);
                case '"': return String();
                case 't': Expect("true"); return true;
                case 'f': Expect("false"); return false;
                case 'n': Expect("null"); return null;
                default: return Number();
            }
        }

        private object Object(int depth)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            _i++;
            Space();
            if (Peek() == '}') { _i++; return d; }
            while (true)
            {
                Space();
                if (Peek() != '"') throw Error();
                string key = String();
                Space();
                Expect(":");
                d[key] = Value(depth + 1);
                Space();
                char c = Peek();
                _i++;
                if (c == '}') return d;
                if (c != ',') throw Error();
            }
        }

        private object Array(int depth)
        {
            List<object> l = new List<object>();
            _i++;
            Space();
            if (Peek() == ']') { _i++; return l; }
            while (true)
            {
                l.Add(Value(depth + 1));
                Space();
                char c = Peek();
                _i++;
                if (c == ']') return l;
                if (c != ',') throw Error();
            }
        }

        private string String()
        {
            StringBuilder b = new StringBuilder();
            _i++;
            while (true)
            {
                char c = Peek();
                _i++;
                if (c == '"') return b.ToString();
                if (c != '\\') { b.Append(c); continue; }
                c = Peek();
                _i++;
                switch (c)
                {
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'n': b.Append('\n'); break;
                    case 'r': b.Append('\r'); break;
                    case 't': b.Append('\t'); break;
                    case 'u':
                        if (_i + 4 > _s.Length) throw Error();
                        b.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                        _i += 4;
                        break;
                    case '"': case '\\': case '/': b.Append(c); break;
                    default: throw Error();
                }
            }
        }

        private object Number()
        {
            int start = _i;
            while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
            if (start == _i) throw Error();
            return decimal.Parse(_s.Substring(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        public static string Quote(string s)
        {
            StringBuilder b = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            return b.Append('"').ToString();
        }

        // ---- typed access that tolerates missing members ----

        public static Dictionary<string, object> Obj(object o)
        {
            return o as Dictionary<string, object>;
        }

        public static object Get(object o, string key)
        {
            Dictionary<string, object> d = Obj(o);
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        public static string Str(object o, string key)
        {
            string s = Get(o, key) as string;
            return s == null ? "" : s;
        }

        public static decimal Num(object o, string key)
        {
            object v = Get(o, key);
            return v is decimal ? (decimal)v : 0m;
        }

        public static bool Bool(object o, string key)
        {
            object v = Get(o, key);
            return v is bool && (bool)v;
        }

        public static List<object> List(object o, string key)
        {
            List<object> l = Get(o, key) as List<object>;
            return l == null ? new List<object>() : l;
        }
    }
}
