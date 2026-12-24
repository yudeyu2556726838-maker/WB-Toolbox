using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using WBToolbox.Native.Core;

namespace WBToolbox.Native.Services
{
    internal sealed class ExchangeRateService : IDisposable
    {
        private const string CbrEndpoint = "https://www.cbr.ru/scripts/XML_daily_eng.asp";
        private const string MoexEndpoint = "https://iss.moex.com/iss/engines/currency/markets/selt/boards/CETS/securities/CNYRUB_TOM.xml?iss.meta=off&iss.only=marketdata%2Csecurities&marketdata.columns=SECID%2CBOARDID%2CBID%2COFFER%2CLAST%2CTIME%2CWAPRICE%2CMARKETPRICETODAY%2CTRADINGSTATUS%2CUPDATETIME%2CSYSTIME&securities.columns=SECID%2CBOARDID%2CPREVPRICE%2CPREVWAPRICE%2CPREVDATE";

        private sealed class MoexQuote
        {
            internal decimal Rate;
            internal QuoteKind Kind;
            internal string Label;
        }

        private readonly HttpClient httpClient;
        private readonly TimeSpan sourceTimeout;
        private CurrencyMatrix cachedCbrMatrix;

        internal ExchangeRateService()
            : this(new HttpClientHandler { UseCookies = false }, TimeSpan.FromSeconds(8))
        {
        }

        internal ExchangeRateService(HttpMessageHandler handler, TimeSpan sourceTimeout)
        {
            this.sourceTimeout = sourceTimeout;
            httpClient = new HttpClient(handler);
            httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WBToolbox/4.0");
            httpClient.Timeout = Timeout.InfiniteTimeSpan;
            httpClient.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        }

        internal async Task<CurrencyMatrix> FetchAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Both sources run within the same poll interval. A missing daily feed
            // must not block CNY/RUB, and its absence must never imply synthetic USD/JPY.
            Task<CurrencyMatrix> daily = TrySourceAsync(FetchCbrAsync, cancellationToken);
            Task<MoexQuote> market = TrySourceAsync(FetchMoexCnyRateAsync, cancellationToken);
            await Task.WhenAll(daily, market).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            CurrencyMatrix cbr = await daily.ConfigureAwait(false);
            MoexQuote moex = await market.ConfigureAwait(false);
            var rates = cbr == null
                ? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { { "RUB", 1m } }
                : cbr.CopyRates();
            if (moex == null)
            {
                if (!rates.ContainsKey("CNY"))
                    throw new InvalidOperationException("MOEX 和俄罗斯央行均未返回有效的人民币汇率");
                return new CurrencyMatrix(rates, DateTimeOffset.Now, QuoteKind.Daily, cbr.Source, null);
            }
            rates["CNY"] = moex.Rate;
            return new CurrencyMatrix(rates, DateTimeOffset.Now, moex.Kind, moex.Label,
                cbr == null ? null : cbr.Source);
        }

        private static async Task<T> TrySourceAsync<T>(Func<CancellationToken, Task<T>> fetch,
            CancellationToken cancellationToken) where T : class
        {
            try
            {
                return await fetch(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (HttpRequestException) { }
            catch (XmlException) { }
            catch (System.IO.IOException) { }
            catch (OverflowException) { }
            return null;
        }

        private async Task<CurrencyMatrix> FetchCbrAsync(CancellationToken cancellationToken)
        {
            if (cachedCbrMatrix != null && DateTimeOffset.Now - cachedCbrMatrix.UpdatedAt < TimeSpan.FromMinutes(1))
            {
                return cachedCbrMatrix;
            }

            byte[] bytes = await DownloadBytesAsync(CbrEndpoint, cancellationToken).ConfigureAwait(false);
            string xmlText = Encoding.GetEncoding(1251).GetString(bytes);
            XmlDocument document = new XmlDocument();
            document.XmlResolver = null;
            document.LoadXml(xmlText);

            Dictionary<string, decimal> rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            rates["RUB"] = 1m;
            XmlNodeList nodes = document.SelectNodes("/ValCurs/Valute");
            foreach (XmlNode node in nodes)
            {
                string code = ReadNode(node, "CharCode").ToUpperInvariant();
                if (code != "CNY" && code != "USD" && code != "JPY")
                {
                    continue;
                }

                decimal unitRate;
                if (!TryParseProviderDecimal(ReadNode(node, "VunitRate"), out unitRate) || unitRate <= 0)
                {
                    decimal value;
                    decimal nominal;
                    if (!TryParseProviderDecimal(ReadNode(node, "Value"), out value) ||
                        !TryParseProviderDecimal(ReadNode(node, "Nominal"), out nominal) || nominal <= 0)
                    {
                        continue;
                    }
                    unitRate = value / nominal;
                }
                if (unitRate > 0) rates[code] = unitRate;
            }

            if (rates.Count == 1) return null;
            DateTime date;
            string label = "俄罗斯央行 · " + (DateTime.TryParseExact(
                ReadAttribute(document.DocumentElement, "Date"), "dd.MM.yyyy",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                    ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "日汇率");
            var result = new CurrencyMatrix(rates, DateTimeOffset.Now, QuoteKind.Daily, label, null);
            if (rates.Count == 4) cachedCbrMatrix = result;
            return result;
        }

        private async Task<MoexQuote> FetchMoexCnyRateAsync(CancellationToken cancellationToken)
        {
            byte[] bytes = await DownloadBytesAsync(MoexEndpoint, cancellationToken).ConfigureAwait(false);
            XmlDocument document = new XmlDocument();
            document.XmlResolver = null;
            document.LoadXml(Encoding.UTF8.GetString(bytes));

            XmlNode marketRow = document.SelectSingleNode("//data[@id='marketdata']/rows/row");
            XmlNode securityRow = document.SelectSingleNode("//data[@id='securities']/rows/row");

            decimal bid;
            decimal offer;
            string tradingStatus = ReadAttribute(marketRow, "TRADINGSTATUS");
            bool hasBid = TryParseProviderDecimal(ReadAttribute(marketRow, "BID"), out bid);
            bool hasOffer = TryParseProviderDecimal(ReadAttribute(marketRow, "OFFER"), out offer);
            if (tradingStatus == "T" && hasBid && hasOffer && bid > 0 && offer >= bid)
            {
                decimal middle = (bid + offer) / 2m;
                if ((offer - bid) / middle <= 0.01m)
                {
                    return MarketQuote(middle, QuoteKind.Midpoint, "买卖中间价", marketRow, "UPDATETIME");
                }
            }

            string[] marketFields = { "LAST", "WAPRICE", "MARKETPRICETODAY" };
            foreach (string field in marketFields)
            {
                decimal rate;
                if (TryParseProviderDecimal(ReadAttribute(marketRow, field), out rate) && rate > 0)
                {
                    if (field == "LAST")
                        return MarketQuote(rate, QuoteKind.LastTrade, "最近成交", marketRow, "TIME");
                    return MarketQuote(rate, QuoteKind.Reference,
                        field == "WAPRICE" ? "加权均价" : "参考价", marketRow, "UPDATETIME");
                }
            }

            if (securityRow != null)
            {
                string[] previousFields = { "PREVWAPRICE", "PREVPRICE" };
                foreach (string field in previousFields)
                {
                    decimal rate;
                    if (TryParseProviderDecimal(ReadAttribute(securityRow, field), out rate) && rate > 0)
                    {
                        string previousDate = ReadAttribute(securityRow, "PREVDATE");
                        return new MoexQuote
                        {
                            Rate = rate,
                            Kind = QuoteKind.Previous,
                            Label = "MOEX 前交易日" + (field == "PREVWAPRICE" ? "均价" : "价格") +
                                (previousDate.Length == 0 ? "" : " · " + previousDate)
                        };
                    }
                }
            }

            return null;
        }

        private static MoexQuote MarketQuote(decimal rate, QuoteKind kind, string name,
            XmlNode row, string timeField)
        {
            string time = ReadAttribute(row, timeField);
            string stamp = ReadAttribute(row, "SYSTIME");
            // LAST may refer to an earlier trade. Distinguish its time from
            // the timestamp of the exchange snapshot instead of inventing a trade date.
            string label = "MOEX " + name;
            if (time.Length != 0) label += " · " + time;
            if (stamp.Length != 0) label += " · 快照 " + stamp;
            return new MoexQuote { Rate = rate, Kind = kind, Label = label };
        }

        private async Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken)
        {
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(sourceTimeout);
                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    request.Headers.Accept.ParseAdd("application/xml,text/xml;q=0.9,*/*;q=0.1");
                    // ResponseContentRead includes the body. Some framework handlers do
                    // not interrupt an in-progress body read when their token is cancelled.
                    var deadline = new TaskCompletionSource<bool>();
                    using (timeout.Token.Register(() => deadline.TrySetResult(true)))
                    {
                        Task<HttpResponseMessage> download = httpClient.SendAsync(request,
                            HttpCompletionOption.ResponseContentRead, timeout.Token);
                        if (await Task.WhenAny(download, deadline.Task).ConfigureAwait(false) != download)
                        {
                            ObserveLateResponse(download);
                            throw new OperationCanceledException(timeout.Token);
                        }
                        using (HttpResponseMessage response = await download.ConfigureAwait(false))
                        {
                            response.EnsureSuccessStatusCode();
                            return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        }
                    }
                }
            }
        }

        private static void ObserveLateResponse(Task<HttpResponseMessage> download)
        {
            download.ContinueWith(task =>
            {
                if (task.Status == TaskStatus.RanToCompletion) task.Result.Dispose();
                else if (task.IsFaulted) GC.KeepAlive(task.Exception);
            }, TaskScheduler.Default);
        }

        private static string ReadNode(XmlNode node, string childName)
        {
            XmlNode child = node.SelectSingleNode(childName);
            return child == null ? string.Empty : child.InnerText.Trim();
        }

        private static string ReadAttribute(XmlNode node, string name)
        {
            XmlAttribute attribute = node == null || node.Attributes == null ? null : node.Attributes[name];
            return attribute == null ? string.Empty : attribute.Value;
        }

        private static bool TryParseProviderDecimal(string value, out decimal result)
        {
            return decimal.TryParse(
                (value ?? string.Empty).Trim().Replace(',', '.'),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result);
        }

        public void Dispose()
        {
            httpClient.Dispose();
        }
    }
}
