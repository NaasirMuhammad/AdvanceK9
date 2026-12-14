using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AdvancedK9.Integration
{
    public enum CalloutStage { Offered, Accepted, Active, Completed, Cancelled }

    /// <summary>Information intentionally shared by a cooperating callout. Unknown facts stay unknown.</summary>
    public sealed class CalloutDetails
    {
        public string ContextId { get; set; } = "";
        public string OwnerPlugin { get; set; } = "";
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public string Variant { get; set; } = "";
        public CalloutStage Stage { get; set; } = CalloutStage.Active;
        public string Briefing { get; set; } = "";
        public string Location { get; set; } = "";
        public string Jurisdiction { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public string SuspectDescription { get; set; } = "Unknown";
        public string VehicleDescription { get; set; } = "Unknown";
        public string ArmedStatus { get; set; } = "Unknown";
        public string LastKnownDirection { get; set; } = "Unknown";
        public string ScentSource { get; set; } = "";
        public string LatestEvent { get; set; } = "";
        public string MedicalStatus { get; set; } = "Unknown";
        public string CustodyStatus { get; set; } = "Unknown";
        public string TransportStatus { get; set; } = "Unknown";
        public DateTime UpdatedUtc { get; internal set; }
    }

    /// <summary>Shared callout metadata only. This never assigns gameplay tasks or changes custody.</summary>
    public sealed class CalloutDirectory
    {
        private readonly string directory;
        private readonly string publisher = Guid.NewGuid().ToString("N");
        public const int ProtocolVersion = 1;
        public const int LeaseSeconds = 15;

        public CalloutDirectory(string gameDirectory)
        {
            if (string.IsNullOrWhiteSpace(gameDirectory) || !Path.IsPathRooted(gameDirectory))
                throw new ArgumentException("Use the absolute GTA V directory.", nameof(gameDirectory));
            directory = Path.Combine(Path.GetFullPath(gameDirectory), "Plugins", "LSPDFR", "AdvancedK9", "PublicCallouts");
        }

        /// <summary>Publish or refresh your unique callout context every two seconds, and on transitions.</summary>
        public bool TryPublish(CalloutDetails details, out string reason)
        {
            reason = "";
            if (details == null || string.IsNullOrWhiteSpace(details.ContextId) || details.ContextId.Length > 128 ||
                string.IsNullOrWhiteSpace(details.OwnerPlugin) || string.IsNullOrWhiteSpace(details.Name) ||
                !Enum.IsDefined(typeof(CalloutStage), details.Stage) || !Finite(details.X) || !Finite(details.Y) || !Finite(details.Z))
            { reason = "A unique context, owner, name, valid stage and finite scene position are required."; return false; }
            string temp = null;
            try
            {
                Directory.CreateDirectory(directory);
                string path = PathFor(details.ContextId);
                if (File.Exists(path))
                {
                    var existing = Read(path);
                    // Do not silently take over another publisher's context, even after its lease expires.
                    if (Get(existing, "Publisher") != publisher)
                    { reason = "Context belongs to another publisher. Use a new unique context ID."; return false; }
                }
                var values = new Dictionary<string, string> {
                    {"Protocol", "1"}, {"Publisher", publisher}, {"ContextId", details.ContextId},
                    {"UpdatedUtcTicks", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)}
                };
                foreach (var property in typeof(CalloutDetails).GetProperties())
                {
                    if (property.Name == "UpdatedUtc" || property.Name == "ContextId") continue;
                    string value = Convert.ToString(property.GetValue(details, null), CultureInfo.InvariantCulture) ?? "";
                    if (value.Length > 4096) { reason = "Callout field exceeds 4096 characters."; return false; }
                    values[property.Name] = value;
                }
                string[] lines = values.Select(v => v.Key + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(v.Value))).ToArray();
                if (Encoding.UTF8.GetByteCount(string.Join("\n", lines)) > 65500)
                { reason = "Callout details exceed the message limit."; return false; }
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllLines(temp, lines);
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                details.UpdatedUtc = DateTime.UtcNow;
                return true;
            }
            catch (IOException) { reason = "Callout details are busy or unavailable."; return false; }
            catch (UnauthorizedAccessException) { reason = "Cannot access the callout directory."; return false; }
            catch (FormatException) { reason = "Existing callout metadata is malformed."; return false; }
            finally { if (temp != null) { try { if (File.Exists(temp)) File.Delete(temp); } catch { } } }
        }

        /// <summary>Read one context. Terminal updates remain readable for 15 seconds after publication.</summary>
        public bool TryGet(string contextId, out CalloutDetails details)
        {
            details = null;
            if (string.IsNullOrWhiteSpace(contextId) || contextId.Length > 128) return false;
            try { return TryRead(PathFor(contextId), contextId, out details); } catch { return false; }
        }

        /// <summary>Lists up to 64 fresh offered/accepted/active contexts. Does not imply one globally active callout.</summary>
        public CalloutDetails[] GetActive()
        {
            try
            {
                var result = new List<CalloutDetails>();
                foreach (string path in Directory.EnumerateFiles(directory, "*.state")
                    .Select(p => new FileInfo(p)).OrderByDescending(p => p.LastWriteTimeUtc).Take(256).Select(p => p.FullName))
                {
                    CalloutDetails item;
                    if (TryRead(path, null, out item) && item.Stage != CalloutStage.Completed && item.Stage != CalloutStage.Cancelled)
                        result.Add(item);
                    if (result.Count == 64) break;
                }
                return result.OrderByDescending(c => c.UpdatedUtc).ToArray();
            }
            catch { return new CalloutDetails[0]; }
        }

        private bool TryRead(string path, string expectedContext, out CalloutDetails details)
        {
            details = null;
            try
            {
                var values = Read(path); long ticks;
                string context = Get(values, "ContextId");
                if (Get(values, "Protocol") != "1" || string.IsNullOrWhiteSpace(context) || context.Length > 128 ||
                    (expectedContext != null && context != expectedContext) || Path.GetFileName(path) != Path.GetFileName(PathFor(context)) ||
                    !long.TryParse(Get(values, "UpdatedUtcTicks"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) return false;
                long age = DateTime.UtcNow.Ticks - ticks;
                if (ticks <= 0 || age < 0 || age > TimeSpan.FromSeconds(LeaseSeconds).Ticks) return false;
                var result = new CalloutDetails();
                foreach (var property in typeof(CalloutDetails).GetProperties())
                {
                    if (property.Name == "UpdatedUtc") continue;
                    string value = Get(values, property.Name);
                    if (property.PropertyType == typeof(string)) property.SetValue(result, value, null);
                    else if (property.PropertyType == typeof(float))
                    {
                        float coordinate;
                        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate) || !Finite(coordinate)) return false;
                        property.SetValue(result, coordinate, null);
                    }
                    else
                    {
                        CalloutStage stage;
                        if (!Enum.TryParse(value, out stage) || !Enum.IsDefined(typeof(CalloutStage), stage)) return false;
                        property.SetValue(result, stage, null);
                    }
                }
                if (string.IsNullOrWhiteSpace(result.OwnerPlugin) || string.IsNullOrWhiteSpace(result.Name)) return false;
                result.UpdatedUtc = new DateTime(ticks, DateTimeKind.Utc); details = result; return true;
            }
            catch { return false; }
        }

        private string PathFor(string context)
        {
            using (var sha = SHA256.Create()) return Path.Combine(directory,
                BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(context))).Replace("-", "").ToLowerInvariant() + ".state");
        }
        private static Dictionary<string, string> Read(string path)
        {
            if (new FileInfo(path).Length > 65536) throw new IOException("Oversized callout details.");
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                int split = line.IndexOf('=');
                if (split > 0) result[line.Substring(0, split)] = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(split + 1)));
            }
            return result;
        }
        private static string Get(IDictionary<string, string> values, string key) { string value; return values.TryGetValue(key, out value) ? value : ""; }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
