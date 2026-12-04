using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace AIUsageWidget
{
    internal sealed class QuotaUpdates : IDisposable
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private static readonly TimeSpan SuccessInterval = TimeSpan.FromSeconds(30);
        private const string UnexpectedFailure = "Quota check failed unexpectedly. Try refreshing.";
        private readonly Func<Task<QuotaReading>> fetch;
        private readonly Action<QuotaReading> show;
        private TimeSpan retryAt;
        private int retryDelaySeconds;
        private bool requesting;
        private bool disposed;

        public QuotaUpdates(Func<Task<QuotaReading>> fetch, Action<QuotaReading> show)
        {
            this.fetch = fetch;
            this.show = show;
        }

        public void Poll()
        {
            if (clock.Elapsed >= retryAt)
                Refresh();
        }

        public async void Refresh()
        {
            if (disposed || requesting)
                return;

            requesting = true;
            try
            {
                QuotaReading reading;
                try
                {
                    reading = await fetch();
                }
                catch (Exception)
                {
                    // Provider exceptions can contain account or machine details.
                    reading = null;
                }
                if (disposed)
                    return;

                if (reading != null && reading.Problem == null && reading.Pools != null && reading.Pools.Count > 0)
                {
                    retryDelaySeconds = 0;
                    retryAt = clock.Elapsed + SuccessInterval;
                }
                else
                {
                    DelayRetry();
                    if (reading == null || reading.Problem == null)
                        reading = new QuotaReading { Problem = UnexpectedFailure };
                }
                show(reading);
            }
            catch (Exception)
            {
                if (!disposed)
                {
                    DelayRetry();
                    Trace.TraceError("Unable to render provider quota.");
                }
            }
            finally
            {
                requesting = false;
            }
        }

        private void DelayRetry()
        {
            retryDelaySeconds = Math.Min(60, Math.Max(5, retryDelaySeconds * 2));
            retryAt = clock.Elapsed + TimeSpan.FromSeconds(retryDelaySeconds);
        }

        public void Dispose()
        {
            disposed = true;
        }
    }
}
