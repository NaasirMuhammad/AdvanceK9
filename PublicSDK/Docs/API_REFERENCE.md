# API reference — SDK 1.1.0

Namespace: `AdvancedK9.Integration`. Assembly: `AdvancedK9.CalloutAPI`.

## K9Client

| Member | Contract |
| --- | --- |
| `K9Client(string gameDirectory)` | Absolute GTA V directory. Keep one client per integration; use sequentially, not concurrently from multiple threads. |
| `TryGetSnapshot(out K9Snapshot snapshot)` | Fresh protocol-1 status, or false if missing, malformed, stale or unavailable. |
| `TrySend(K9Request request, out string requestId, out string reason)` | Typed request, fresh deployed/on-duty K9 required. Returns false for invalid input, unavailable host or busy mailbox. No gameplay action is submitted on false. |
| `Poll(string requestId)` | Poll only this client's current ID. Returns Pending, Acknowledged, Rejected or TimedOut; after a terminal result, do not poll that ID again. |
| `TryGetSuspectLease(int handle, uint model, long address, out SuspectLease lease)` | Read-only, exact-identity custody observation, expires after five seconds. |
| `Dispose()` | Release SDK resources. Does not cancel the host command or change K9/custody state. |

Client constructors throw for an invalid path. Poll throws for an invalid/currently inactive request ID or disposed client. Operational file failures return false/reason or remain pending until timeout. Do not call the same instance concurrently.

`K9Snapshot`: `UpdatedUtc`, `OnDuty`, `Deployed`, `Name`, `State`, `DogHandle`, `HandlerHandle`, `Health`, `Stamina`, `Trust`, `TrainingLevel`, `Certifications`, `ActiveContextId`. Treat numeric metrics as host values; no normalized unit/range beyond the core's current profile format is promised. Validate entity handles before resolving them. `State` is a string so future states can be added without enum breakage.

`K9Request`: `Command`, required unique `ContextId` (1–128 chars), `TargetHandle`, `X/Y/Z`, `TargetX/TargetY/TargetZ`, `Details` (up to 2048 chars). All coordinates must be finite. Negative handles are rejected. Details are descriptive text, not executable instructions.

| Commands | Target and behavior |
| --- | --- |
| Follow, Heel, Sit, LieDown, Stay, Recall, Bark | Handler-authorized posture/movement. A new handler command may supersede ongoing work. |
| Release | Requests the core's normal bite-release behavior; not deletion or medical clearance. |
| AssignScent | Live suspect handle required; article position and subject position required for reliable scent registration. Does not begin tracking automatically. |
| CollectScent, Track | Live subject handle required by this SDK. Core controls scent, training and tracking behavior. |
| FindTrail | Core trail-reacquisition behavior. Requires an appropriate existing scent/trail state. |
| Apprehend | Explicit live suspect handle required. Caller must validate identity and eligibility. Core still applies gameplay checks. |
| SearchArea, SearchBuilding | Core's handler-relative search behavior; request coordinates do not define a remote search region. |
| RequestMedical | Invokes the core's existing medical request path. Does not identify a patient solely from TargetHandle or guarantee treatment/transport. |
| HandoffArrest | Requests the existing cooperative arrest handoff. Not proof of arrest, cuffs or transport completion. |

No string-command escape hatch is exposed for undocumented internal commands.

## CalloutDirectory

| Member | Contract |
| --- | --- |
| `CalloutDirectory(string gameDirectory)` | Independent metadata reader/publisher. Same absolute game directory as K9Client. |
| `TryPublish(CalloutDetails details, out string reason)` | Publish/refresh your context. Keep the same instance while publishing that context. Does not command the K9. |
| `TryGet(string contextId, out CalloutDetails details)` | Fresh metadata for an exact ID, including terminal records until expiry. |
| `GetActive()` | Up to 64 fresh Offered/Accepted/Active records; parses at most the 256 most recently written files, newest results first. No single global active incident is inferred. |

`CalloutDetails` fields:

| Fields | Meaning |
| --- | --- |
| ContextId, OwnerPlugin, Name, Type, Variant | Identity, publishing mod, display name, scenario type and variant. |
| Stage | Offered, Accepted, Active, Completed or Cancelled. |
| Briefing, LatestEvent | Current known briefing and publisher's latest transition label. |
| Location, Jurisdiction, X, Y, Z | Reported scene/dispatch location, not necessarily the suspect's hidden/current position. |
| SuspectDescription, VehicleDescription | Reported descriptions; free text, not an identity guarantee. |
| ArmedStatus, LastKnownDirection | Reported risk and last-known movement. Preserve unknowns instead of inventing certainty. |
| ScentSource | Published description of the scent article or source. |
| MedicalStatus, CustodyStatus, TransportStatus | Publisher-supplied labels, not verified core completion events. |
| UpdatedUtc | Read-only publication timestamp. |

Refresh at least every two seconds and on transitions; lease is 15 seconds. A fresh terminal record stays readable by ID but is excluded from GetActive. Each instance has its own publisher identity and refuses accidental takeover of another instance's context. On restart create a new context ID. Metadata strings are limited to 4096 chars per field and the entire wire message to approximately 64 KiB.

## SuspectLease

Contains `Handle`, `Model`, `Address`, `UpdatedUtc`, `Episode`, `Phase`, `BlocksCalloutTasks`, `MedicalOwner`.

Phases: Chasing, Bite, MedicalHold, Treatment, AwaitingArrest, HospitalLoading, HospitalTransport, ProviderInteraction, Arresting, Cuffed, Released, Unavailable.

`BlocksCalloutTasks` is false only for Released or Unavailable. `MedicalOwner` covers MedicalHold, Treatment, AwaitingArrest, HospitalLoading and HospitalTransport. These properties describe a fresh core lease; they are not authorization to resume a stale scripted outcome after a lease expires.

## Wire/version notes

The installed mod uses relative `Plugins/LSPDFR/AdvancedK9/AdvancedK9Api.state`, `.request` and `.result` files (each has the `AdvancedK9Api` prefix). SDK callers anchor these under the explicitly supplied game directory. Suspect leases use `SuspectControl/{handle}.state`. Shared incident records use hashed IDs under `PublicCallouts`.

SDK callers should use this library instead of writing those files directly. Commands expire in the host queue after roughly 15 seconds; SDK acknowledgement polling times out after 30 seconds. No persistent callback subscription or automatic retry is provided. Treat unavailable/malformed/future/stale records as unavailable, never as a negative search result.


## Actual search outcomes

`K9Client.SearchResults` exposes a `K9SearchResults` reader. See **SEARCH_RESULTS.md** for the complete Searching/Positive/Negative/Inconclusive contract, capability detection, captured request/context IDs, event polling and the required core update. Command acknowledgements remain separate and never establish a canine outcome.
