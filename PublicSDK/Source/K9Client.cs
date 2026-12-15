using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AdvancedK9.Integration
{
    /// <summary>Optional, dependency-free client for the installed AdvancedK9 v0.24.2 host.</summary>
    public sealed class K9Client : IDisposable
    {
        public const int ProtocolVersion = 1;
        public const string MinimumHostVersion = "0.24.2";
        private readonly string root;
        public K9SearchResults SearchResults { get; private set; }
        private FileStream gate;
        private string pending;
        private DateTime deadline;
        private bool disposed;

        /// <param name="gameDirectory">Absolute GTA V directory containing GTA5.exe.</param>
        public K9Client(string gameDirectory)
        {
            if (string.IsNullOrWhiteSpace(gameDirectory) || !Path.IsPathRooted(gameDirectory))
                throw new ArgumentException("Use the absolute GTA V directory.", nameof(gameDirectory));
            root = Path.Combine(Path.GetFullPath(gameDirectory), "Plugins", "LSPDFR", "AdvancedK9");
            SearchResults = new K9SearchResults(gameDirectory);
        }

        /// <summary>Reads a protocol-1 snapshot no older than five seconds. No files are created.</summary>
        public bool TryGetSnapshot(out K9Snapshot snapshot)
        {
            snapshot = null;
            if (disposed) return false;
            try
            {
                var v = ReadValues(Path.Combine(root, "AdvancedK9Api.state"));
                long ticks = Long(v, "UpdatedUtcTicks");
                if (Int(v, "Protocol") != ProtocolVersion || !Fresh(ticks)) return false;
                snapshot = new K9Snapshot {
                    UpdatedUtc = new DateTime(ticks, DateTimeKind.Utc), OnDuty = Bool(v, "OnDuty"),
                    Deployed = Bool(v, "Deployed"), Name = Get(v, "K9Name"), State = Get(v, "State"),
                    DogHandle = Int(v, "DogHandle"), HandlerHandle = Int(v, "HandlerHandle"),
                    Health = Int(v, "Health"), Stamina = Int(v, "Stamina"), Trust = Int(v, "Trust"),
                    TrainingLevel = Int(v, "TrainingLevel"), Certifications = Get(v, "Certifications"),
                    ActiveContextId = Get(v, "ActiveContextId")
                };
                return true;
            }
            catch { return false; }
        }

        /// <summary>Publishes one command without overwriting a pending SDK/legacy request.</summary>
        /// <remarks>Poll the returned request ID until acknowledged or timed out. Never auto-retry gameplay actions.</remarks>
        public bool TrySend(K9Request request, out string requestId, out string reason)
        {
            requestId = ""; reason = "";
            if (disposed) { reason = "Client is disposed."; return false; }
            if (pending != null) { reason = "This client has a pending request; poll it first."; return false; }
            if (request == null || !Enum.IsDefined(typeof(K9Command), request.Command))
            { reason = "Unsupported command."; return false; }
            if (string.IsNullOrWhiteSpace(request.ContextId) || request.ContextId.Length > 128 ||
                (request.Details ?? "").Length > 2048 || request.TargetHandle < 0 ||
                !Finite(request.X) || !Finite(request.Y) || !Finite(request.Z) ||
                !Finite(request.TargetX) || !Finite(request.TargetY) || !Finite(request.TargetZ))
            { reason = "Invalid context, target, details or coordinates."; return false; }
            if ((request.Command == K9Command.Apprehend || request.Command == K9Command.AssignScent ||
                 request.Command == K9Command.CollectScent || request.Command == K9Command.Track) && request.TargetHandle <= 0)
            { reason = "This command requires a live suspect ped handle."; return false; }
            K9Snapshot snapshot;
            if (!TryGetSnapshot(out snapshot) || !snapshot.OnDuty || !snapshot.Deployed || snapshot.DogHandle <= 0)
            { reason = "AdvancedK9 is unavailable, off duty or has no deployed K9."; return false; }
            string temp = null;
            try
            {
                // Exclusive file handle works across plugin AppDomains and does not bind to a fiber thread.
                gate = new FileStream(Path.Combine(root, "AdvancedK9PublicSDK.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                string path = Path.Combine(root, "AdvancedK9Api.request");
                if (File.Exists(path)) { ReleaseGate(); reason = "AdvancedK9 command mailbox is busy."; return false; }
                string id = Guid.NewGuid().ToString("N");
                string details = request.Details ?? "";
                CalloutDetails callout;
                if (request.Command == K9Command.AssignScent && details.Length == 0 &&
                    new CalloutDirectory(Path.GetFullPath(Path.Combine(root, "..", "..", ".."))).TryGet(request.ContextId, out callout) &&
                    callout.Stage != CalloutStage.Completed && callout.Stage != CalloutStage.Cancelled)
                {
                    details = callout.Name + ": " + callout.Briefing;
                    if (details.Length > 2048) details = details.Substring(0, 2048);
                }
                DateTime createdUtc = DateTime.UtcNow;
                var fields = new Dictionary<string, object> {
                    {"Protocol", ProtocolVersion}, {"RequestId", id}, {"CreatedUtcTicks", createdUtc.Ticks},
                    {"Command", request.Command.ToString()}, {"ContextId", request.ContextId},
                    {"TargetHandle", request.TargetHandle}, {"TargetType", request.TargetHandle > 0 ? "Ped" : ""},
                    {"X", request.X}, {"Y", request.Y}, {"Z", request.Z},
                    {"TargetX", request.TargetX}, {"TargetY", request.TargetY}, {"TargetZ", request.TargetZ},
                    {"Details", details}
                };
                var lines = new List<string>();
                foreach (var f in fields) lines.Add(f.Key + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(
                    Convert.ToString(f.Value, CultureInfo.InvariantCulture) ?? "")));
                temp = path + "." + id + ".tmp";
                File.WriteAllLines(temp, lines);
                File.Move(temp, path); // Do not overwrite a competing legacy writer.
                pending = id; deadline = createdUtc.AddSeconds(30); requestId = id;
                return true;
            }
            catch (IOException) { reason = "Another integration is busy, or the mailbox is unavailable."; }
            catch (UnauthorizedAccessException) { reason = "Cannot access the AdvancedK9 mailbox."; }
            finally
            {
                if (pending == null) ReleaseGate();
                if (temp != null) { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
            }
            return false;
        }

        /// <summary>Poll at 100–250 ms intervals on a game fiber. Acknowledged does not mean the dog finished.</summary>
        public K9Acknowledgement Poll(string requestId)
        {
            if (disposed) throw new ObjectDisposedException(nameof(K9Client));
            if (pending == null || !string.Equals(pending, requestId, StringComparison.Ordinal))
                throw new ArgumentException("Poll this client's current request ID.", nameof(requestId));
            try
            {
                var v = ReadValues(Path.Combine(root, "AdvancedK9Api.result"));
                long ticks = Long(v, "CompletedUtcTicks");
                if (Int(v, "Protocol") == ProtocolVersion && Get(v, "RequestId") == pending &&
                    ticks >= deadline.AddSeconds(-30).Ticks && ticks <= DateTime.UtcNow.Ticks)
                {
                    var result = new K9Acknowledgement { RequestId = pending,
                        Status = Bool(v, "Accepted") ? RequestStatus.Acknowledged : RequestStatus.Rejected,
                        Detail = Get(v, "Detail") };
                    pending = null; ReleaseGate(); return result;
                }
            }
            catch { /* Missing, partially written and unrelated responses remain pending. */ }
            if (DateTime.UtcNow >= deadline)
            {
                var result = new K9Acknowledgement { RequestId = pending, Status = RequestStatus.TimedOut,
                    Detail = "No matching acknowledgement. Outcome is unknown; do not automatically resend." };
                pending = null; ReleaseGate(); return result;
            }
            return new K9Acknowledgement { RequestId = pending, Status = RequestStatus.Pending, Detail = "" };
        }

        /// <summary>Read-only custody lease for an exact live entity lifetime. Never publishes or claims custody.</summary>
        public bool TryGetSuspectLease(int handle, uint model, long address, out SuspectLease lease)
        {
            lease = null;
            if (disposed || handle <= 0 || address == 0) return false;
            try
            {
                string path = Path.Combine(root, "SuspectControl", handle.ToString(CultureInfo.InvariantCulture) + ".state");
                if (new FileInfo(path).Length > 65536) return false;
                string[] lines = File.ReadAllLines(path);
                int h; uint m; long a, ticks; SuspectPhase phase;
                if (lines.Length < 6 || !int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out h) ||
                    !uint.TryParse(lines[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m) ||
                    !long.TryParse(lines[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out a) ||
                    !long.TryParse(lines[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) ||
                    !Enum.TryParse(lines[4], out phase) || !Enum.IsDefined(typeof(SuspectPhase), phase) ||
                    h != handle || m != model || a != address || !Fresh(ticks)) return false;
                lease = new SuspectLease { Handle = h, Model = m, Address = a,
                    UpdatedUtc = new DateTime(ticks, DateTimeKind.Utc), Phase = phase, Episode = lines[5] };
                return true;
            }
            catch { return false; }
        }

        private static bool Fresh(long ticks)
        {
            long age = DateTime.UtcNow.Ticks - ticks;
            return ticks > 0 && age >= 0 && age <= TimeSpan.FromSeconds(5).Ticks;
        }
        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        private static Dictionary<string, string> ReadValues(string path)
        {
            if (new FileInfo(path).Length > 65536) throw new IOException("Oversized API message.");
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(path))
            {
                int split = line.IndexOf('=');
                if (split > 0) values[line.Substring(0, split)] = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(split + 1)));
            }
            return values;
        }
        private static string Get(IDictionary<string, string> v, string k) { string s; return v.TryGetValue(k, out s) ? s : ""; }
        private static int Int(IDictionary<string, string> v, string k) { int n; return int.TryParse(Get(v,k), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0; }
        private static long Long(IDictionary<string, string> v, string k) { long n; return long.TryParse(Get(v,k), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0; }
        private static bool Bool(IDictionary<string, string> v, string k) { bool b; return bool.TryParse(Get(v,k), out b) && b; }
        private void ReleaseGate() { if (gate != null) { gate.Dispose(); gate = null; } }
        /// <summary>Releases this client's SDK lock. Does not cancel a submitted gameplay command.</summary>
        public void Dispose() { if (disposed) return; disposed = true; ReleaseGate(); }
    }
}
