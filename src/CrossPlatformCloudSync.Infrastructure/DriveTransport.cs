using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

// Owns retry and credential refresh policy. Callers provide a fresh request for each attempt.
internal sealed class DriveTransport(HttpClient http, Func<bool, CancellationToken, Task<string>> token)
{
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    public async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> create, CancellationToken ct, bool missing = false, bool chunk = false)
    {
        bool refreshed = false;
        for (int attempt = 0; ; attempt++)
        {
            TimeSpan delay = TimeSpan.FromMilliseconds(500 * (1 << attempt) + Random.Shared.Next(250));
            try
            {
                using var req = create();
                req.Headers.Authorization = new("Bearer", await token(false, ct));
                var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                int code = (int)res.StatusCode;
                if (res.IsSuccessStatusCode || missing && code == 404 || chunk && code == 308) return res;
                using (res)
                {
                    if (code == 401 && !refreshed)
                    {
                        refreshed = true;
                        await token(true, ct);
                        continue;
                    }
                    if (code == 409) throw new SyncFailure(Status.Checking);
                    var error = code == 403 ? await res.Content.ReadAsStringAsync(ct) : "";
                    Status status = code switch
                    {
                        401 => Status.Auth,
                        404 => Status.Incomplete,
                        429 => Status.Rate,
                        403 when error.Contains("storageQuotaExceeded") => Status.Quota,
                        403 when error.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase) => Status.Rate,
                        >= 500 => Status.Offline,
                        _ => Status.Denied
                    };
                    if (status is not (Status.Rate or Status.Offline) || attempt >= 3 || chunk && code >= 500) throw new SyncFailure(status);
                    var retry = res.Headers.RetryAfter;
                    var wait = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow;
                    if (wait > delay) delay = wait.Value;
                }
            }
            catch (Exception e) when ((e is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
            {
                if (attempt >= 3 || chunk) throw new SyncFailure(Status.Offline);
            }
            await Delay(delay, ct);
        }
    }
}
