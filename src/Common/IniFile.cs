using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DisplayShot.Common
{
    public sealed class IniFile
    {
        private enum LineKind
        {
            Blank,
            Comment,
            KeyValue
        }

        private sealed class IniLine
        {
            public LineKind Kind;
            public string RawText;
            public string Key;
            public string Value;
        }

        private sealed class IniSection
        {
            public string Name;
            public readonly List<IniLine> Lines = new List<IniLine>();
            public readonly Dictionary<string, IniLine> KeyIndex = new Dictionary<string, IniLine>(StringComparer.OrdinalIgnoreCase);
        }

        private readonly List<IniLine> _preamble = new List<IniLine>();
        private readonly List<IniSection> _sections = new List<IniSection>();
        private readonly Dictionary<string, IniSection> _sectionIndex = new Dictionary<string, IniSection>(StringComparer.OrdinalIgnoreCase);

        public static IniFile Load(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Trim().Length == 0)
            {
                return new IniFile();
            }

            if (!File.Exists(path))
            {
                return new IniFile();
            }

            string text;
            using (StreamReader reader = new StreamReader(path, new UTF8Encoding(false), true))
            {
                text = reader.ReadToEnd();
            }
            return Parse(text);
        }

        public static IniFile Parse(string text)
        {
            IniFile ini = new IniFile();
            if (string.IsNullOrEmpty(text))
            {
                return ini;
            }

            IniSection currentSection = null;
            using (StringReader reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0)
                    {
                        IniLine blankLine = new IniLine { Kind = LineKind.Blank, RawText = "" };
                        if (currentSection == null)
                        {
                            ini._preamble.Add(blankLine);
                        }
                        else
                        {
                            currentSection.Lines.Add(blankLine);
                        }
                        continue;
                    }

                    if (trimmed[0] == ';' || trimmed[0] == '#')
                    {
                        IniLine commentLine = new IniLine { Kind = LineKind.Comment, RawText = line };
                        if (currentSection == null)
                        {
                            ini._preamble.Add(commentLine);
                        }
                        else
                        {
                            currentSection.Lines.Add(commentLine);
                        }
                        continue;
                    }

                    if (trimmed[0] == '[')
                    {
                        if (trimmed[trimmed.Length - 1] == ']' && trimmed.Length >= 3)
                        {
                            string secName = trimmed.Substring(1, trimmed.Length - 2).Trim();
                            if (secName.Length > 0 && secName.IndexOf('[') < 0 && secName.IndexOf(']') < 0)
                            {
                                currentSection = ini.GetOrCreateSection(secName);
                            }
                        }
                        // Unclosed or empty section headers are malformed: safely ignore.
                        continue;
                    }

                    if (currentSection == null)
                    {
                        // Key-value or junk before any section header: safely ignore.
                        continue;
                    }

                    int eqIdx = line.IndexOf('=');
                    if (eqIdx <= 0)
                    {
                        // Malformed line without '=' or with empty key: safely ignore.
                        continue;
                    }

                    string key = line.Substring(0, eqIdx).Trim();
                    if (key.Length == 0)
                    {
                        continue;
                    }

                    string val = line.Substring(eqIdx + 1).Trim();
                    IniLine existing;
                    if (currentSection.KeyIndex.TryGetValue(key, out existing))
                    {
                        existing.Value = val;
                    }
                    else
                    {
                        IniLine kv = new IniLine
                        {
                            Kind = LineKind.KeyValue,
                            Key = key,
                            Value = val
                        };
                        currentSection.Lines.Add(kv);
                        currentSection.KeyIndex[key] = kv;
                    }
                }
            }

            return ini;
        }

        public string Serialize()
        {
            StringBuilder sb = new StringBuilder();
            string nl = Environment.NewLine;

            for (int i = 0; i < _preamble.Count; i++)
            {
                IniLine line = _preamble[i];
                if (line.Kind == LineKind.Blank)
                {
                    sb.Append(nl);
                }
                else if (line.Kind == LineKind.Comment)
                {
                    sb.Append(line.RawText).Append(nl);
                }
            }

            for (int s = 0; s < _sections.Count; s++)
            {
                IniSection sec = _sections[s];
                if (sec.Lines.Count == 0)
                {
                    continue;
                }

                if (sb.Length > 0 && !EndsWithBlankLine(sb, nl))
                {
                    sb.Append(nl);
                }

                sb.Append('[').Append(sec.Name).Append(']').Append(nl);
                for (int i = 0; i < sec.Lines.Count; i++)
                {
                    IniLine line = sec.Lines[i];
                    if (line.Kind == LineKind.KeyValue)
                    {
                        sb.Append(line.Key).Append('=').Append(line.Value ?? "").Append(nl);
                    }
                    else if (line.Kind == LineKind.Comment)
                    {
                        sb.Append(line.RawText).Append(nl);
                    }
                    else if (line.Kind == LineKind.Blank)
                    {
                        sb.Append(nl);
                    }
                }
            }

            return sb.ToString();
        }

        public string GetString(string section, string key, string defaultValue)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key))
            {
                return defaultValue;
            }

            IniSection sec;
            if (!_sectionIndex.TryGetValue(section.Trim(), out sec))
            {
                return defaultValue;
            }

            IniLine line;
            if (!sec.KeyIndex.TryGetValue(key.Trim(), out line))
            {
                return defaultValue;
            }

            return line.Value;
        }

        public int GetInt(string section, string key, int defaultValue)
        {
            string raw = GetString(section, key, null);
            if (raw == null)
            {
                return defaultValue;
            }

            int parsed;
            if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return defaultValue;
        }

        public bool GetBool(string section, string key, bool defaultValue)
        {
            string raw = GetString(section, key, null);
            if (raw == null)
            {
                return defaultValue;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "1", StringComparison.Ordinal)
                || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(trimmed, "0", StringComparison.Ordinal)
                || string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "no", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return defaultValue;
        }

        public void SetString(string section, string key, string value)
        {
            if (string.IsNullOrEmpty(section) || section.Trim().Length == 0)
            {
                throw new ArgumentException("INI section cannot be null or whitespace.", "section");
            }
            if (string.IsNullOrEmpty(key) || key.Trim().Length == 0)
            {
                throw new ArgumentException("INI key cannot be null or whitespace.", "key");
            }

            string cleanSection = SanitizeIdentifier(section.Trim(), false);
            string cleanKey = SanitizeIdentifier(key.Trim(), true);
            string cleanValue = SanitizeValue(value);

            IniSection sec = GetOrCreateSection(cleanSection);
            IniLine existing;
            if (sec.KeyIndex.TryGetValue(cleanKey, out existing))
            {
                existing.Value = cleanValue;
                return;
            }

            IniLine kv = new IniLine
            {
                Kind = LineKind.KeyValue,
                Key = cleanKey,
                Value = cleanValue
            };

            int insertAt = sec.Lines.Count;
            while (insertAt > 0 && sec.Lines[insertAt - 1].Kind == LineKind.Blank)
            {
                insertAt--;
            }
            sec.Lines.Insert(insertAt, kv);
            sec.KeyIndex[cleanKey] = kv;
        }

        public void SetInt(string section, string key, int value)
        {
            SetString(section, key, value.ToString(CultureInfo.InvariantCulture));
        }

        public void SetBool(string section, string key, bool value)
        {
            SetString(section, key, value ? "1" : "0");
        }

        public bool RemoveKey(string section, string key)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key))
            {
                return false;
            }

            IniSection sec;
            if (!_sectionIndex.TryGetValue(section.Trim(), out sec))
            {
                return false;
            }

            IniLine line;
            string cleanKey = key.Trim();
            if (!sec.KeyIndex.TryGetValue(cleanKey, out line))
            {
                return false;
            }

            sec.KeyIndex.Remove(cleanKey);
            sec.Lines.Remove(line);
            return true;
        }

        public bool HasKey(string section, string key)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key))
            {
                return false;
            }

            IniSection sec;
            if (!_sectionIndex.TryGetValue(section.Trim(), out sec))
            {
                return false;
            }

            return sec.KeyIndex.ContainsKey(key.Trim());
        }

        public bool TrySave(string path, out string error)
        {
            return PathSafety.AtomicWriteText(path, Serialize(), true, out error);
        }

        private IniSection GetOrCreateSection(string name)
        {
            IniSection sec;
            if (!_sectionIndex.TryGetValue(name, out sec))
            {
                sec = new IniSection { Name = name };
                _sections.Add(sec);
                _sectionIndex[name] = sec;
            }
            return sec;
        }

        private static bool EndsWithBlankLine(StringBuilder sb, string nl)
        {
            string doubleNl = nl + nl;
            if (sb.Length < doubleNl.Length)
            {
                return false;
            }
            for (int i = 0; i < doubleNl.Length; i++)
            {
                if (sb[sb.Length - doubleNl.Length + i] != doubleNl[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static string SanitizeIdentifier(string id, bool isKey)
        {
            if (id.IndexOf('\r') >= 0 || id.IndexOf('\n') >= 0 || id.IndexOf('[') >= 0 || id.IndexOf(']') >= 0)
            {
                throw new ArgumentException("INI identifier contains invalid characters: " + id);
            }
            if (isKey && id.IndexOf('=') >= 0)
            {
                throw new ArgumentException("INI key cannot contain '=': " + id);
            }
            return id;
        }

        private static string SanitizeValue(string value)
        {
            if (value == null)
            {
                return "";
            }
            return value.Replace("\r", "").Replace("\n", "");
        }
    }
}
