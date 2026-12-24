namespace Jularr.Backend.Service.Core
{
    // The exception to "a GET only reads": an Execute service that answers a GET and asks no antiforgery token. Only for a route that hands out a file
    // and at most wakes its storage or queues a scan for a gone one; every other Execute service is a POST. A test names the services that carry it.
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ExecutesOnGetAttribute : Attribute;
}
