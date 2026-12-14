using System;
using AdvancedK9.Integration;
using Rage;

namespace YourCalloutPack
{
    // A helper for your existing Callout class, not a complete registered callout.
    // Invoke its methods on a game fiber. Keep the same instance for the callout lifetime.
    public sealed class CalloutIntegration : IDisposable
    {
        private readonly K9Client client;
        private readonly CalloutDirectory directory;
        private readonly CalloutDetails details;
        private string pending;
        private bool ending;
        private uint nextRefresh;

        public string ContextId => details.ContextId;
        public CalloutIntegration(string gameDirectory, Vector3 scene)
        {
            client = new K9Client(gameDirectory);
            directory = new CalloutDirectory(gameDirectory);
            details = new CalloutDetails {
                ContextId = "YourCalloutPack:" + Guid.NewGuid().ToString("N"), OwnerPlugin = "YourCalloutPack",
                Name = "Missing person", Type = "MissingPerson", Stage = CalloutStage.Accepted,
                Briefing = "Reporter supplied clothing for a K9 search.", Location = "Replace with the reported street/area",
                Jurisdiction = "Replace with the scene's jurisdiction", X = scene.X, Y = scene.Y, Z = scene.Z,
                SuspectDescription = "Missing adult, grey jacket", ArmedStatus = "Unknown",
                VehicleDescription = "None reported", LastKnownDirection = "Northbound on the trail",
                ScentSource = "Reporter-supplied clothing"
            };
            string reason;
            if (!directory.TryPublish(details, out reason)) Game.LogTrivial("YourCalloutPack metadata: " + reason);
        }

        // Call from your Callout.Process(), including while waiting for command acknowledgements.
        public void Process()
        {
            if (pending != null)
            {
                K9Acknowledgement result = client.Poll(pending);
                if (result.Status != RequestStatus.Pending)
                {
                    Game.LogTrivial("YourCalloutPack K9 acknowledgement: " + result.Status + " — " + result.Detail);
                    pending = null;
                }
            }
            if (!ending && Game.GameTime >= nextRefresh)
            {
                nextRefresh = Game.GameTime + 2000;
                string reason;
                if (!directory.TryPublish(details, out reason)) Game.LogTrivial("YourCalloutPack metadata: " + reason);
            }
        }

        // Register after the handler discovers the scent article, not automatically on acceptance.
        // The player can then choose COLLECT SCENT / TRACK. No dog is spawned by this helper.
        public bool AssignScent(Ped subject, Vector3 articlePosition)
        {
            if (ending || pending != null || subject == null || !subject.Exists() || subject.IsDead) return false;
            int handle;
            if (!TryHandle(subject, out handle)) return false;
            Vector3 target = subject.Position;
            string reason, id;
            bool sent = client.TrySend(new K9Request {
                Command = K9Command.AssignScent, ContextId = details.ContextId, TargetHandle = handle,
                X = articlePosition.X, Y = articlePosition.Y, Z = articlePosition.Z,
                TargetX = target.X, TargetY = target.Y, TargetZ = target.Z
            }, out id, out reason);
            if (sent) pending = id; else Game.LogTrivial("YourCalloutPack K9 unavailable: " + reason);
            return sent;
        }

        // Optional handler-authorized action. Revalidate subject identity and legality yourself.
        public bool Apprehend(Ped suspect)
        {
            if (ending || pending != null || suspect == null || !suspect.Exists() || suspect.IsDead) return false;
            int handle;
            if (!TryHandle(suspect, out handle)) return false;
            string reason, id;
            bool sent = client.TrySend(new K9Request { Command = K9Command.Apprehend,
                ContextId = details.ContextId, TargetHandle = handle }, out id, out reason);
            if (sent) pending = id; else Game.LogTrivial("YourCalloutPack K9 unavailable: " + reason);
            return sent;
        }

        // Read shared incident details, e.g. to brief your dispatcher or AI dialogue provider.
        public CalloutDetails[] ReadOtherCallouts() => directory.GetActive();

        // Only publishes completion. Does not recall the K9, delete patients, clear pursuits or cancel commands.
        public void End(bool completed)
        {
            if (ending) return;
            ending = true; details.Stage = completed ? CalloutStage.Completed : CalloutStage.Cancelled;
            details.LatestEvent = completed ? "CalloutCompleted" : "CalloutCancelled";
            string reason;
            if (!directory.TryPublish(details, out reason)) Game.LogTrivial("YourCalloutPack metadata close: " + reason);
        }

        public static bool TryHandle(Ped ped, out int handle)
        {
            handle = 0;
            if (ped == null || !ped.Exists()) return false;
            string text = ped.Handle.ToString();
            if (!int.TryParse(text, out handle))
                int.TryParse(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.Substring(2) : text,
                    System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out handle);
            return handle > 0;
        }
        public void Dispose() { End(false); client.Dispose(); }
    }
}
