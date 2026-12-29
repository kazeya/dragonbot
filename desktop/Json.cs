using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Web.Script.Serialization;

namespace DragonBot
{
    // All messages crossing the Node boundary are JSON objects. Keep their exact
    // field names and distinguish a missing value from false, zero or an empty list.
    internal sealed class Obj : Dictionary<string, object>
    {
        public Obj() : base(StringComparer.Ordinal) {}
        public static Obj Create(params object[] pairs)
        {
            var obj = new Obj();
            for (int i = 0; i < pairs.Length; i += 2) obj[(string)pairs[i]] = pairs[i + 1];
            return obj;
        }

        static JavaScriptSerializer Codec()
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024, RecursionLimit = 64 };
        }

        public static string Encode(object data) { return Codec().Serialize(data); }
        public static Obj Parse(string text)
        {
            var root = ConvertValue(Codec().DeserializeObject(text)) as Obj;
            if (root == null) throw new FormatException("Expected a JSON object.");
            return root;
        }
        static object ConvertValue(object data)
        {
            var dict = data as IDictionary<string,object>;
            if (dict != null)
            {
                var obj = new Obj();
                foreach (var item in dict) obj[item.Key] = ConvertValue(item.Value);
                return obj;
            }
            var list = data as IList;
            return list == null ? data : list.Cast<object>().Select(ConvertValue).ToArray();
        }

        public Obj Clone() { return Parse(Encode(this)); }
        public Obj Pick(params string[] names)
        {
            var result = new Obj();
            foreach (string name in names) if (ContainsKey(name)) result[name] = this[name];
            return result;
        }
        public void Merge(Obj source)
        {
            if (source != null) foreach (var p in source) this[p.Key] = p.Value;
        }
        public bool Has(string key) { return ContainsKey(key) && this[key] != null; }
        public object V(string key, object fallback = null)
        {
            object item;
            return TryGetValue(key, out item) && item != null ? item : fallback;
        }
        public string S(string key, string fallback = "")
        {
            return Has(key) ? Convert.ToString(this[key], CultureInfo.InvariantCulture) : fallback;
        }
        public string Or(string key, string fallback)
        {
            var text = S(key);
            return text.Length == 0 ? fallback : text;
        }
        public bool B(string key, bool fallback = false)
        {
            var v = V(key);
            return v == null ? fallback : v is bool ? (bool)v : v is string ? ((string)v).Length != 0 : v is Obj || v is IList || D(key) != 0;
        }
        public double D(string key, double fallback = 0)
        {
            double n;
            return double.TryParse(S(key), NumberStyles.Float, CultureInfo.InvariantCulture, out n) &&
                !Double.IsInfinity(n) && !Double.IsNaN(n) ? n : fallback;
        }
        public int I(string key, int fallback = 0) { return (int)D(key, fallback); }
        public long L(string key, long fallback = 0) { return (long)D(key, fallback); }
        public Obj Get(string key) { return V(key) as Obj; }
        public Obj O(string key) { return Get(key) ?? new Obj(); }
        public object[] A(string key)
        {
            var items = V(key) as IList;
            return items == null ? new object[0] : items.Cast<object>().ToArray();
        }
        public Obj[] Rows(string key) { return A(key).OfType<Obj>().ToArray(); }
        public string[] Strings(string key) { return A(key).OfType<string>().ToArray(); }
        public override string ToString() { return Encode(this); }
    }
}
