using System.Diagnostics;
using MediatR;

namespace ShowingApi.Common;

/// <summary>
/// MediatR pipeline behaviour: wraps EVERY command/query. Logs the request name, outcome and duration.
/// This is the kind of cross-cutting concern MediatR makes easy (validation, transactions, caching fit here too).
/// </summary>
public class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var name = typeof(TRequest).Name;
        var sw = Stopwatch.StartNew();
        try
        {
            var response = await next();
            logger.LogInformation("{Request} handled in {Elapsed} ms", name, sw.ElapsedMilliseconds);
            return response;
        }
        catch (Exception ex)
        {
            logger.LogWarning("{Request} failed after {Elapsed} ms: {Error}", name, sw.ElapsedMilliseconds, ex.Message);
            throw;
        }
    }
}
