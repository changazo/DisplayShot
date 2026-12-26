using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DisplayShot.Common
{
    public enum JsonKind
    {
        Null = 0,
        Bool = 1,
        Int = 2,
        Double = 3,
        String = 4,
        Array = 5,
        Object = 6
    }

    public sealed class JsonValue
    {
        private readonly JsonKind _kind;
        private readonly bool _boolValue;
        private readonly long _intValue;
        private readonly double _doubleValue;
        private readonly string _stringValue;
        private readonly List<JsonValue> _arrayValue;
        private readonly Dictionary<string, JsonValue> _objectValue;
        private readonly List<string> _keys;

        private JsonValue(
            JsonKind kind,
            bool boolValue,
            long intValue,
            double doubleValue,
            string stringValue,
            List<JsonValue> arrayValue,
            Dictionary<string, JsonValue> objectValue,
            List<string> keys)
        {
            _kind = kind;
            _boolValue = boolValue;
            _intValue = intValue;
            _doubleValue = doubleValue;
            _stringValue = stringValue;
            _arrayValue = arrayValue;
            _objectValue = objectValue;
            _keys = keys;
        }

        public JsonKind Kind { get { return _kind; } }
        public bool BoolValue { get { return _boolValue; } }
        public long IntValue { get { return _intValue; } }
        public double DoubleValue { get { return _doubleValue; } }
        public string StringValue { get { return _stringValue; } }
        public List<JsonValue> ArrayValue { get { return _arrayValue; } }
        public Dictionary<string, JsonValue> ObjectValue { get { return _objectValue; } }
        public List<string> Keys { get { return _keys; } }

        public static JsonValue Null()
        {
            return new JsonValue(JsonKind.Null, false, 0L, 0.0, null, null, null, null);
        }

        public static JsonValue FromBool(bool value)
        {
            return new JsonValue(JsonKind.Bool, value, 0L, 0.0, null, null, null, null);
        }

        public static JsonValue FromInt(long value)
        {
            return new JsonValue(JsonKind.Int, false, value, (double)value, null, null, null, null);
        }

        public static JsonValue FromDouble(double value)
        {
            return new JsonValue(JsonKind.Double, false, 0L, value, null, null, null, null);
        }

        public static JsonValue FromString(string value)
        {
            if (value == null)
            {
                return Null();
            }
            return new JsonValue(JsonKind.String, false, 0L, 0.0, value, null, null, null);
        }

        public static JsonValue Array()
        {
            return new JsonValue(JsonKind.Array, false, 0L, 0.0, null, new List<JsonValue>(), null, null);
        }

        public static JsonValue Object()
        {
            return new JsonValue(
                JsonKind.Object,
                false,
                0L,
                0.0,
                null,
                null,
                new Dictionary<string, JsonValue>(StringComparer.Ordinal),
                new List<string>());
        }

        public bool AsInt(out long value)
        {
            if (_kind == JsonKind.Int)
            {
                value = _intValue;
                return true;
            }
            value = 0L;
            return false;
        }

        public bool AsDouble(out double value)
        {
            if (_kind == JsonKind.Double)
            {
                value = _doubleValue;
                return true;
            }
            if (_kind == JsonKind.Int)
            {
                value = (double)_intValue;
                return true;
            }
            value = 0.0;
            return false;
        }

        public JsonValue Get(string key)
        {
            if (_kind != JsonKind.Object || _objectValue == null || key == null)
            {
                return null;
            }
            JsonValue val;
            if (_objectValue.TryGetValue(key, out val))
            {
                return val;
            }
            return null;
        }

        public JsonValue Set(string key, JsonValue val)
        {
            if (_kind != JsonKind.Object || _objectValue == null)
            {
                throw new InvalidOperationException("Cannot call Set on a non-object JsonValue.");
            }
            if (key == null)
            {
                throw new ArgumentNullException("key");
            }
            JsonValue effective = val ?? Null();
            if (!_objectValue.ContainsKey(key))
            {
                _keys.Add(key);
            }
            _objectValue[key] = effective;
            return this;
        }

        public JsonValue Add(JsonValue item)
        {
            if (_kind != JsonKind.Array || _arrayValue == null)
            {
                throw new InvalidOperationException("Cannot call Add on a non-array JsonValue.");
            }
            _arrayValue.Add(item ?? Null());
            return this;
        }
    }

    public sealed class JsonValidationException : Exception
    {
        public string ErrorCode;
        public string Subcode;

        public JsonValidationException(string errorCode, string message)
            : base(message)
        {
            ErrorCode = errorCode;
            Subcode = null;
        }

        public JsonValidationException(string errorCode, string subcode, string message)
            : base(message)
        {
            ErrorCode = errorCode;
            Subcode = subcode;
        }
    }

    public static class StrictJson
    {
        public const int DefaultMaxBytes = 1048576;
        public const int DefaultMaxDepth = 32;

        private sealed class Parser
        {
            private readonly string _s;
            private readonly int _len;
            private readonly int _maxDepth;
            private int _pos;

            public Parser(string s, int maxDepth)
            {
                _s = s;
                _len = s.Length;
                _maxDepth = maxDepth;
                _pos = 0;
            }

            public JsonValue ParseRoot()
            {
                SkipWhitespace();
                if (_pos >= _len)
                {
                    throw new JsonValidationException("INVALID_ARGUMENT", "SCHEMA_VALIDATION_FAILED", "JSON input is empty.");
                }

                JsonValue root = ParseValue(0);
                SkipWhitespace();
                if (_pos < _len)
                {
                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Unexpected trailing token at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                }
                return root;
            }

            private void SkipWhitespace()
            {
                while (_pos < _len)
                {
                    char c = _s[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            private JsonValue ParseValue(int depth)
            {
                if (_pos >= _len)
                {
                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Unexpected end of JSON input at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                }

                char c = _s[_pos];
                if (c == '{')
                {
                    return ParseObject(depth + 1);
                }
                if (c == '[')
                {
                    return ParseArray(depth + 1);
                }
                if (c == '"')
                {
                    return JsonValue.FromString(ParseString());
                }
                if (c == 't')
                {
                    return ParseTrue();
                }
                if (c == 'f')
                {
                    return ParseFalse();
                }
                if (c == 'n')
                {
                    return ParseNull();
                }
                if (c == '-' || (c >= '0' && c <= '9'))
                {
                    return ParseNumber();
                }

                throw new JsonValidationException(
                    "INVALID_ARGUMENT",
                    "SCHEMA_VALIDATION_FAILED",
                    "Unexpected character '" + c + "' at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
            }

            private JsonValue ParseObject(int nextDepth)
            {
                if (nextDepth > _maxDepth)
                {
                    throw new JsonValidationException(
                        "LIMIT_EXCEEDED",
                        "JSON nesting depth exceeds maximum allowed depth of " + _maxDepth.ToString(CultureInfo.InvariantCulture) + ".");
                }

                _pos++; // '{'
                JsonValue obj = JsonValue.Object();
                SkipWhitespace();

                if (_pos < _len && _s[_pos] == '}')
                {
                    _pos++;
                    return obj;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (_pos >= _len || _s[_pos] != '"')
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Expected quoted object key at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                    }

                    int keyOffset = _pos;
                    string key = ParseString();

                    if (obj.ObjectValue.ContainsKey(key))
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "DUPLICATE_KEY",
                            "Duplicate key '" + key + "' in JSON object at offset " + keyOffset.ToString(CultureInfo.InvariantCulture) + ".");
                    }

                    SkipWhitespace();
                    if (_pos >= _len || _s[_pos] != ':')
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Expected ':' after object key '" + key + "' at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                    }
                    _pos++; // ':'

                    SkipWhitespace();
                    JsonValue val = ParseValue(nextDepth);
                    obj.Set(key, val);

                    SkipWhitespace();
                    if (_pos >= _len)
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Unterminated JSON object.");
                    }

                    char sep = _s[_pos];
                    if (sep == '}')
                    {
                        _pos++;
                        return obj;
                    }
                    if (sep == ',')
                    {
                        _pos++;
                        continue;
                    }

                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Expected ',' or '}' in JSON object at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }

            private JsonValue ParseArray(int nextDepth)
            {
                if (nextDepth > _maxDepth)
                {
                    throw new JsonValidationException(
                        "LIMIT_EXCEEDED",
                        "JSON nesting depth exceeds maximum allowed depth of " + _maxDepth.ToString(CultureInfo.InvariantCulture) + ".");
                }

                _pos++; // '['
                JsonValue arr = JsonValue.Array();
                SkipWhitespace();

                if (_pos < _len && _s[_pos] == ']')
                {
                    _pos++;
                    return arr;
                }

                while (true)
                {
                    SkipWhitespace();
                    JsonValue item = ParseValue(nextDepth);
                    arr.Add(item);

                    SkipWhitespace();
                    if (_pos >= _len)
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Unterminated JSON array.");
                    }

                    char sep = _s[_pos];
                    if (sep == ']')
                    {
                        _pos++;
                        return arr;
                    }
                    if (sep == ',')
                    {
                        _pos++;
                        continue;
                    }

                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Expected ',' or ']' in JSON array at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }

            private string ParseString()
            {
                if (_pos >= _len || _s[_pos] != '"')
                {
                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Expected '\"' at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                }

                _pos++; // '"'
                StringBuilder sb = new StringBuilder();

                while (_pos < _len)
                {
                    char c = _s[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c < 0x20)
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Unescaped control character in JSON string at offset " + (_pos - 1).ToString(CultureInfo.InvariantCulture) + ".");
                    }
                    if (c == '\\')
                    {
                        if (_pos >= _len)
                        {
                            throw new JsonValidationException(
                                "INVALID_ARGUMENT",
                                "SCHEMA_VALIDATION_FAILED",
                                "Unterminated escape sequence in JSON string.");
                        }

                        char esc = _s[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                int codeUnit = ParseHex4();
                                char ch = (char)codeUnit;
                                if (char.IsHighSurrogate(ch))
                                {
                                    if (_pos + 6 <= _len && _s[_pos] == '\\' && _s[_pos + 1] == 'u')
                                    {
                                        _pos += 2;
                                        int lowUnit = ParseHex4();
                                        char lowCh = (char)lowUnit;
                                        if (!char.IsLowSurrogate(lowCh))
                                        {
                                            throw new JsonValidationException(
                                                "INVALID_ARGUMENT",
                                                "SCHEMA_VALIDATION_FAILED",
                                                "Invalid UTF-16 low surrogate escape in JSON string.");
                                        }
                                        sb.Append(ch);
                                        sb.Append(lowCh);
                                    }
                                    else
                                    {
                                        throw new JsonValidationException(
                                            "INVALID_ARGUMENT",
                                            "SCHEMA_VALIDATION_FAILED",
                                            "Unpaired UTF-16 high surrogate escape in JSON string.");
                                    }
                                }
                                else if (char.IsLowSurrogate(ch))
                                {
                                    throw new JsonValidationException(
                                        "INVALID_ARGUMENT",
                                        "SCHEMA_VALIDATION_FAILED",
                                        "Unpaired UTF-16 low surrogate escape in JSON string.");
                                }
                                else
                                {
                                    sb.Append(ch);
                                }
                                break;
                            default:
                                throw new JsonValidationException(
                                    "INVALID_ARGUMENT",
                                    "SCHEMA_VALIDATION_FAILED",
                                    "Invalid escape '\\" + esc + "' in JSON string at offset " + (_pos - 1).ToString(CultureInfo.InvariantCulture) + ".");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                throw new JsonValidationException(
                    "INVALID_ARGUMENT",
                    "SCHEMA_VALIDATION_FAILED",
                    "Unterminated JSON string.");
            }

            private int ParseHex4()
            {
                if (_pos + 4 > _len)
                {
                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Truncated \\uXXXX escape in JSON string.");
                }

                int val = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = _s[_pos++];
                    int digit;
                    if (c >= '0' && c <= '9')
                    {
                        digit = c - '0';
                    }
                    else if (c >= 'a' && c <= 'f')
                    {
                        digit = 10 + (c - 'a');
                    }
                    else if (c >= 'A' && c <= 'F')
                    {
                        digit = 10 + (c - 'A');
                    }
                    else
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Invalid hex digit '" + c + "' in \\uXXXX escape.");
                    }
                    val = (val << 4) | digit;
                }
                return val;
            }

            private JsonValue ParseTrue()
            {
                if (_pos + 4 <= _len && string.CompareOrdinal(_s, _pos, "true", 0, 4) == 0)
                {
                    _pos += 4;
                    return JsonValue.FromBool(true);
                }
                throw new JsonValidationException(
                    "INVALID_ARGUMENT",
                    "SCHEMA_VALIDATION_FAILED",
                    "Invalid literal at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
            }

            private JsonValue ParseFalse()
            {
                if (_pos + 5 <= _len && string.CompareOrdinal(_s, _pos, "false", 0, 5) == 0)
                {
                    _pos += 5;
                    return JsonValue.FromBool(false);
                }
                throw new JsonValidationException(
                    "INVALID_ARGUMENT",
                    "SCHEMA_VALIDATION_FAILED",
                    "Invalid literal at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
            }

            private JsonValue ParseNull()
            {
                if (_pos + 4 <= _len && string.CompareOrdinal(_s, _pos, "null", 0, 4) == 0)
                {
                    _pos += 4;
                    return JsonValue.Null();
                }
                throw new JsonValidationException(
                    "INVALID_ARGUMENT",
                    "SCHEMA_VALIDATION_FAILED",
                    "Invalid literal at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
            }

            private JsonValue ParseNumber()
            {
                int start = _pos;
                bool isFloat = false;

                if (_s[_pos] == '-')
                {
                    _pos++;
                    if (_pos >= _len)
                    {
                        throw new JsonValidationException("INVALID_ARGUMENT", "SCHEMA_VALIDATION_FAILED", "Invalid number '-' at end of input.");
                    }
                }

                if (_s[_pos] == '0')
                {
                    _pos++;
                    if (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Leading zero is not allowed in JSON number at offset " + start.ToString(CultureInfo.InvariantCulture) + ".");
                    }
                }
                else if (_s[_pos] >= '1' && _s[_pos] <= '9')
                {
                    _pos++;
                    while (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                    {
                        _pos++;
                    }
                }
                else
                {
                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Invalid number syntax at offset " + start.ToString(CultureInfo.InvariantCulture) + ".");
                }

                if (_pos < _len && _s[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    if (_pos >= _len || _s[_pos] < '0' || _s[_pos] > '9')
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Expected digit after decimal point at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                    }
                    while (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                    {
                        _pos++;
                    }
                }

                if (_pos < _len && (_s[_pos] == 'e' || _s[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (_pos < _len && (_s[_pos] == '+' || _s[_pos] == '-'))
                    {
                        _pos++;
                    }
                    if (_pos >= _len || _s[_pos] < '0' || _s[_pos] > '9')
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Expected exponent digits at offset " + _pos.ToString(CultureInfo.InvariantCulture) + ".");
                    }
                    while (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                    {
                        _pos++;
                    }
                }

                string raw = _s.Substring(start, _pos - start);
                if (!isFloat)
                {
                    long intVal;
                    if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out intVal))
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "SCHEMA_VALIDATION_FAILED",
                            "Integer literal '" + raw + "' exceeds 64-bit signed integer range.");
                    }
                    return JsonValue.FromInt(intVal);
                }

                double dblVal;
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dblVal)
                    || double.IsNaN(dblVal)
                    || double.IsInfinity(dblVal))
                {
                    throw new JsonValidationException(
                        "INVALID_ARGUMENT",
                        "SCHEMA_VALIDATION_FAILED",
                        "Floating-point literal '" + raw + "' is not finite.");
                }
                return JsonValue.FromDouble(dblVal);
            }
        }

        public static JsonValue Parse(string json, int maxBytes = DefaultMaxBytes, int maxDepth = DefaultMaxDepth)
        {
            if (json == null)
            {
                throw new JsonValidationException("INVALID_ARGUMENT", "SCHEMA_VALIDATION_FAILED", "JSON input cannot be null.");
            }
            if (maxBytes <= 0)
            {
                throw new ArgumentOutOfRangeException("maxBytes");
            }
            if (maxDepth <= 0)
            {
                throw new ArgumentOutOfRangeException("maxDepth");
            }

            int byteCount = Encoding.UTF8.GetByteCount(json);
            if (byteCount > maxBytes)
            {
                throw new JsonValidationException(
                    "LIMIT_EXCEEDED",
                    "JSON payload size " + byteCount.ToString(CultureInfo.InvariantCulture)
                    + " bytes exceeds maximum allowed " + maxBytes.ToString(CultureInfo.InvariantCulture) + " bytes.");
            }

            Parser parser = new Parser(json, maxDepth);
            return parser.ParseRoot();
        }

        public static string Serialize(JsonValue value, bool indented = false)
        {
            StringBuilder sb = new StringBuilder();
            WriteValue(sb, value ?? JsonValue.Null(), indented, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, JsonValue value, bool indented, int depth)
        {
            switch (value.Kind)
            {
                case JsonKind.Null:
                    sb.Append("null");
                    return;

                case JsonKind.Bool:
                    sb.Append(value.BoolValue ? "true" : "false");
                    return;

                case JsonKind.Int:
                    sb.Append(value.IntValue.ToString(CultureInfo.InvariantCulture));
                    return;

                case JsonKind.Double:
                    double d = value.DoubleValue;
                    if (double.IsNaN(d) || double.IsInfinity(d))
                    {
                        throw new JsonValidationException(
                            "INVALID_ARGUMENT",
                            "Cannot serialize non-finite double (NaN or Infinity) to JSON.");
                    }
                    if (d == 0.0)
                    {
                        d = 0.0;
                    }
                    string formatted = d.ToString("R", CultureInfo.InvariantCulture);
                    if (formatted.IndexOf('.') < 0 && formatted.IndexOf('e') < 0 && formatted.IndexOf('E') < 0)
                    {
                        formatted = formatted + ".0";
                    }
                    sb.Append(formatted);
                    return;

                case JsonKind.String:
                    WriteEscapedString(sb, value.StringValue);
                    return;

                case JsonKind.Array:
                    List<JsonValue> arr = value.ArrayValue;
                    if (arr == null || arr.Count == 0)
                    {
                        sb.Append("[]");
                        return;
                    }
                    sb.Append('[');
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        if (indented)
                        {
                            sb.Append('\n');
                            WriteIndent(sb, depth + 1);
                        }
                        WriteValue(sb, arr[i] ?? JsonValue.Null(), indented, depth + 1);
                    }
                    if (indented)
                    {
                        sb.Append('\n');
                        WriteIndent(sb, depth);
                    }
                    sb.Append(']');
                    return;

                case JsonKind.Object:
                    List<string> keys = value.Keys;
                    Dictionary<string, JsonValue> map = value.ObjectValue;
                    if (keys == null || map == null || keys.Count == 0)
                    {
                        sb.Append("{}");
                        return;
                    }
                    sb.Append('{');
                    for (int i = 0; i < keys.Count; i++)
                    {
                        string k = keys[i];
                        JsonValue v;
                        if (!map.TryGetValue(k, out v))
                        {
                            v = JsonValue.Null();
                        }
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        if (indented)
                        {
                            sb.Append('\n');
                            WriteIndent(sb, depth + 1);
                        }
                        WriteEscapedString(sb, k);
                        sb.Append(indented ? ": " : ":");
                        WriteValue(sb, v ?? JsonValue.Null(), indented, depth + 1);
                    }
                    if (indented)
                    {
                        sb.Append('\n');
                        WriteIndent(sb, depth);
                    }
                    sb.Append('}');
                    return;
            }
        }

        private static void WriteIndent(StringBuilder sb, int depth)
        {
            for (int i = 0; i < depth; i++)
            {
                sb.Append("  ");
            }
        }

        private static void WriteEscapedString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20 || c == 0x7F)
                            {
                                sb.Append("\\u");
                                sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else if (char.IsHighSurrogate(c))
                            {
                                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                                {
                                    sb.Append(c);
                                    sb.Append(s[i + 1]);
                                    i++;
                                }
                                else
                                {
                                    sb.Append("\\u");
                                    sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                                }
                            }
                            else if (char.IsLowSurrogate(c))
                            {
                                sb.Append("\\u");
                                sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }
}
