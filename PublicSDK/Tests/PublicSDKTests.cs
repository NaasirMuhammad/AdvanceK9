using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using AdvancedK9.API;
using AdvancedK9.Integration;

static class PublicSDKTests
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    static void Main()
    {
        string original = Directory.GetCurrentDirectory();
        string game = Path.Combine(Path.GetTempPath(), "AK9-PublicSDK-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game); Directory.SetCurrentDirectory(game);
        try
        {
            using (var client = new K9Client(game))
            using (var second = new K9Client(game))
            {
                K9Snapshot s; string id, reason, other;
                var request = new K9Request { Command = K9Command.Sit, ContextId = "test:one" };
                Check(!client.TryGetSnapshot(out s) && !client.TrySend(request, out id, out reason), "Absent core must not enable commands.");
                Check(!Directory.Exists(Path.Combine(game, "Plugins")), "Checking availability must not create a fake host.");
                AdvancedK9ApiHost.Publish(new K9ApiSnapshot { OnDuty = true, Deployed = true, DogHandle = 42, K9Name = "AnyName", State = "Following" });
                Check(client.TryGetSnapshot(out s) && s.Name == "AnyName" && s.DogHandle == 42, "Read actual v0.24.2 host snapshot, independent of dog name.");
                var stale = File.ReadAllText(AdvancedK9Api.SnapshotPath);
                ReplaceValue(AdvancedK9Api.SnapshotPath, "UpdatedUtcTicks", DateTime.UtcNow.AddSeconds(-6).Ticks.ToString());
                Check(!client.TryGetSnapshot(out s), "Reject stale snapshot.");
                File.WriteAllText(AdvancedK9Api.SnapshotPath, stale); ReplaceValue(AdvancedK9Api.SnapshotPath, "Protocol", "99");
                Check(!client.TryGetSnapshot(out s), "Reject unsupported protocol.");
                File.WriteAllText(AdvancedK9Api.SnapshotPath, stale); ReplaceValue(AdvancedK9Api.SnapshotPath, "UpdatedUtcTicks", DateTime.UtcNow.AddMinutes(1).Ticks.ToString());
                Check(!client.TryGetSnapshot(out s), "Reject future-dated host state.");
                File.WriteAllText(AdvancedK9Api.SnapshotPath, stale);
                Check(!client.TrySend(new K9Request { Command = K9Command.Apprehend, ContextId = "test" }, out id, out reason), "Apprehension needs explicit target.");
                Check(!client.TrySend(new K9Request { Command = (K9Command)999, ContextId = "test" }, out id, out reason), "No arbitrary internal command invocation.");
                Check(!client.TrySend(new K9Request { ContextId = "test", X = float.NaN }, out id, out reason), "Reject invalid coordinates.");
                File.WriteAllText(AdvancedK9Api.RequestPath, "legacy-pending");
                Check(!client.TrySend(request, out id, out reason) && File.ReadAllText(AdvancedK9Api.RequestPath) == "legacy-pending", "Do not overwrite legacy pending request.");
                File.Delete(AdvancedK9Api.RequestPath);
                Check(client.TrySend(request, out id, out reason), "Submit SDK command.");
                Check(!second.TrySend(request, out other, out reason), "Serialize different SDK clients across the shared mailbox.");
                K9ApiCommandRequest hostRequest;
                Check(AdvancedK9ApiHost.TryReadCommand(out hostRequest) && hostRequest.RequestId == id && hostRequest.Command == "Sit", "Existing host consumes public SDK request unchanged.");
                Check(!second.TrySend(request, out other, out reason), "Hold SDK lock after host takes request until acknowledgement.");
                AdvancedK9ApiHost.PublishResult("wrong-request", true, "unrelated");
                Check(client.Poll(id).Status == RequestStatus.Pending, "Do not consume another plugin's result.");
                AdvancedK9ApiHost.PublishResult(id, true, "dispatched");
                Check(client.Poll(id).Status == RequestStatus.Acknowledged, "Read real host acknowledgement.");
                Check(second.TrySend(request, out other, out reason), "Release SDK lock after acknowledgement.");
                Check(AdvancedK9ApiHost.TryReadCommand(out hostRequest), "Read second request.");
                AdvancedK9ApiHost.PublishResult(other, false, "host declined");
                Check(second.Poll(other).Status == RequestStatus.Rejected, "Preserve host rejection.");

                var directory = new CalloutDirectory(game);
                var details = new CalloutDetails { ContextId = "test:missing", OwnerPlugin = "TestPack", Name = "Missing person",
                    Briefing = "Clothing preserved — café", Location = "Reported trail", X = 1.25f, Y = -12.5f, Z = 25.75f,
                    SuspectDescription = "Missing adult", ArmedStatus = "Unknown", LastKnownDirection = "North" };
                Check(directory.TryPublish(details, out reason), "Publish external callout details.");
                CalloutDetails read;
                Check(new CalloutDirectory(game).TryGet(details.ContextId, out read) && read.Briefing == details.Briefing && read.X == 1.25f, "Other plugin can read Unicode incident data and exact scene position.");
                Check(!new CalloutDirectory(game).TryPublish(details, out reason), "No accidental takeover by another publisher.");
                Check(directory.GetActive().Length == 1, "Discover active contexts.");
                var previousCulture = CultureInfo.CurrentCulture;
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                request = new K9Request { Command = K9Command.AssignScent, ContextId = details.ContextId, TargetHandle = 123,
                    X = 1.25f, TargetX = -1.75f, TargetY = 5.5f, TargetZ = 2.25f };
                Check(client.TrySend(request, out id, out reason), "Send scent details under non-English culture.");
                Check(AdvancedK9ApiHost.TryReadCommand(out hostRequest) && hostRequest.X == 1.25f && hostRequest.TargetX == -1.75f &&
                    hostRequest.Details.Contains(details.Briefing), "Core receives exact target, invariant coordinates and published callout briefing through existing scent channel.");
                CultureInfo.CurrentCulture = previousCulture;
                AdvancedK9ApiHost.PublishResult(id, true, "registered"); client.Poll(id);
                details.Stage = CalloutStage.Completed;
                Check(directory.TryPublish(details, out reason) && directory.GetActive().Length == 0 && directory.TryGet(details.ContextId, out read) && read.Stage == CalloutStage.Completed,
                    "Terminal metadata is readable but not listed as an active callout.");
                string contextPath = Directory.GetFiles(Path.Combine(game, "Plugins/LSPDFR/AdvancedK9/PublicCallouts"), "*.state").Single();
                ReplaceValue(contextPath, "UpdatedUtcTicks", DateTime.UtcNow.AddSeconds(-16).Ticks.ToString());
                Check(!directory.TryGet(details.ContextId, out read), "Expired callout lease is unavailable.");
                details.ContextId = "../../outside/" + Guid.NewGuid().ToString("N");
                Check(directory.TryPublish(details, out reason) && directory.TryGet(details.ContextId, out read), "Context IDs are hashed, never used as file paths.");
                details.X = float.PositiveInfinity;
                Check(!directory.TryPublish(details, out reason), "Reject infinite scene coordinates.");

                SuspectControlApi.Publish(new SuspectControlLease { Handle = 123, Model = 456, Address = 789, Phase = SuspectControlPhase.Treatment, Episode = "bite-one" });
                SuspectLease lease;
                Check(client.TryGetSuspectLease(123,456,789,out lease) && lease.BlocksCalloutTasks && lease.MedicalOwner, "Read actual core custody lease.");
                Check(!client.TryGetSuspectLease(123,456,790,out lease), "Recycled entity address cannot inherit custody.");
                File.WriteAllText(AdvancedK9Api.SnapshotPath, stale);
                request = new K9Request { Command = K9Command.Follow, ContextId = "test:timeout" };
                Check(client.TrySend(request, out id, out reason), "Submit timeout fixture.");
                Check(AdvancedK9ApiHost.TryReadCommand(out hostRequest), "Host consumes timeout fixture.");
                typeof(K9Client).GetField("deadline", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(client, DateTime.UtcNow.AddSeconds(-1));
                Check(client.Poll(id).Status == RequestStatus.TimedOut, "Timeout reports unknown outcome without sending a duplicate command.");
                Check(!File.Exists(AdvancedK9Api.RequestPath), "Timeout does not retry or recreate the command.");
                Check(second.TrySend(request, out other, out reason), "Timeout releases SDK gate.");
            }
            Console.WriteLine("Public SDK: " + checks + " compatibility, isolation, metadata and lifecycle checks passed.");
        }
        finally { Directory.SetCurrentDirectory(original); Directory.Delete(game, true); }
    }
    static void ReplaceValue(string path, string key, string value)
    {
        string[] lines = File.ReadAllLines(path);
        for (int i=0;i<lines.Length;i++) if (lines[i].StartsWith(key+"=")) lines[i] = key + "=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
        File.WriteAllLines(path, lines);
    }
}
