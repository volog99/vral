using Ryzhuk.Assistant.Core.Security.Grants;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// The only production <see cref="IExecutorHttp"/> (SEC1-S3b): a POST is possible only inside the grant of the run that is executing and
/// only to the host the grant was issued for. The grant is claimed (single use, burnt on any mismatch) before the inner call, and the
/// ambient id is cleared in the caller's context, so a second POST in the same run has nothing to present. Refusals carry a reason code
/// only; the request (headers, query, body) never reaches an exception or an audit.
/// </summary>
public sealed class GrantEnforcingExecutorHttp(IExecutorHttp inner, ActionGrantService grants) : IExecutorHttp
{
    public const string RunAction = "executor.run";

    // Deliberately not async: the ambient id is cleared in the caller's own execution context, so the single use is visible to it too.
    public Task<ExecutorHttpResponse> PostJsonAsync(ExecutorHttpRequest request, CancellationToken ct)
    {
        Claim(request);
        return inner.PostJsonAsync(request, ct);
    }

    // EXEC2c: a GET (batch status/result) needs a grant exactly like a POST.
    public Task<ExecutorHttpResponse> GetAsync(ExecutorHttpRequest request, CancellationToken ct)
    {
        Claim(request);
        return inner.GetAsync(request, ct);
    }

    private void Claim(ExecutorHttpRequest request)
    {
        var id = GrantScopeContext.CurrentGrantId.Value;
        if (string.IsNullOrEmpty(id))
        {
            throw new GrantRequiredException("no_grant");
        }

        GrantScopeContext.CurrentGrantId.Value = null;
        var check = grants.Authorize(id, new GrantUse(RunAction, request.Url.Host, 0m, null));
        if (!check.Allowed)
        {
            throw new GrantRequiredException(check.ReasonCode);
        }
    }
}
