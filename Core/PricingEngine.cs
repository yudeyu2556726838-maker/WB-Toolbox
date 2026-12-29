using System;

namespace WBToolbox.Native.Core
{
    internal sealed class PricingResult
    {
        internal decimal Weight { get; set; }
        internal decimal PurchasePrice { get; set; }
        internal decimal FreightPerKg { get; set; }
        internal decimal BaseFreight { get; set; }
        internal decimal LogisticsFee { get; set; }
        internal decimal CommissionFee { get; set; }
        internal decimal ProfitAmount { get; set; }
        internal decimal SalePrice { get; set; }
        internal decimal CommissionRate { get; set; }
        internal decimal ProfitRate { get; set; }
        internal decimal VatAmount { get; set; }
        internal decimal MiscFee { get; set; }
        internal decimal CostShare { get; set; }
    }

    internal static class PricingEngine
    {
        internal const decimal DefaultCommissionRate = 0.25m;
        internal const decimal DefaultProfitRate = 0.30m;
        internal const decimal MiscRate = 0.01m;
        // Sheet1!G3: VAT is charged on 90% of the sale price.
        internal const decimal EffectiveVatRate = 0.18m * (1m - 0.10m);
        internal const string InvalidPlanMessage = "佣金、利润、杂费与增值税占比之和必须小于 100%";

        private static decimal CostShare(decimal commissionRate, decimal profitRate)
        {
            return 1m - commissionRate - profitRate - MiscRate - EffectiveVatRate;
        }

        internal static bool IsRatePlanValid(decimal commissionRate, decimal profitRate)
        {
            return commissionRate >= 0 && commissionRate < 1 &&
                profitRate >= 0 && profitRate < 1 &&
                CostShare(commissionRate, profitRate) > 0m;
        }

        internal static PricingResult Calculate(
            decimal weight,
            decimal purchasePrice,
            decimal commissionRate,
            decimal profitRate)
        {
            if (weight < 0)
            {
                throw new ArgumentOutOfRangeException("weight", "重量必须是非负数");
            }
            if (purchasePrice < 0)
            {
                throw new ArgumentOutOfRangeException("purchasePrice", "采购价必须是非负数");
            }
            if (commissionRate < 0 || commissionRate >= 1)
            {
                throw new ArgumentOutOfRangeException("commissionRate", "平台佣金率必须在 0% 到 100% 之间");
            }
            if (profitRate < 0 || profitRate >= 1)
            {
                throw new ArgumentOutOfRangeException("profitRate", "利润率必须在 0% 到 100% 之间");
            }
            if (!IsRatePlanValid(commissionRate, profitRate))
            {
                throw new ArgumentOutOfRangeException("profitRate", InvalidPlanMessage);
            }

            // Sheet1!C3 uses the unrounded weight and includes exactly 0.3 kg in the first rate.
            bool lightParcel = weight <= 0.3m;
            decimal freightPerKg = lightParcel ? 58m : 43m;
            decimal baseFreight = lightParcel ? 2m : 8m;
            decimal logisticsFee = freightPerKg * weight + baseFreight;
            decimal denominator = CostShare(commissionRate, profitRate);
            decimal salePrice = (purchasePrice + logisticsFee) / denominator;

            return new PricingResult
            {
                Weight = weight,
                PurchasePrice = purchasePrice,
                FreightPerKg = freightPerKg,
                BaseFreight = baseFreight,
                LogisticsFee = logisticsFee,
                CommissionFee = commissionRate * salePrice,
                ProfitAmount = profitRate * salePrice,
                SalePrice = salePrice,
                CommissionRate = commissionRate,
                ProfitRate = profitRate,
                VatAmount = EffectiveVatRate * salePrice,
                MiscFee = MiscRate * salePrice,
                CostShare = denominator
            };
        }
    }
}
