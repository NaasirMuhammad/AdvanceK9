using System;
using System.Collections.Generic;
using AdvancedK9.Integration;

namespace YourCalloutPack
{
    // Poll from a game fiber every 100–250 ms. Construct one watcher per callout.
    public sealed class SearchResultsExample
    {
        private readonly K9SearchResults results;
        private readonly string contextId;
        private readonly HashSet<string> delivered = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> tracked = new HashSet<string>(StringComparer.Ordinal);
        private string expectedRequestId;
        private readonly DateTime subscribedUtc = DateTime.UtcNow;

        public SearchResultsExample(string gameDirectory, string calloutContextId, string requestId = null)
        {
            results = new K9SearchResults(gameDirectory);
            contextId = calloutContextId;
            expectedRequestId = requestId;
        }

        // Use an event handler to update your callout UI/logic; do not issue another search automatically.
        public void Tick(Action<K9SearchResult> onCanineResult)
        {
            K9SearchPublisher publisher;
            if (!results.TryGetPublisher(out publisher)) return; // Unknown/unavailable is never Negative.

            foreach (var search in results.GetRecent(contextId, expectedRequestId))
            {
                // A watcher for an explicit request accepts its correlated search even if it started before subscription.
                // A general/manual watcher ignores older searches from earlier phases of the same callout.
                if (expectedRequestId == null && search.StartedUtc < subscribedUtc && !tracked.Contains(search.SearchId)) continue;
                tracked.Add(search.SearchId);
                foreach (var update in results.ReadEvents(search.SearchId))
                {
                    if (delivered.Add(update.EventId)) onCanineResult(update);
                }
            }
        }
    }
}
