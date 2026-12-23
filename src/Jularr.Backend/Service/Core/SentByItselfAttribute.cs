using Microsoft.AspNetCore.Http;

namespace Jularr.Backend.Service.Core
{
    // On a route an app or a page asks by itself, with nobody doing anything: the request does not count as use of Jularr.
    // Handlers limits the marker to these handlers of a page; without any it covers the whole route.
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SentByItselfAttribute(params string[] handlers) : Attribute
    {
        public string[] Handlers { get; } = handlers;

        public bool Covers(HttpRequest request) => Handlers.Length == 0 || Handlers.Contains(request.Query["handler"].ToString(), StringComparer.OrdinalIgnoreCase);
    }
}
