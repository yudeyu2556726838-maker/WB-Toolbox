using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using WBToolbox.Native.Core;
using WBToolbox.Native.Services;

internal static class RateTests
{
    private const string Daily = "<ValCurs Date='24.12.2026'>" +
        "<Valute><CharCode>CNY</CharCode><VunitRate>11,9</VunitRate></Valute>" +
        "<Valute><CharCode>USD</CharCode><VunitRate>84</VunitRate></Valute>" +
        "<Valute><CharCode>JPY</CharCode><Value>56</Value><Nominal>100</Nominal></Valute></ValCurs>";
    private const string Market = "<data id='marketdata'><rows><row TRADINGSTATUS='T' BID='12' OFFER='12.02'/></rows></data>";
    private const string Previous = "<data id='securities'><rows><row PREVPRICE='12.3' PREVDATE='2026-12-23'/></rows></data>";

    private sealed class Provider : HttpMessageHandler
    {
        internal string Cbr, Moex;
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            string response = request.RequestUri.Host == "www.cbr.ru" ? Cbr : Moex;
            // Simulate a handler that ignores cancellation.
            if (response == null) return new TaskCompletionSource<HttpResponseMessage>().Task;
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(response) });
        }
    }

    private static CurrencyMatrix Fetch(string cbr, string moex)
    {
        using (var service = new ExchangeRateService(new Provider { Cbr = cbr, Moex = moex }, TimeSpan.FromMilliseconds(180)))
        {
            var task = service.FetchAsync(CancellationToken.None);
            if (Task.WhenAny(task, Task.Delay(2500)).GetAwaiter().GetResult() != task)
                throw new TimeoutException("Provider timeout did not bound the poll");
            return task.GetAwaiter().GetResult();
        }
    }

    private static void Check(bool result, string message)
    {
        if (!result) throw new Exception(message);
    }

    private static void Main()
    {
        CurrencyMatrix rates = Fetch(Daily, Previous);
        Check(rates.GetRate("CNY", "RUB") == 12.3m && rates.BadgeFor("RUB", "CNY") == "历史" &&
            rates.SourceFor("CNY", "RUB").Contains("2026-12-23"), "Previous price not marked historical");
        Check(rates.GetRate("JPY", "RUB") == 0.56m && rates.BadgeFor("USD", "JPY") == "日汇" &&
            rates.BadgeFor("CNY", "USD") == "交叉", "Incorrect cross rate or nominal");
        rates = Fetch(Daily, null);
        Check(rates.GetRate("CNY", "RUB") == 11.9m && rates.BadgeFor("CNY", "RUB") == "日汇" &&
            rates.Source.Contains("2026-12-24"), "CBR fallback");
        rates = Fetch("<invalid", Market);
        decimal ignored;
        Check(rates.GetRate("CNY", "RUB") == 12.01m && rates.BadgeFor("CNY", "RUB") == "盘口" &&
            !rates.TryGetRate("USD", "RUB", out ignored), "MOEX only");
        bool failed = false;
        try { Fetch("<invalid", "<empty/>"); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed, "Invalid responses must not fabricate a rate");
        var provider = new Provider();
        using (var service = new ExchangeRateService(provider, TimeSpan.FromSeconds(5)))
        using (var cancel = new CancellationTokenSource())
        {
            var pending = service.FetchAsync(cancel.Token);
            Check(provider.Calls == 2, "Providers must run concurrently");
            cancel.Cancel();
            Check(Task.WhenAny(pending, Task.Delay(1500)).GetAwaiter().GetResult() == pending && pending.IsCanceled,
                "Cancellation swallowed");
        }
        Console.WriteLine("PASS: historical, daily, nominal, cross, partial rates, timeout and cancellation");
    }
}
