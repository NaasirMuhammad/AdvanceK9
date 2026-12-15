# AdvancedK9 Public Callout API — SDK 1.1.0

By **mtennekten**. For GTA V single-player, RAGE Plugin Hook and LSPDFR integrations.

This is a standalone integration client. It does **not** include the AdvancedK9 gameplay source, callout implementation source, dog models, props, textures, private settings or credentials. It does not grant permission to redistribute or modify the full mod.

## Requirements and compatibility

- Installed AdvancedK9 **v0.24.2 or later** for K9 status, commands and suspect custody reads.
- .NET Framework **4.8**, C# 7.3 or later. No Rage/LSPDFR assembly reference is required by the client itself.
- Callout details are available from cooperating mods that publish them with this SDK. The current built-in v0.24.2 callouts do not yet publish this new metadata directory; automatic export from them is not included in SDK 1.1.0.
- This SDK uses the existing protocol-1 file bridge so it works across isolated plugin AppDomains. It does not use a static in-process event bus or call private mod methods.
- Two versioned contracts exist: K9 command/snapshot protocol 1 and shared callout-details protocol 1. Metadata version is independent of the full mod's release number.

## Package contents

| Folder | Contents |
| --- | --- |
| `lib/net48` | Compiled `AdvancedK9.CalloutAPI.dll` and XML IntelliSense documentation |
| `Source` | Client-only integration source and build project |
| `Examples` | Buildable RPH helper examples for an existing callout/plugin |
| `Docs` | API reference and cooperation guide |

No full mod assemblies, assets, host test fixtures or private gameplay source are in this SDK ZIP. No runtime update is required for the supported v0.24.2 command/status/custody features.

## Add to your project

**Recommended for optional integration:** include the four client `.cs` files from `Source` in your own plugin project, keeping the namespace unchanged. Then your plugin can start even if AdvancedK9 is not installed, and you do not need another runtime DLL. Do not also reference the compiled client DLL in the same project.

Alternatively, reference `lib/net48/AdvancedK9.CalloutAPI.dll` with Copy Local enabled. Distribute that dependency in the **GTA V root**, alongside root runtime dependencies. Do not place it in `Plugins` or `Plugins/LSPDFR`, where plugin scanners may try to execute it. Use normal dependency loading or register your dependency resolver before code referencing this assembly is JIT-compiled. Do not require `AdvancedK9.dll` or the mod's private `AdvancedK9.API.dll` as a reference.

Examples target .NET 4.8 and can be compiled with:

```powershell
dotnet build Source/AdvancedK9.CalloutAPI.csproj -c Release
dotnet build Examples/Examples.csproj -c Release
```

The examples are helper classes, not complete registered callouts and not standalone plugins.

## Read K9 status

```csharp
using AdvancedK9.Integration;

var k9 = new K9Client(gameDirectory); // absolute GTA V folder
K9Snapshot status;
if (k9.TryGetSnapshot(out status) && status.OnDuty && status.Deployed)
{
    // status.Name is the selected dog's name; do not hardcode Rex.
    // status.State is an observation, not an action-completion event.
}
```

Use a persistent client per integration/callout. Read or poll on a game fiber about every 100–250 ms; never busy-loop or block a game thread. The core publishes snapshots roughly every 500 ms; state older than five seconds is rejected.

## Publish and get callout details

```csharp
var incidents = new CalloutDirectory(gameDirectory);
var incident = new CalloutDetails {
    ContextId = "MyCallouts:" + System.Guid.NewGuid().ToString("N"),
    OwnerPlugin = "MyCallouts", Name = "Missing person", Type = "MissingPerson",
    Stage = CalloutStage.Accepted, Briefing = "Clothing preserved for K9 scent collection.",
    Location = "Reported trailhead", Jurisdiction = "County patrol",
    X = sceneX, Y = sceneY, Z = sceneZ,
    SuspectDescription = "Missing adult, grey jacket",
    VehicleDescription = "None reported", ArmedStatus = "Unknown",
    LastKnownDirection = "Northbound", ScentSource = "Reporter-supplied clothing"
};
string reason;
incidents.TryPublish(incident, out reason);

// Keep this same directory instance and refresh your record every two seconds.
// Also refresh whenever the briefing, stage or known facts change.
CalloutDetails sameIncident;
incidents.TryGet(incident.ContextId, out sameIncident);
CalloutDetails[] sharedIncidents = incidents.GetActive();
```

Pass the **same ContextId** in subsequent K9 requests. Records include briefing, scene location, jurisdiction, reported suspect/vehicle descriptions, armed status, last-known direction, scent source, latest event and medical/custody/transport status. Fields are supplied observations, not independent confirmation of what happened in-game.

On end, set `Stage` to `Completed` or `Cancelled` and publish once. This removes it from `GetActive`; the final record stays readable by ID until its 15-second lease expires. If the publisher stops, stale details disappear automatically. A new callout gets a new ID. Multiple contexts can coexist; never guess that the first returned record is your callout.

This is a cooperative contract: it cannot extract details from an unrelated mod that does not publish them. Publish only information intentionally shared by the callout; do not export hidden target positions or invent unknown details. Publishing metadata does not spawn a K9, start tracking or submit an MDT report.

## Send a command and poll its acknowledgement

```csharp
string requestId, reason;
bool sent = k9.TrySend(new K9Request {
    Command = K9Command.Sit, ContextId = incident.ContextId
}, out requestId, out reason);

// Later, on each scheduled update, if sent:
K9Acknowledgement response = k9.Poll(requestId);
// Pending: keep polling this ID.
// Acknowledged/Rejected/TimedOut: stop polling this ID.
```

`TrySend == true` means a request was submitted. `Acknowledged` means the host returned its positive acknowledgement; it is **not proof that an animation, search, bite or EMS treatment completed**. The core retains player-command priority and normal gameplay checks. Host acknowledgements are coarse and may follow an early/no-op command path. Handle gameplay outcome separately.

Calls are not automatically retried. A 30-second timeout means the outcome is unknown, not cancelled. `Dispose()` releases the SDK lock but cannot cancel an already submitted action. Keep polling outstanding requests to a terminal status before normal disposal when possible. Unloading a plugin must not trigger a duplicate command.

SDK clients cooperate through a shared exclusive file lock. They refuse to overwrite an existing request. The legacy bridge has one request/result slot; older integrations that write directly can still conflict. Do not describe this host as a fully concurrent command queue. Context IDs associate details with requests; they are not exclusive gameplay ownership tokens.

## Scent collection and apprehension

See `Examples/CalloutIntegration.cs`. `AssignScent` requires the current suspect ped handle, the scent article position (`X/Y/Z`), and the subject's current position (`TargetX/Y/Z`). When its Details field is empty, the SDK supplies that context's published callout name/briefing to the existing core scent channel. Assignment registers a source; the handler still chooses when to collect/track.

Use `Apprehend` only after the handler authorizes it. Revalidate the ped's existence, identity, life state, cop/civilian status and your callout's eligibility immediately before submission. The v0.24.2 host resolves command targets by handle; it cannot guarantee against handle reuse between submission and consumption. Do not send against deleted or replaced entities. Do not repeatedly reissue apprehension from `Process()`.

## Avoid callout task conflicts

See `Docs/COOPERATION.md` and `Examples/SuspectTaskGuard.cs`. Read the exact suspect's custody lease before assigning flee/combat/pose tasks, deleting a ped, restoring a pursuit or spawning competing EMS. Match handle **and** model **and** captured entity address. Never dereference the address. The read-only API cannot acquire or change custody.

## Actual canine search results

SDK 1.1.0 adds a read-only search-result feed: **Searching, Positive, Negative and Inconclusive**. Install the separate **v0.24.2.1 Search Results core update (Build 899)** to enable it. Results originate in actual canine logic, never command acknowledgements. See **Docs/SEARCH_RESULTS.md** and **Examples/SearchResultsExample.cs** for correlation and polling. The original v0.24.2 host continues to support existing commands/status/custody but cannot publish this new feed.

## Current boundaries

- Search results are polled, not delivered through static cross-plugin callbacks. Completed bite report events, EMS treatment-completed events, direct MDT writes, roster editing and private animation controls are not exposed.
- No automatic universal compatibility with PR, STP, NPCAI, NexusMDT or every callout pack is promised.
- Vehicle handles are not supported as command targets in this SDK: this host's target resolver scans peds. Vehicle searches remain player-directed.
- This SDK cannot prevent a hostile local plugin from overwriting the same files. OwnerPlugin and ContextId are coordination identifiers, not security credentials.

SDK compatibility and metadata tests are automated. Test your finished integration in-game with your own callout and the user's other plugins before advertising it as verified.
