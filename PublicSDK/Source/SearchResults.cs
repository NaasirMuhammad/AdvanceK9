using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AdvancedK9.Integration
{
    public enum K9SearchStatus { Searching, Positive, Negative, Inconclusive }

    /// <summary>An observation published by the core's canine search lifecycle, not a command acknowledgement.</summary>
    public sealed class K9SearchResult
    {
        public string SearchId { get; internal set; }
        public string EventId => SearchId + ":" + Sequence.ToString(CultureInfo.InvariantCulture);
        public int Sequence { get; internal set; }
        public string HostSessionId { get; internal set; }
        public string ContextId { get; internal set; }
        public string RequestId { get; internal set; }
        public string K9Name { get; internal set; }
        public int DogHandle { get; internal set; }
        public string SearchType { get; internal set; }
        public string Specialty { get; internal set; }
        public int TargetHandle { get; internal set; }
        public uint TargetModel { get; internal set; }
        public string TargetType { get; internal set; }
        public K9SearchStatus Status { get; internal set; }
        public bool IsFinal => Status != K9SearchStatus.Searching;
        public string Reason { get; internal set; }
        public string[] DetectedOdors { get; internal set; }
        public string AlertZone { get; internal set; }
        public float X { get; internal set; }
        public float Y { get; internal set; }
        public float Z { get; internal set; }
        public DateTime StartedUtc { get; internal set; }
        public DateTime UpdatedUtc { get; internal set; }
    }

    public sealed class K9SearchPublisher
    {
        public string HostSessionId { get; internal set; }
        public string CoreVersion { get; internal set; }
        public DateTime UpdatedUtc { get; internal set; }
    }

    /// <summary>Read-only search outcomes. Requires the compiled Search Results core update.</summary>
    public sealed class K9SearchResults
    {
        public const int ProtocolVersion = 1;
        public const int RetentionMinutes = 30;
        private readonly string root;
        public K9SearchResults(string gameDirectory)
        {
            if (string.IsNullOrWhiteSpace(gameDirectory) || !Path.IsPathRooted(gameDirectory))
                throw new ArgumentException("Use the absolute GTA V directory.", nameof(gameDirectory));
            root = Path.Combine(Path.GetFullPath(gameDirectory), "Plugins", "LSPDFR", "AdvancedK9", "PublicSearchResults");
        }

        /// <summary>Capability check. A legacy host with command acknowledgements alone returns false.</summary>
        public bool TryGetPublisher(out K9SearchPublisher publisher)
        {
            publisher = null;
            try
            {
                var v = Read(Path.Combine(root, "host.state"));
                long ticks = Long(v, "UpdatedUtcTicks");
                if (Int(v, "Protocol") != 1 || Get(v, "Source") != "AdvancedK9.CanineLogic" ||
                    !Id(Get(v, "HostSessionId")) || !Fresh(ticks, TimeSpan.FromSeconds(5))) return false;
                publisher = new K9SearchPublisher { HostSessionId = Get(v, "HostSessionId"),
                    CoreVersion = Get(v, "CoreVersion"), UpdatedUtc = new DateTime(ticks, DateTimeKind.Utc) };
                return true;
            }
            catch { return false; }
        }

        /// <summary>Read the latest state for an exact search in the currently running core session.</summary>
        public bool TryGetResult(string searchId, out K9SearchResult result)
        {
            result = null; K9SearchPublisher publisher;
            if (!Id(searchId) || !TryGetPublisher(out publisher)) return false;
            return TryRead(Path.Combine(root, "sessions", searchId + ".state"), searchId, publisher.HostSessionId, out result);
        }

        /// <summary>Discover up to 64 recent searches. Filter by context/request and retain the returned SearchId.</summary>
        public K9SearchResult[] GetRecent(string contextId = null, string requestId = null)
        {
            K9SearchPublisher publisher;
            if (!TryGetPublisher(out publisher)) return new K9SearchResult[0];
            try
            {
                var results = new List<K9SearchResult>();
                foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "sessions"), "*.state")
                    .Select(p => new FileInfo(p)).OrderByDescending(p => p.LastWriteTimeUtc).Take(512))
                {
                    K9SearchResult result;
                    string id = Path.GetFileNameWithoutExtension(file.Name);
                    if (TryRead(file.FullName, id, publisher.HostSessionId, out result) &&
                        (contextId == null || result.ContextId == contextId) && (requestId == null || result.RequestId == requestId))
                        results.Add(result);
                    if (results.Count == 64) break;
                }
                return results.OrderByDescending(r => r.StartedUtc).ToArray();
            }
            catch { return new K9SearchResult[0]; }
        }

        /// <summary>Read immutable Searching and terminal records, in order, without missing a fast transition.</summary>
        /// <remarks>Deduplicate EventId when polling. A late subscriber can read both records.</remarks>
        public K9SearchResult[] ReadEvents(string searchId)
        {
            K9SearchPublisher publisher;
            if (!Id(searchId) || !TryGetPublisher(out publisher)) return new K9SearchResult[0];
            var events = new List<K9SearchResult>();
            for (int sequence = 1; sequence <= 2; sequence++)
            {
                K9SearchResult result;
                string path = Path.Combine(root, "events", searchId + "." + sequence.ToString("00", CultureInfo.InvariantCulture) + ".state");
                if (TryRead(path, searchId, publisher.HostSessionId, out result) && result.Sequence == sequence) events.Add(result);
            }
            return events.ToArray();
        }

        private bool TryRead(string path, string searchId, string hostSessionId, out K9SearchResult result)
        {
            result = null;
            if (!Id(searchId)) return false;
            try
            {
                var v = Read(path); K9SearchStatus status; uint model;
                long started = Long(v, "StartedUtcTicks"), updated = Long(v, "UpdatedUtcTicks");
                int sequence = Int(v, "Sequence"); float x, y, z;
                if (Int(v, "Protocol") != 1 || Get(v, "Source") != "AdvancedK9.CanineLogic" ||
                    Get(v, "SearchId") != searchId || Get(v, "HostSessionId") != hostSessionId ||
                    !Enum.TryParse(Get(v, "Status"), out status) || !Enum.IsDefined(typeof(K9SearchStatus), status) || Get(v, "Status") != status.ToString() ||
                    (status == K9SearchStatus.Searching ? sequence != 1 : sequence != 2) ||
                    started <= 0 || started > updated || !Fresh(updated, TimeSpan.FromMinutes(RetentionMinutes)) ||
                    !uint.TryParse(Get(v, "TargetModel"), NumberStyles.Integer, CultureInfo.InvariantCulture, out model) ||
                    !Coordinate(v, "X", out x) || !Coordinate(v, "Y", out y) || !Coordinate(v, "Z", out z)) return false;
                result = new K9SearchResult {
                    SearchId = searchId, HostSessionId = hostSessionId, Sequence = sequence,
                    ContextId = Get(v, "ContextId"), RequestId = Get(v, "RequestId"), K9Name = Get(v, "K9Name"),
                    DogHandle = Int(v, "DogHandle"), SearchType = Get(v, "SearchType"), Specialty = Get(v, "Specialty"),
                    TargetHandle = Int(v, "TargetHandle"), TargetModel = model, TargetType = Get(v, "TargetType"),
                    Status = status, Reason = Get(v, "Reason"), DetectedOdors = Get(v, "DetectedOdors").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries),
                    AlertZone = Get(v, "AlertZone"), X = x, Y = y, Z = z,
                    StartedUtc = new DateTime(started, DateTimeKind.Utc), UpdatedUtc = new DateTime(updated, DateTimeKind.Utc)
                };
                return true;
            }
            catch { return false; }
        }
        private static bool Id(string id) { Guid value; return id != null && id.Length == 32 && Guid.TryParseExact(id, "N", out value); }
        private static bool Fresh(long ticks, TimeSpan lifetime) { long age = DateTime.UtcNow.Ticks - ticks; return ticks > 0 && age >= 0 && age <= lifetime.Ticks; }
        private static bool Coordinate(IDictionary<string,string> values,string key,out float value)
        { return float.TryParse(Get(values,key),NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&!float.IsNaN(value)&&!float.IsInfinity(value); }
        private static Dictionary<string,string> Read(string path)
        {
            if (new FileInfo(path).Length > 65536) throw new IOException("Oversized search message.");
            var values = new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                int split = line.IndexOf('=');
                if (split > 0) values[line.Substring(0,split)] = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(split+1)));
            }
            return values;
        }
        private static string Get(IDictionary<string,string> values,string key) { string value; return values.TryGetValue(key,out value)?value:""; }
        private static long Long(IDictionary<string,string> values,string key) { long value; return long.TryParse(Get(values,key),NumberStyles.Integer,CultureInfo.InvariantCulture,out value)?value:0; }
        private static int Int(IDictionary<string,string> values,string key) { int value; return int.TryParse(Get(values,key),NumberStyles.Integer,CultureInfo.InvariantCulture,out value)?value:0; }
    }
}
