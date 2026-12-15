# Actual canine search results — SDK 1.1.0

Requires the **AdvancedK9 v0.24.2.1 Search Results Update (Build 899)**. The original v0.24.2 release and SDK 1.0.0 do not publish these outcomes. Existing command/snapshot/custody integration remains compatible with v0.24.2.

The new core publishes results from its actual canine search branches. Neither `TrySend()` nor a positive command acknowledgement publishes a search result.

| Status | Actual core trigger |
| --- | --- |
| `Searching` | An eligible search enters the canine search routine after certification/target/lockout checks, or a building sweep starts. Queued, refused or merely acknowledged commands do not trigger it. |
| `Positive` | The canine passes the uncertainty check and performs its trained indication, including a silent explosive indication; or a building search dog barks on locating a visible subject. |
| `Negative` | The search completes its no-find branch without a trained-odor indication, or a completed building route locates no subject. This is scoped to that search, not proof that an entire vehicle/building is free of all contraband/people. |
| `Inconclusive` | Inventory cannot be read, the canine response is uncertain, search work is interrupted/cancelled, a target disappears, navigation/work fails before a result, or skipped vehicle search points leave a no-find result without complete coverage. |

The canine's decision is exported, including its existing training/trust/simulation rules. The API does not inspect raw inventory and manufacture a positive, expose inventory item lists or claim laboratory certainty. A positive identifies an indicated odor or located subject; it is not a legal finding or arrest authorization.

## Capability check

```csharp
var results = new K9SearchResults(gameDirectory);
K9SearchPublisher publisher;
bool supported = results.TryGetPublisher(out publisher);
```

False means the search publisher is absent, unsupported, stale or unavailable. It **never** means Negative. The updated core publishes a heartbeat about every 500 ms; freshness expires after five seconds. Existing SDK callers can also use `k9Client.SearchResults`.

## Correlate a submitted search

```csharp
// Submit once using the existing command API, and retain the returned requestId.
// Poll its acknowledgement separately. Then, on scheduled game-fiber updates:
foreach (var search in results.GetRecent(myCalloutContextId, requestId))
{
    foreach (var update in results.ReadEvents(search.SearchId))
    {
        if (!seenEventIds.Add(update.EventId)) continue;
        switch (update.Status)
        {
            case K9SearchStatus.Searching: /* show active search */ break;
            case K9SearchStatus.Positive: /* handle actual indication */ break;
            case K9SearchStatus.Negative: /* handle completed no-find */ break;
            case K9SearchStatus.Inconclusive: /* show uncertainty/interruption */ break;
        }
    }
}
```

`seenEventIds` is your persistent `HashSet<string>` for this subscription. Poll on a game fiber every 100–250 ms; never busy-loop. Do not keep resending search commands while waiting.

`RequestId` is preserved through the core's queued-command worker and captured before the asynchronous search fiber runs. `ContextId` is captured when the search is scheduled. An intervening command cannot retag an older search's result. For player/menu/voice searches, `RequestId` is empty and the active context (if any) is captured. Results without a callout context are still readable.

Use `SearchId` to follow the exact search and `EventId` to deduplicate updates. Do not treat the newest historical Positive from a context as the answer to a new request. A command may be acknowledged but never start because it is superseded or fails a gameplay check; in that case it has no canine outcome. An integration can show its own waiting timeout, but must not relabel that timeout as a core-issued Negative or Inconclusive.

## Read one search or observe player-directed searches

```csharp
K9SearchResult latest;
bool available = results.TryGetResult(searchId, out latest);

// Discover results for a known active callout, including player-directed searches:
K9SearchResult[] searches = results.GetRecent(myCalloutContextId);
// Or discover recent searches across contexts:
K9SearchResult[] all = results.GetRecent();
```

For general/manual subscriptions, record your subscription start time and ignore older `StartedUtc` values unless you intentionally want history. `Examples/SearchResultsExample.cs` demonstrates this. The example is a helper class for an existing plugin, not a registered callout or automatic gameplay controller.

## Public contracts

| Member | Meaning |
| --- | --- |
| `TryGetPublisher(out K9SearchPublisher)` | Fresh result-publisher capability; includes CoreVersion, HostSessionId and UpdatedUtc. |
| `GetRecent(string contextId = null, string requestId = null)` | Up to 64 recent states from the current publisher session, filtered by exact context/request. Parses at most 512 newest session records. |
| `TryGetResult(string searchId, out K9SearchResult)` | Latest status for an exact search in the current core session. |
| `ReadEvents(string searchId)` | Immutable Searching event and, when available, one terminal event. Returns both after a fast completion. Polling again returns the same events; deduplicate EventId. |

`K9SearchResult` fields:

| Fields | Meaning |
| --- | --- |
| SearchId, HostSessionId | Unique search and core-run identities; a restart cannot inherit older results. |
| EventId, Sequence | Stable event ID (`SearchId:1` or `SearchId:2`); start is sequence 1, terminal is sequence 2. |
| ContextId, RequestId | Captured callout context and originating API request, when present. |
| K9Name, DogHandle | Actual selected dog; names are not used as identity keys. Validate handles before any entity resolution. |
| SearchType, Specialty | Vehicle/Area/Building and requested detection specialty; building subject searches use Person. |
| TargetHandle, TargetModel, TargetType | Actual searched entity when known; a building sweep can start without a specific subject. These fields are observations, not permission to task that entity. |
| Status, IsFinal, Reason | Searching or one final Positive/Negative/Inconclusive; Reason is an extensible descriptive code, not an enum to exhaustively switch on. |
| DetectedOdors | Indicated trained odor categories on positive odor searches; empty for nonpositive and person-locate outcomes. No raw inventory is exported. |
| AlertZone, X, Y, Z | Published search/indication location or cleared route reference, not a universal exact evidence location. |
| StartedUtc, UpdatedUtc | Original start and this observation's UTC timestamp. |

Exactly one final status can be recorded per started search. Late callbacks cannot replace a terminal result. New handler commands, dismissal, going off duty and orderly unload close an unfinished search as Inconclusive. An abrupt game/plugin crash cannot publish an orderly terminal event: once the heartbeat expires, readers return unavailable and must not infer a result.

Records are retained for approximately **30 minutes** and read only while the publisher's current host-session heartbeat is fresh. Updates remain poll-based across RPH AppDomains; this is not a static C# event bus. There is no public SDK result-writing method. Cooperating local plugins are still trusted software; files are not cryptographically authenticated against malicious local rewriting.

## Scope and validation

The feed covers normal area/ped/vehicle odor searches, specialty odor searches and building subject sweeps from all command sources. It does not convert scent tracking, trail loss, apprehension, EMS treatment, training exercises, the HUD preview or a manual Bark command into a search result. If an area command delegates to a live human-scent track, no odor-search outcome is invented.

SDK 1.1.0 preserves its compiled assembly identity `1.0.0.0`; its file/package version is `1.1.0`. Source integrations should add all four client source files, including SearchResults.cs. Do not mix source inclusion and a compiled SDK reference.

Automated lifecycle, correlation, retention, restart, delivery-retry and no-acknowledgement-result tests accompany this change. Final game validation should cover an actual positive, completed negative, unavailable inventory/uncertain response, interruption and two successive searches against different targets.
