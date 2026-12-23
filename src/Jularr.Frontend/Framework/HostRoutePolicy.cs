using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Jularr.Frontend.Framework
{
    // Old Razor pages and new base pages in one process: every address leads to exactly one page. Routing ignores letter case, so /Admin/Storage
    // and /admin/storage would be ambiguous, and a more specific old route would always beat a new one. When an address matches endpoints of
    // both hosts, the host whose literal segments are written in the request's exact case wins; when both or neither are, the old host wins.
    // The usual precedence then decides within that host. isNew says which endpoints belong to the new host; isOff which of those are switched off: such
    // an endpoint is never chosen, so its address leads to the old page when there is one and to nothing otherwise.
    public sealed class HostRoutePolicy(Func<Endpoint, bool> isNew, Func<Endpoint, bool>? isOff = null) : MatcherPolicy, IEndpointSelectorPolicy
    {
        // After the HTTP method and the loading of a Razor page.
        public override int Order => 0;

        public bool AppliesToEndpoints(IReadOnlyList<Endpoint> endpoints) => endpoints.Any(isNew) && (isOff is not null || !endpoints.All(isNew));

        public Task ApplyAsync(HttpContext httpContext, CandidateSet candidates)
        {
            var path = (httpContext.Request.Path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
            bool anyOld = false, anyNew = false, exactOld = false, exactNew = false;
            for (var i = 0; i < candidates.Count; i++)
            {
                if (!candidates.IsValidCandidate(i)) continue;
                var endpoint = candidates[i].Endpoint;
                if (isOff is not null && isNew(endpoint) && isOff(endpoint))
                {
                    candidates.SetValidity(i, false);
                    continue;
                }

                var exact = IsExactCase(endpoint, path);
                if (isNew(endpoint)) (anyNew, exactNew) = (true, exactNew || exact);
                else (anyOld, exactOld) = (true, exactOld || exact);
            }

            if (!anyOld || !anyNew) return Task.CompletedTask;

            var newWins = exactNew && !exactOld;
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates.IsValidCandidate(i) && isNew(candidates[i].Endpoint) != newWins) candidates.SetValidity(i, false);
            }

            return Task.CompletedTask;
        }

        private static bool IsExactCase(Endpoint endpoint, string[] path)
        {
            if (endpoint is not RouteEndpoint route) return false;
            var segments = route.RoutePattern.PathSegments;
            for (var i = 0; i < segments.Count && i < path.Length; i++)
            {
                if (segments[i] is { IsSimple: true, Parts: [RoutePatternLiteralPart literal] } && !string.Equals(literal.Content, path[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
