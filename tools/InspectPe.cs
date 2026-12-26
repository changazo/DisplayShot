using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace DisplayShot.Tools
{
    internal static class InspectPe
    {
        sealed class SectionHeader
        {
            public uint VirtualSize;
            public uint VirtualAddress;
            public uint SizeOfRawData;
            public uint PointerToRawData;
        }

        static int Main(string[] args)
        {
            string exePath = null;
            List<string> forbidTypes = new List<string>();
            List<string> allowRefs = new List<string>();
            List<string> forbidRefs = new List<string>();
            List<string> expectedResources = new List<string>();
            bool checkExpectedResources = false;
            long maxBytes = -1;
            long baselineBytes = -1;
            string expectedVersion = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--help" || a == "-h")
                {
                    PrintUsage();
                    return 0;
                }
                if (a == "--input" || a == "--exe")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    exePath = args[++i];
                }
                else if (a == "--forbid-type")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    AddCsv(forbidTypes, args[++i]);
                }
                else if (a == "--allow-ref")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    AddCsv(allowRefs, args[++i]);
                }
                else if (a == "--forbid-ref")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    AddCsv(forbidRefs, args[++i]);
                }
                else if (a == "--expected-resources")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    checkExpectedResources = true;
                    LoadExpectedResources(args[++i], expectedResources);
                }
                else if (a == "--expect-resource")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    checkExpectedResources = true;
                    AddCsv(expectedResources, args[++i]);
                }
                else if (a == "--max-bytes")
                {
                    if (i + 1 >= args.Length || !long.TryParse(args[++i], out maxBytes))
                    {
                        Console.Error.WriteLine("Invalid --max-bytes value.");
                        return 2;
                    }
                }
                else if (a == "--baseline-bytes")
                {
                    if (i + 1 >= args.Length || !long.TryParse(args[++i], out baselineBytes))
                    {
                        Console.Error.WriteLine("Invalid --baseline-bytes value.");
                        return 2;
                    }
                }
                else if (a == "--expected-version")
                {
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + a); return 2; }
                    expectedVersion = args[++i].Trim();
                }
                else if (a.StartsWith("--"))
                {
                    Console.Error.WriteLine("Unknown option: " + a);
                    return 2;
                }
                else if (exePath == null)
                {
                    exePath = a;
                }
                else
                {
                    Console.Error.WriteLine("Unexpected argument: " + a);
                    return 2;
                }
            }

            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                Console.Error.WriteLine("Target executable not found: " + (exePath ?? "<none>"));
                return 2;
            }

            string fullPath = Path.GetFullPath(exePath);
            byte[] peBytes = File.ReadAllBytes(fullPath);
            long fileBytes = peBytes.LongLength;
            string sha256 = ComputeSha256(peBytes);

            List<string> refAsmNames = new List<string>();
            List<string> resourceNames = new List<string>();
            List<string> reflectedTypes = new List<string>();
            List<string> peTypeDefs = new List<string>();
            List<string> peTypeRefs = new List<string>();
            List<string> violations = new List<string>();
            string assemblyVersion = "";
            string fileVersion = "";
            string informationalVersion = "";

            try
            {
                AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += delegate(object sender, ResolveEventArgs e)
                {
                    try { return Assembly.ReflectionOnlyLoad(e.Name); }
                    catch (Exception) { return null; }
                };

                Assembly asm = Assembly.ReflectionOnlyLoadFrom(fullPath);
                Version asmVer = asm.GetName().Version;
                if (asmVer != null) assemblyVersion = asmVer.ToString();
                try
                {
                    IList<CustomAttributeData> attrs = CustomAttributeData.GetCustomAttributes(asm);
                    for (int i = 0; i < attrs.Count; i++)
                    {
                        string attrName = attrs[i].Constructor != null && attrs[i].Constructor.DeclaringType != null
                            ? attrs[i].Constructor.DeclaringType.FullName
                            : "";
                        if (attrs[i].ConstructorArguments.Count == 1 && attrs[i].ConstructorArguments[0].Value is string)
                        {
                            string val = (string)attrs[i].ConstructorArguments[0].Value;
                            if (attrName == "System.Reflection.AssemblyFileVersionAttribute") fileVersion = val;
                            else if (attrName == "System.Reflection.AssemblyInformationalVersionAttribute") informationalVersion = val;
                        }
                    }
                }
                catch (Exception) { }

                AssemblyName[] refs = asm.GetReferencedAssemblies();
                for (int i = 0; i < refs.Length; i++)
                    refAsmNames.Add(refs[i].Name);
                refAsmNames.Sort(StringComparer.OrdinalIgnoreCase);

                string[] res = asm.GetManifestResourceNames();
                for (int i = 0; i < res.Length; i++)
                    resourceNames.Add(res[i]);
                resourceNames.Sort(StringComparer.Ordinal);

                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException rtle)
                {
                    types = rtle.Types;
                }
                if (types != null)
                {
                    for (int i = 0; i < types.Length; i++)
                    {
                        if (types[i] != null && !string.IsNullOrEmpty(types[i].FullName))
                            reflectedTypes.Add(types[i].FullName);
                    }
                }
            }
            catch (Exception ex)
            {
                violations.Add("Reflection load failed: " + ex.Message);
            }

            string peParseError;
            if (!ReadCliTypeTables(peBytes, peTypeDefs, peTypeRefs, out peParseError))
            {
                violations.Add("PE CLI metadata parse failed: " + peParseError);
            }

            // Combine all observed type names (defined + referenced) for forbidden-type checks.
            HashSet<string> allTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (string t in reflectedTypes) allTypes.Add(t);
            foreach (string t in peTypeDefs) allTypes.Add(t);
            foreach (string t in peTypeRefs) allTypes.Add(t);

            foreach (string forbidden in forbidTypes)
            {
                foreach (string t in allTypes)
                {
                    if (t.IndexOf(forbidden, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        violations.Add("Forbidden type match '" + forbidden + "': " + t);
                    }
                }
            }

            // Assembly reference checks
            if (allowRefs.Count > 0)
            {
                HashSet<string> allowed = new HashSet<string>(allowRefs, StringComparer.OrdinalIgnoreCase);
                foreach (string r in refAsmNames)
                {
                    if (!allowed.Contains(r))
                        violations.Add("Disallowed assembly reference: " + r);
                }
            }
            foreach (string forbiddenRef in forbidRefs)
            {
                foreach (string r in refAsmNames)
                {
                    if (r.IndexOf(forbiddenRef, StringComparison.OrdinalIgnoreCase) >= 0)
                        violations.Add("Forbidden assembly reference '" + forbiddenRef + "': " + r);
                }
            }

            // Embedded manifest resource allowlist check
            if (checkExpectedResources)
            {
                HashSet<string> expectedSet = new HashSet<string>(expectedResources, StringComparer.Ordinal);
                HashSet<string> actualSet = new HashSet<string>(resourceNames, StringComparer.Ordinal);
                foreach (string exp in expectedSet)
                {
                    if (!actualSet.Contains(exp))
                        violations.Add("Missing expected resource: " + exp);
                }
                foreach (string act in actualSet)
                {
                    if (!expectedSet.Contains(act))
                        violations.Add("Unexpected embedded resource: " + act);
                }
            }

            if (maxBytes >= 0 && fileBytes > maxBytes)
            {
                violations.Add("Binary size " + fileBytes + " bytes exceeds max " + maxBytes + " bytes");
            }

            if (!string.IsNullOrEmpty(expectedVersion))
            {
                string expectedQuad = expectedVersion.Split('.').Length == 3 ? (expectedVersion + ".0") : expectedVersion;
                if (!string.Equals(assemblyVersion, expectedQuad, StringComparison.Ordinal))
                    violations.Add("AssemblyVersion '" + assemblyVersion + "' does not match expected '" + expectedQuad + "'");
                if (!string.Equals(fileVersion, expectedQuad, StringComparison.Ordinal))
                    violations.Add("AssemblyFileVersion '" + fileVersion + "' does not match expected '" + expectedQuad + "'");
                if (!string.Equals(informationalVersion, expectedVersion, StringComparison.Ordinal))
                    violations.Add("AssemblyInformationalVersion '" + informationalVersion + "' does not match expected '" + expectedVersion + "'");
            }

            double ratio = baselineBytes > 0 ? (double)fileBytes / (double)baselineBytes : 0.0;
            bool passed = violations.Count == 0;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"path\": \"" + EscapeJson(fullPath) + "\",");
            sb.AppendLine("  \"bytes\": " + fileBytes + ",");
            if (maxBytes >= 0) sb.AppendLine("  \"maxBytes\": " + maxBytes + ",");
            if (baselineBytes > 0)
            {
                sb.AppendLine("  \"baselineBytes\": " + baselineBytes + ",");
                sb.AppendLine("  \"ratio\": " + ratio.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) + ",");
            }
            sb.AppendLine("  \"assemblyVersion\": \"" + EscapeJson(assemblyVersion) + "\",");
            sb.AppendLine("  \"fileVersion\": \"" + EscapeJson(fileVersion) + "\",");
            sb.AppendLine("  \"informationalVersion\": \"" + EscapeJson(informationalVersion) + "\",");
            sb.AppendLine("  \"sha256\": \"" + sha256 + "\",");
            sb.AppendLine("  \"referencedAssemblies\": " + JsonStringArray(refAsmNames) + ",");
            sb.AppendLine("  \"manifestResources\": " + JsonStringArray(resourceNames) + ",");
            sb.AppendLine("  \"definedTypeCount\": " + Math.Max(reflectedTypes.Count, peTypeDefs.Count) + ",");
            sb.AppendLine("  \"typeRefCount\": " + peTypeRefs.Count + ",");
            sb.AppendLine("  \"violations\": " + JsonStringArray(violations) + ",");
            sb.AppendLine("  \"passed\": " + (passed ? "true" : "false"));
            sb.AppendLine("}");
            Console.Write(sb.ToString());

            return passed ? 0 : 1;
        }

        static void PrintUsage()
        {
            Console.WriteLine("Usage: InspectPe.exe <exe-path> [--forbid-type <substr>] [--allow-ref <name>] [--forbid-ref <substr>] [--expected-resources <file-or-csv>] [--expect-resource <name>] [--max-bytes <n>] [--baseline-bytes <n>] [--expected-version <semver>]");
        }

        static void AddCsv(List<string> list, string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string[] parts = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length > 0) list.Add(t);
            }
        }

        static void LoadExpectedResources(string pathOrCsv, List<string> target)
        {
            if (File.Exists(pathOrCsv))
            {
                string[] lines = File.ReadAllLines(pathOrCsv, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    target.Add(Path.GetFileName(line.Replace('\\', '/')));
                }
            }
            else
            {
                AddCsv(target, pathOrCsv);
            }
        }

        static string ComputeSha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        static bool ReadCliTypeTables(byte[] pe, List<string> typeDefs, List<string> typeRefs, out string error)
        {
            error = null;
            try
            {
                if (pe.Length < 0x40 || pe[0] != 'M' || pe[1] != 'Z') { error = "Not an MZ executable"; return false; }
                int peOff = BitConverter.ToInt32(pe, 0x3C);
                if (peOff < 0 || peOff + 24 > pe.Length) { error = "Invalid e_lfanew"; return false; }
                if (pe[peOff] != 'P' || pe[peOff + 1] != 'E' || pe[peOff + 2] != 0 || pe[peOff + 3] != 0)
                {
                    error = "Missing PE signature";
                    return false;
                }
                ushort numSections = BitConverter.ToUInt16(pe, peOff + 6);
                ushort optSize = BitConverter.ToUInt16(pe, peOff + 20);
                int optOff = peOff + 24;
                if (optOff + optSize > pe.Length) { error = "Truncated optional header"; return false; }
                ushort magic = BitConverter.ToUInt16(pe, optOff);
                int cliDirOff = optOff + (magic == 0x20B ? 224 : 208);
                if (cliDirOff + 8 > optOff + optSize) { error = "No CLR data directory"; return false; }
                uint cliRva = BitConverter.ToUInt32(pe, cliDirOff);
                if (cliRva == 0) { error = "Not a managed assembly (CLI RVA is 0)"; return false; }

                SectionHeader[] sections = new SectionHeader[numSections];
                int secOff = optOff + optSize;
                for (int i = 0; i < numSections; i++)
                {
                    int s = secOff + i * 40;
                    sections[i] = new SectionHeader
                    {
                        VirtualSize = BitConverter.ToUInt32(pe, s + 8),
                        VirtualAddress = BitConverter.ToUInt32(pe, s + 12),
                        SizeOfRawData = BitConverter.ToUInt32(pe, s + 16),
                        PointerToRawData = BitConverter.ToUInt32(pe, s + 20)
                    };
                }

                int cliOff = RvaToOffset(sections, cliRva);
                if (cliOff < 0 || cliOff + 16 > pe.Length) { error = "Invalid CLI header offset"; return false; }
                uint metaRva = BitConverter.ToUInt32(pe, cliOff + 8);
                int metaOff = RvaToOffset(sections, metaRva);
                if (metaOff < 0 || metaOff + 16 > pe.Length) { error = "Invalid metadata root offset"; return false; }
                if (BitConverter.ToUInt32(pe, metaOff) != 0x424A5342) { error = "Missing BSJB signature"; return false; }

                int verLen = BitConverter.ToInt32(pe, metaOff + 12);
                int hdrPos = metaOff + 16 + verLen;
                ushort numStreams = BitConverter.ToUInt16(pe, hdrPos + 2);
                int pos = hdrPos + 4;

                int tildeOff = -1;
                int stringsOff = -1, stringsSize = 0;
                for (int i = 0; i < numStreams; i++)
                {
                    uint sRel = BitConverter.ToUInt32(pe, pos);
                    uint sSize = BitConverter.ToUInt32(pe, pos + 4);
                    pos += 8;
                    int nameStart = pos;
                    while (pos < pe.Length && pe[pos] != 0) pos++;
                    string name = Encoding.ASCII.GetString(pe, nameStart, pos - nameStart);
                    pos++; // null terminator
                    while ((pos - metaOff) % 4 != 0) pos++;

                    if (name == "#~" || name == "#-") { tildeOff = metaOff + (int)sRel; }
                    else if (name == "#Strings") { stringsOff = metaOff + (int)sRel; stringsSize = (int)sSize; }
                }
                if (tildeOff < 0 || stringsOff < 0 || tildeOff + 24 > pe.Length)
                {
                    error = "Missing #~ or #Strings metadata stream";
                    return false;
                }

                byte heapSizes = pe[tildeOff + 6];
                int strIdxSize = (heapSizes & 0x01) != 0 ? 4 : 2;
                int guidIdxSize = (heapSizes & 0x02) != 0 ? 4 : 2;
                ulong valid = BitConverter.ToUInt64(pe, tildeOff + 8);

                uint[] rows = new uint[64];
                int cur = tildeOff + 24;
                for (int t = 0; t < 64; t++)
                {
                    if ((valid & (1UL << t)) != 0)
                    {
                        rows[t] = BitConverter.ToUInt32(pe, cur);
                        cur += 4;
                    }
                }

                // Table 0x00: Module (2 + str + guid*3)
                if ((valid & (1UL << 0x00)) != 0)
                {
                    int rowSize = 2 + strIdxSize + guidIdxSize * 3;
                    cur += (int)rows[0x00] * rowSize;
                }

                // Table 0x01: TypeRef (ResolutionScope + TypeName + TypeNamespace)
                int resScopeSize = MaxRows(rows, 0x00, 0x1A, 0x23, 0x01) < (1 << 14) ? 2 : 4;
                if ((valid & (1UL << 0x01)) != 0)
                {
                    for (uint r = 0; r < rows[0x01]; r++)
                    {
                        cur += resScopeSize;
                        int nameIdx = ReadIndex(pe, cur, strIdxSize); cur += strIdxSize;
                        int nsIdx = ReadIndex(pe, cur, strIdxSize); cur += strIdxSize;
                        string typeName = ReadMetaString(pe, stringsOff, stringsSize, nameIdx);
                        string typeNs = ReadMetaString(pe, stringsOff, stringsSize, nsIdx);
                        if (!string.IsNullOrEmpty(typeName))
                            typeRefs.Add(string.IsNullOrEmpty(typeNs) ? typeName : typeNs + "." + typeName);
                    }
                }

                // Table 0x02: TypeDef (Flags[4] + TypeName + TypeNamespace + Extends + FieldList + MethodList)
                int typeDefOrRefSize = MaxRows(rows, 0x02, 0x01, 0x1B) < (1 << 14) ? 2 : 4;
                int fieldIdxSize = rows[0x04] < 65536 ? 2 : 4;
                int methodIdxSize = rows[0x06] < 65536 ? 2 : 4;
                if ((valid & (1UL << 0x02)) != 0)
                {
                    for (uint r = 0; r < rows[0x02]; r++)
                    {
                        cur += 4;
                        int nameIdx = ReadIndex(pe, cur, strIdxSize); cur += strIdxSize;
                        int nsIdx = ReadIndex(pe, cur, strIdxSize); cur += strIdxSize;
                        cur += typeDefOrRefSize + fieldIdxSize + methodIdxSize;
                        string typeName = ReadMetaString(pe, stringsOff, stringsSize, nameIdx);
                        string typeNs = ReadMetaString(pe, stringsOff, stringsSize, nsIdx);
                        if (!string.IsNullOrEmpty(typeName))
                            typeDefs.Add(string.IsNullOrEmpty(typeNs) ? typeName : typeNs + "." + typeName);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        static int RvaToOffset(SectionHeader[] sections, uint rva)
        {
            for (int i = 0; i < sections.Length; i++)
            {
                uint start = sections[i].VirtualAddress;
                uint size = Math.Max(sections[i].VirtualSize, sections[i].SizeOfRawData);
                if (rva >= start && rva < start + size)
                    return (int)(sections[i].PointerToRawData + (rva - start));
            }
            return -1;
        }

        static uint MaxRows(uint[] rows, params int[] tables)
        {
            uint m = 0;
            for (int i = 0; i < tables.Length; i++)
                if (rows[tables[i]] > m) m = rows[tables[i]];
            return m;
        }

        static int ReadIndex(byte[] buf, int offset, int size)
        {
            return size == 4 ? BitConverter.ToInt32(buf, offset) : BitConverter.ToUInt16(buf, offset);
        }

        static string ReadMetaString(byte[] pe, int stringsOff, int stringsSize, int idx)
        {
            if (idx <= 0 || idx >= stringsSize) return "";
            int start = stringsOff + idx;
            int end = start;
            int limit = Math.Min(pe.Length, stringsOff + stringsSize);
            while (end < limit && pe[end] != 0) end++;
            return Encoding.UTF8.GetString(pe, start, end - start);
        }

        static string JsonStringArray(List<string> items)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("\"").Append(EscapeJson(items[i])).Append("\"");
            }
            sb.Append("]");
            return sb.ToString();
        }

        static string EscapeJson(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
