using System.Diagnostics.CodeAnalysis;

namespace DbSus.Client.Transport;

/// <summary>
/// Retries transient failures with exponential backoff, capped at 30 seconds; each wait is between
/// half and all of its nominal delay (jitter). Missing files and permanent errors are never
/// retried; cancellation stops at once. When the attempts run out, the message says how long they
/// took and sums them up (see <see cref="AttemptLog"/>); <paramref name="clock"/> measures that
/// time, and tests replace it.
/// </summary>
internal sealed class RetryPolicy(
    int maxRetries,
    TimeSpan initialDelay,
    Func<TimeSpan, CancellationToken, Task> delay,
    Action<DatasusRetryInfo>? onRetry = null,
    Func<TimeSpan>? clock = null)
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);
    private readonly Random _random = new();
    private readonly Func<TimeSpan> _clock = clock ?? MonotonicClock.Now;

    public int MaxRetries => maxRetries;

    /// <summary>Gets the time of the policy's clock, for an operation that counts its own attempts.</summary>
    public TimeSpan Now() => _clock();

    /// <summary>
    /// The exception for transient failures that persisted: it begins with the operation, the
    /// number of attempts and the last failure, as it always has, and goes on with what
    /// <paramref name="log"/> says of the attempts. An unexpected exception of the FTP library is
    /// the inner exception itself, as it was thrown.
    /// </summary>
    internal static DatasusRetriesExhaustedException Exhausted(string operation, string remotePath, int attempts, TransientTransportException failure, AttemptLog log, TimeSpan elapsed)
    {
        var last = failure.Message;
        var end = last.Length > 0 && last[last.Length - 1] is '.' or '!' or '?' ? string.Empty : ".";
        return new DatasusRetriesExhaustedException(
            $"{operation} failed after {attempts} {(attempts == 1 ? "attempt" : "attempts")}: {last}{end} {log.Describe(elapsed)}",
            failure.ReplyCode,
            failure.IsLibraryFailure ? failure.InnerException : failure)
        {
            RemotePath = remotePath,
            Attempts = attempts,
        };
    }

    public Task<T> RunAsync<T>(string operation, string remotePath, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        RunAsync(operation, remotePath, (_, token) => action(token), cancellationToken);

    /// <summary>
    /// As the other overload, giving the action the number of its attempt, from 1; the last one
    /// allowed is <see cref="MaxRetries"/> + 1.
    /// </summary>
    public async Task<T> RunAsync<T>(string operation, string remotePath, Func<int, CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        var started = _clock();
        AttemptLog? log = null;
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attemptStarted = _clock();
            try
            {
                return await action(attempt + 1, cancellationToken).ConfigureAwait(false);
            }
            catch (TransientTransportException exception)
            {
                var attempts = attempt + 1;
                var now = _clock();
                (log ??= new AttemptLog()).Add(exception, now - attemptStarted);
                if (attempt >= maxRetries)
                {
                    throw Exhausted(operation, remotePath, attempts, exception, log, now - started);
                }

                var wait = Backoff(attempt);
                Notify(new DatasusRetryInfo(operation, remotePath, attempts, wait, exception, exception.ReplyCode));
                await delay(wait, cancellationToken).ConfigureAwait(false);
            }
            catch (DatasusTransferException exception)
            {
                if (exception.RemotePath.Length == 0)
                {
                    exception.RemotePath = remotePath;
                }

                exception.Attempts = attempt + 1;
                throw;
            }
        }
    }

    /// <summary>
    /// For an operation that counts its own attempts (a read that resumes): reports the transient
    /// failure of attempt <paramref name="attempts"/> to OnRetry and waits before the next one, as
    /// <see cref="RunAsync{T}(string, string, Func{int, CancellationToken, Task{T}}, CancellationToken)"/> does between its attempts. Whether to try again is the caller's to
    /// decide, against <see cref="MaxRetries"/>.
    /// </summary>
    public async Task WaitBeforeRetryAsync(string operation, string remotePath, int attempts, TransientTransportException failure, CancellationToken cancellationToken)
    {
        var wait = Backoff(attempts - 1);
        Notify(new DatasusRetryInfo(operation, remotePath, attempts, wait, failure, failure.ReplyCode));
        await delay(wait, cancellationToken).ConfigureAwait(false);
    }

    public TimeSpan Backoff(int attempt)
    {
        double jitter;
        lock (_random)
        {
            jitter = 0.5 + (_random.NextDouble() / 2);
        }

        var ticks = initialDelay.Ticks * Math.Pow(2, Math.Min(attempt, 20)) * jitter;
        return TimeSpan.FromTicks((long)Math.Min(MaxDelay.Ticks, ticks));
    }

    // A failing callback must not change how the operation ends; see DatasusClientOptions.OnRetry.
    [SuppressMessage("Design", "CA1031", Justification = "Exceptions from the caller's OnRetry callback are deliberately ignored.")]
    private void Notify(DatasusRetryInfo info)
    {
        if (onRetry is null)
        {
            return;
        }

        try
        {
            onRetry(info);
        }
        catch (Exception)
        {
            // Ignored by contract.
        }
    }
}
