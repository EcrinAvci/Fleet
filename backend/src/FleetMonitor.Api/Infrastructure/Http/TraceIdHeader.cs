using System.Diagnostics;

namespace FleetMonitor.Api.Infrastructure.Http;

// Adds X-Trace-Id to every response so a client (or a bug report) can point at the matching server
// log lines: it is the same TraceId the logger writes in its scope (see the console logging setup in Program.cs).
// Error bodies deliberately carry no trace id (identical 404s), so this header is the correlation handle.
public static class TraceIdHeader
{
    public const string Name = "X-Trace-Id";

    // Register first: OnStarting runs just before the headers are sent, so the header survives
    // UseExceptionHandler, which clears the response headers before writing a 500.
    public static IApplicationBuilder UseTraceIdHeader(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[Name] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
                return Task.CompletedTask;
            });
            return next(context);
        });
}
