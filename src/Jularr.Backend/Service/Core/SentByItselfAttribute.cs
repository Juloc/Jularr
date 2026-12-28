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

    // On a route that alone knows whether a request was use of Jularr: the gate does not count it, the service does.
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class CountsItsOwnUseAttribute : Attribute;
}
