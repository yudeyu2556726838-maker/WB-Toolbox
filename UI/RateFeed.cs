using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using WBToolbox.Native.Core;
using WBToolbox.Native.Services;

namespace WBToolbox.Native.UI
{
    internal interface IRateConsumer
    {
        void ReceiveRates(CurrencyMatrix matrix, bool animate);
        void ShowRateLoading(bool manual);
        void ShowRateError(Exception error);
    }

    // All tool windows share the primary window's dispatcher and one polling loop.
    internal sealed class RateFeed : IDisposable
    {
        private readonly ExchangeRateService service = new ExchangeRateService();
        private readonly HashSet<IRateConsumer> subscribers = new HashSet<IRateConsumer>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        private CurrencyMatrix latest;
        private Exception lastError;
        private CancellationTokenSource request;
        private Task pending = Task.FromResult(0);

        internal RateFeed()
        {
            timer.Tick += async delegate { await RefreshAsync(false); };
        }

        internal async void Subscribe(IRateConsumer page)
        {
            if (!subscribers.Add(page)) return;
            timer.Start();
            if (latest != null) page.ReceiveRates(latest, false);
            if (lastError != null) page.ShowRateError(lastError);
            if (!pending.IsCompleted) page.ShowRateLoading(false);
            else if (latest == null || DateTimeOffset.Now - latest.UpdatedAt >= timer.Interval)
                await RefreshAsync(false);
        }

        internal void Unsubscribe(IRateConsumer window)
        {
            if (!subscribers.Remove(window) || subscribers.Count != 0) return;
            timer.Stop();
            if (request != null) request.Cancel();
        }

        internal Task RefreshAsync(bool manual)
        {
            if (subscribers.Count > 0 && pending.IsCompleted) pending = FetchAsync(manual);
            return pending;
        }

        private async Task FetchAsync(bool manual)
        {
            // If a window reopens during cancellation, finish the old request before retrying.
            while (subscribers.Count > 0)
            {
                foreach (IRateConsumer window in subscribers) window.ShowRateLoading(manual);
                using (CancellationTokenSource cancellation = new CancellationTokenSource())
                {
                    request = cancellation;
                    CurrencyMatrix result;
                    try
                    {
                        result = await service.FetchAsync(cancellation.Token);
                    }
                    catch (Exception error)
                    {
                        if (cancellation.IsCancellationRequested) continue;
                        lastError = error;
                        foreach (IRateConsumer window in subscribers) window.ShowRateError(error);
                        return;
                    }
                    finally
                    {
                        request = null;
                    }
                    if (cancellation.IsCancellationRequested) continue;
                    lastError = null;
                    latest = result;
                    foreach (IRateConsumer window in subscribers) window.ReceiveRates(result, true);
                    return;
                }
            }
        }

        public void Dispose()
        {
            timer.Stop();
            subscribers.Clear();
            if (request != null) request.Cancel();
            service.Dispose();
        }
    }
}
