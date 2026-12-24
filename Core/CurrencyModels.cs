using System;
using System.Collections.Generic;

namespace WBToolbox.Native.Core
{
    internal sealed class CurrencyInfo
    {
        internal CurrencyInfo(string code, string name, string symbol)
        {
            Code = code;
            Name = name;
            Symbol = symbol;
        }

        internal string Code { get; private set; }
        internal string Name { get; private set; }
        internal string Symbol { get; private set; }

        public override string ToString()
        {
            return Name + "  " + Code;
        }
    }

    internal static class Currencies
    {
        internal static readonly CurrencyInfo Cny = new CurrencyInfo("CNY", "人民币", "¥");
        internal static readonly CurrencyInfo Rub = new CurrencyInfo("RUB", "卢布", "₽");
        internal static readonly CurrencyInfo Usd = new CurrencyInfo("USD", "美元", "$");
        internal static readonly CurrencyInfo Jpy = new CurrencyInfo("JPY", "日元", "¥");

        internal static readonly CurrencyInfo[] All = { Cny, Rub, Usd, Jpy };

        internal static CurrencyInfo Find(string code)
        {
            foreach (CurrencyInfo currency in All)
            {
                if (string.Equals(currency.Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    return currency;
                }
            }
            return null;
        }

        internal static bool IsSupportedPair(string fromCode, string toCode)
        {
            return Find(fromCode) != null &&
                Find(toCode) != null &&
                !string.Equals(fromCode, toCode, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal enum QuoteKind { Reference, Midpoint, LastTrade, Previous, Daily }

    internal sealed class CurrencyMatrix
    {
        private readonly Dictionary<string, decimal> ratesToRub;
        private readonly QuoteKind cnyKind;
        private readonly string cnySource;
        private readonly string dailySource;

        internal CurrencyMatrix(Dictionary<string, decimal> ratesToRub, DateTimeOffset updatedAt, string source)
            : this(ratesToRub, updatedAt, QuoteKind.Reference, source, null)
        {
        }

        internal CurrencyMatrix(Dictionary<string, decimal> ratesToRub, DateTimeOffset checkedAt,
            QuoteKind kind, string cnySource, string dailySource)
        {
            if (ratesToRub == null)
            {
                throw new ArgumentNullException("ratesToRub");
            }

            this.ratesToRub = new Dictionary<string, decimal>(ratesToRub, StringComparer.OrdinalIgnoreCase);
            UpdatedAt = checkedAt;
            cnyKind = kind;
            this.cnySource = cnySource ?? string.Empty;
            this.dailySource = dailySource;
        }

        // Local poll completion time, never a provider's trade time.
        internal DateTimeOffset UpdatedAt { get; private set; }
        internal string Source
        {
            get { return dailySource == null ? cnySource : cnySource + " + " + dailySource; }
        }

        private bool Uses(string from, string to, string code)
        {
            return string.Equals(from, code, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(to, code, StringComparison.OrdinalIgnoreCase);
        }

        internal string BadgeFor(string from, string to)
        {
            decimal rate;
            if (!TryGetRate(from, to, out rate)) return "暂无";
            if (dailySource != null)
            {
                if (!Uses(from, to, "CNY")) return "日汇";
                if (!Uses(from, to, "RUB")) return "交叉";
            }
            switch (cnyKind)
            {
                case QuoteKind.Midpoint: return "盘口";
                case QuoteKind.LastTrade: return "成交";
                case QuoteKind.Previous: return "历史";
                case QuoteKind.Daily: return "日汇";
                default: return "参考";
            }
        }

        internal string SourceFor(string from, string to)
        {
            decimal rate;
            if (!TryGetRate(from, to, out rate)) return "暂缺该币种汇率";
            if (dailySource == null) return cnySource;
            if (!Uses(from, to, "CNY")) return dailySource;
            return Uses(from, to, "RUB") ? cnySource : Source;
        }

        internal bool TryGetRate(string fromCode, string toCode, out decimal rate)
        {
            rate = 0;
            decimal fromRate;
            decimal toRate;
            if (fromCode == null || toCode == null ||
                !ratesToRub.TryGetValue(fromCode, out fromRate) ||
                !ratesToRub.TryGetValue(toCode, out toRate) ||
                fromRate <= 0 || toRate <= 0) return false;
            rate = fromRate / toRate;
            return true;
        }

        internal decimal GetRate(string fromCode, string toCode)
        {
            decimal rate;
            if (!TryGetRate(fromCode, toCode, out rate))
            {
                throw new InvalidOperationException("缺少有效的币种汇率");
            }

            return rate;
        }

        internal decimal Convert(decimal amount, string fromCode, string toCode, decimal adjustmentRate)
        {
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException("amount", "金额不能是负数");
            }

            decimal adjustedAmount = amount;
            if (string.Equals(fromCode, "RUB", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(toCode, "RUB", StringComparison.OrdinalIgnoreCase))
            {
                adjustedAmount *= 1 + adjustmentRate;
            }

            return adjustedAmount * GetRate(fromCode, toCode);
        }

        internal Dictionary<string, decimal> CopyRates()
        {
            return new Dictionary<string, decimal>(ratesToRub, StringComparer.OrdinalIgnoreCase);
        }
    }
}
